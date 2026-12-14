using System.Collections.Concurrent;
using System.Diagnostics;
using Snapseek.Core.Indexing;
using Snapseek.Core.Logging;

namespace Snapseek.Core.Services;

/// <summary>
/// Keeps the index in sync with the disk between full scans, using one FileSystemWatcher per root.
/// </summary>
/// <remarks>
/// <para>Every event becomes "refresh this path": the path is compared with the disk and added,
/// updated or removed. This makes processing idempotent, so events can be coalesced, re-ordered
/// or replayed safely. Renames refresh both the old and the new path; folders are re-scanned
/// as a whole because a moved-in folder produces a single event for all its contents.</para>
/// <para>Disk access (stat, sub-tree scan) happens outside the index lock; only the final
/// in-memory update takes the write lock.</para>
/// <para>On buffer overflow, folders that saw events in the last minute on that root are refreshed;
/// if none are known, a full background re-scan is requested.</para>
/// <para>Events received while a full scan runs are recorded and replayed onto the new index.</para>
/// </remarks>
public sealed class LiveUpdater : IDisposable
{
    private const int WatcherBufferBytes = 64 * 1024;
    private const int MaxKnownSkipped = 512;
    private static readonly TimeSpan RecentWindow = TimeSpan.FromMinutes(1);

    private readonly IndexService _service;
    private readonly ILog _log;
    private readonly TimeSpan _batchDelay;
    private readonly BlockingCollection<string> _queue = new(new ConcurrentQueue<string>());
    private readonly Dictionary<string, FileSystemWatcher> _watchers = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTime> _recentFolders = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _skippedFolders = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _recordGate = new();
    private readonly Thread _worker;
    private List<string>? _recordedDuringScan;
    private bool _disposed;

    public LiveUpdater(IndexService service, ILog? log = null, TimeSpan? batchDelay = null)
    {
        _service = service;
        _log = log ?? NullLog.Instance;
        _batchDelay = batchDelay ?? TimeSpan.FromMilliseconds(300);
        _service.ScanStarting += OnScanStarting;
        _service.IndexReplaced += OnIndexReplaced;
        _worker = new Thread(ProcessLoop) { IsBackground = true, Name = "Snapseek live updates", Priority = ThreadPriority.BelowNormal };
        _worker.Start();
    }

    /// <summary>Raised on the worker thread after a batch of changes was applied (argument: paths refreshed).</summary>
    public event EventHandler<int>? BatchApplied;

    /// <summary>Total number of paths refreshed since start (diagnostics and tests).</summary>
    public long AppliedCount { get; private set; }

    public long OverflowCount { get; private set; }

    /// <summary>Creates watchers for the service's current roots (call again after roots change).</summary>
    public void SyncWatchers()
    {
        lock (_watchers)
        {
            if (_disposed)
            {
                return;
            }

            var roots = _service.Roots.Select(NormalizeRoot).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var stale in _watchers.Keys.Where(r => !roots.Contains(r)).ToList())
            {
                _watchers[stale].Dispose();
                _watchers.Remove(stale);
            }

            foreach (var root in roots.Where(r => !_watchers.ContainsKey(r)))
            {
                try
                {
                    _watchers[root] = CreateWatcher(root);
                    _log.Info($"Watching {root}");
                }
                catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
                {
                    _log.Warn($"Cannot watch {root}; relying on periodic re-scans", ex);
                }
            }
        }
    }

    /// <summary>Queues a path to be compared with the disk (public for tests and manual refresh).</summary>
    public void Enqueue(string path)
    {
        if (!_queue.IsAddingCompleted)
        {
            _queue.Add(path);
        }
    }

    public void Dispose()
    {
        lock (_watchers)
        {
            _disposed = true;
            foreach (var watcher in _watchers.Values)
            {
                watcher.Dispose();
            }

            _watchers.Clear();
        }

        _service.ScanStarting -= OnScanStarting;
        _service.IndexReplaced -= OnIndexReplaced;
        _queue.CompleteAdding();
        _worker.Join(TimeSpan.FromSeconds(2));
    }

    private static string NormalizeRoot(string root) => root.EndsWith(':') ? root + "\\" : root;

    private FileSystemWatcher CreateWatcher(string root)
    {
        // LastWrite is not watched: it fires on every save and log append; times are refreshed by re-scans.
        var watcher = new FileSystemWatcher(root)
        {
            IncludeSubdirectories = true,
            InternalBufferSize = WatcherBufferBytes,
            NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
        };
        watcher.Created += (_, e) => OnEvent(root, e.FullPath);
        watcher.Deleted += (_, e) => OnEvent(root, e.FullPath);
        watcher.Renamed += (_, e) =>
        {
            OnEvent(root, e.OldFullPath);
            OnEvent(root, e.FullPath);
        };
        watcher.Error += (_, e) => OnWatcherError(root, e.GetException());
        watcher.EnableRaisingEvents = true;
        return watcher;
    }

    private void OnEvent(string root, string path)
    {
        // Cheap string checks first: excluded trees (e.g. %SystemRoot%) can be very noisy.
        if (_service.Rules.IsPathExcluded(path, root) || IsUnderSkippedFolder(path))
        {
            return;
        }

        var folder = Path.GetDirectoryName(path);
        if (folder is not null)
        {
            _recentFolders[folder] = DateTime.UtcNow;
        }

        Record(path);
        Enqueue(path);
    }

    private void OnWatcherError(string root, Exception error)
    {
        if (error is InternalBufferOverflowException)
        {
            OverflowCount++;
            var cutoff = DateTime.UtcNow - RecentWindow;
            var folders = _recentFolders
                .Where(p => p.Value >= cutoff && p.Key.StartsWith(root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                .Select(p => p.Key)
                .ToList();
            _log.Warn($"Watcher buffer overflow on {root}; refreshing {folders.Count} recently active folder(s)");
            if (folders.Count == 0)
            {
                _ = _service.RescanAsync();
                return;
            }

            foreach (var folder in folders)
            {
                Enqueue(folder);
            }

            return;
        }

        _log.Warn($"Watcher on {root} failed; recreating it and re-scanning", error);
        lock (_watchers)
        {
            if (_watchers.Remove(root, out var broken))
            {
                broken.Dispose();
            }
        }

        SyncWatchers();
        _ = _service.RescanAsync();
    }

    private void Record(string path)
    {
        lock (_recordGate)
        {
            _recordedDuringScan?.Add(path);
        }
    }

    private void OnScanStarting(object? sender, EventArgs e)
    {
        lock (_recordGate)
        {
            _recordedDuringScan = new List<string>();
        }
    }

    private void OnIndexReplaced(object? sender, FileIndex index)
    {
        List<string>? replay;
        lock (_recordGate)
        {
            replay = _recordedDuringScan;
            _recordedDuringScan = null;
        }

        lock (_skippedFolders)
        {
            _skippedFolders.Clear();
        }

        if (replay is { Count: > 0 })
        {
            _log.Debug($"Replaying {replay.Count} change(s) recorded during the scan");
            foreach (var path in replay)
            {
                Enqueue(path);
            }
        }

        SyncWatchers();
    }

    private void ProcessLoop()
    {
        var batch = new List<string>();
        try
        {
            foreach (var first in _queue.GetConsumingEnumerable())
            {
                batch.Clear();
                batch.Add(first);
                Thread.Sleep(_batchDelay);
                while (_queue.TryTake(out var more))
                {
                    batch.Add(more);
                }

                try
                {
                    ProcessBatch(batch);
                }
                catch (Exception ex)
                {
                    // Worker boundary: never let one bad batch stop live updates. The periodic re-scan heals the index.
                    _log.Error($"Applying {batch.Count} change(s) failed", ex);
                }
            }
        }
        catch (ObjectDisposedException)
        {
            // Disposed while waiting.
        }
    }

    private void ProcessBatch(List<string> batch)
    {
        var stopwatch = Stopwatch.StartNew();
        var paths = batch.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var rules = _service.Rules;
        var scanner = new FileScanner(rules, _log, LogLevel.Debug);
        var prepared = new List<PreparedChange>(paths.Count);
        foreach (var path in paths)
        {
            try
            {
                prepared.Add(Prepare(path, rules, scanner));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                _log.Debug($"Cannot refresh {path}: {ex.Message}");
            }
        }

        var index = _service.Index;
        var retry = new List<string>();
        index.Lock.EnterWriteLock();
        try
        {
            foreach (var change in prepared)
            {
                Apply(index, change, retry);
            }
        }
        finally
        {
            index.Lock.ExitWriteLock();
        }

        AppliedCount += prepared.Count;
        foreach (var path in retry)
        {
            Enqueue(path);
        }

        CompactIfNeeded(index);
        if (prepared.Count > 0)
        {
            _log.Debug($"Applied {prepared.Count} change(s) in {stopwatch.ElapsedMilliseconds} ms");
        }

        BatchApplied?.Invoke(this, prepared.Count);
    }

    private sealed record PreparedChange(string Path, bool Exists, bool IsDirectory, uint Modified, FileIndex? Subtree);

    /// <summary>Reads the disk state of a path (no lock held).</summary>
    private PreparedChange Prepare(string path, ExclusionRules rules, FileScanner scanner)
    {
        FileAttributes attributes;
        try
        {
            attributes = File.GetAttributes(path);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return new PreparedChange(path, false, false, 0, null);
        }

        if (HasSkippedAncestor(path, rules))
        {
            return new PreparedChange(path, false, false, 0, null);
        }

        var name = Path.GetFileName(path);
        var isDirectory = (attributes & FileAttributes.Directory) != 0;
        if ((attributes & rules.AttributesToSkip) != 0 || (isDirectory && rules.IsDirectoryExcluded(path, name)))
        {
            if (isDirectory)
            {
                RememberSkipped(path);
            }

            return new PreparedChange(path, false, isDirectory, 0, null);
        }

        var modified = TimeStamp.FromDateTime(isDirectory ? Directory.GetLastWriteTimeUtc(path) : File.GetLastWriteTimeUtc(path));
        var isLink = isDirectory && (attributes & FileAttributes.ReparsePoint) != 0 && new DirectoryInfo(path).LinkTarget is not null;
        var subtree = isDirectory && !isLink ? scanner.ScanRoot(path) : null;
        return new PreparedChange(path, true, isDirectory, modified, subtree);
    }

    /// <summary>Applies one change to the index (write lock held).</summary>
    private void Apply(FileIndex index, PreparedChange change, List<string> retry)
    {
        var existing = index.FindPath(change.Path);
        if (!change.Exists)
        {
            if (existing >= 0 && !index.IsRoot(existing))
            {
                index.Remove(existing);
            }

            return;
        }

        if (existing >= 0 && index.IsDirectory(existing) != change.IsDirectory)
        {
            // A file was replaced by a folder of the same name, or vice versa.
            index.Remove(existing);
            existing = -1;
        }

        if (existing < 0)
        {
            var parentPath = Path.GetDirectoryName(change.Path);
            var parent = parentPath is null ? -1 : index.FindPath(parentPath);
            if (parent < 0)
            {
                // Parent not indexed yet (created in the same burst, or under an excluded folder):
                // refresh the parent first; it brings this path along with its sub-tree.
                if (parentPath is not null && !IsUnderSkippedFolder(parentPath) && IsUnderIndexedRoot(index, parentPath))
                {
                    retry.Add(parentPath);
                }

                return;
            }

            existing = index.AddEntry(parent, Path.GetFileName(change.Path), change.IsDirectory, change.Modified);
        }
        else
        {
            index.SetModified(existing, change.Modified);
        }

        if (change.Subtree is { } subtree)
        {
            index.RemoveChildren(existing);
            index.GraftChildren(subtree, subtree.Roots[0], existing);
        }
    }

    /// <summary>Drops tombstones and scattered children once they reach 5% of the index (at least 20,000).</summary>
    private void CompactIfNeeded(FileIndex index)
    {
        var waste = index.DeletedCount + index.ScatteredCount;
        if (waste < Math.Max(20_000, index.TotalCount / 20))
        {
            return;
        }

        var stopwatch = Stopwatch.StartNew();
        FileIndex compacted;
        index.Lock.EnterReadLock();
        try
        {
            compacted = index.Compact();
        }
        finally
        {
            index.Lock.ExitReadLock();
        }

        // Only this thread writes between full scans; if a scan swapped the index meanwhile, drop ours.
        if (_service.TryReplace(index, compacted))
        {
            _log.Info($"Compacted index ({waste:N0} stale slots) in {stopwatch.ElapsedMilliseconds} ms");
        }
    }

    /// <summary>
    /// Checks the ancestors that are not in the index yet (usually none). If one of them is hidden,
    /// system or excluded, the path can never be indexed: remember that folder so later events under it
    /// are dropped immediately (e.g. constant churn under the hidden AppData folder).
    /// </summary>
    private bool HasSkippedAncestor(string path, ExclusionRules rules)
    {
        var index = _service.Index;
        var missing = new List<string>();
        index.Lock.EnterReadLock();
        try
        {
            for (var folder = Path.GetDirectoryName(path); folder is not null; folder = Path.GetDirectoryName(folder))
            {
                if (index.FindPath(folder) >= 0)
                {
                    break;
                }

                if (!IsUnderIndexedRoot(index, folder))
                {
                    // Reached the root level without finding an indexed ancestor.
                    return true;
                }

                missing.Add(folder);
            }
        }
        finally
        {
            index.Lock.ExitReadLock();
        }

        // Outermost first: the highest skipped folder covers the most future events.
        for (var i = missing.Count - 1; i >= 0; i--)
        {
            var folder = missing[i];
            FileAttributes attributes;
            try
            {
                attributes = File.GetAttributes(folder);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return true;
            }

            if ((attributes & rules.AttributesToSkip) != 0 || rules.IsDirectoryExcluded(folder, Path.GetFileName(folder)))
            {
                RememberSkipped(folder);
                return true;
            }
        }

        return false;
    }

    private static bool IsUnderIndexedRoot(FileIndex index, string path)
    {
        foreach (var root in index.Roots)
        {
            var rootPath = index.GetFullPath(root).TrimEnd('\\');
            if (path.Length > rootPath.Length && path.StartsWith(rootPath, StringComparison.OrdinalIgnoreCase) && path[rootPath.Length] == '\\')
            {
                return true;
            }
        }

        return false;
    }

    private void RememberSkipped(string folder)
    {
        lock (_skippedFolders)
        {
            if (_skippedFolders.Count >= MaxKnownSkipped)
            {
                _skippedFolders.Clear();
            }

            _skippedFolders.Add(folder.TrimEnd('\\'));
        }
    }

    private bool IsUnderSkippedFolder(string path)
    {
        lock (_skippedFolders)
        {
            if (_skippedFolders.Count == 0)
            {
                return false;
            }

            for (var folder = Path.GetDirectoryName(path); folder is not null; folder = Path.GetDirectoryName(folder))
            {
                if (_skippedFolders.Contains(folder))
                {
                    return true;
                }
            }

            return false;
        }
    }
}
