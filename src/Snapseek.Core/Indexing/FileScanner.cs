using System.Diagnostics;
using System.IO.Enumeration;
using Snapseek.Core.Logging;

namespace Snapseek.Core.Indexing;

public readonly record struct ScanProgress(long Entries, string CurrentDirectory);

/// <summary>
/// Walks folders breadth-first and builds a <see cref="FileIndex"/> with contiguous child blocks.
/// Inaccessible folders are skipped, symbolic links and junctions are listed but never entered.
/// </summary>
public sealed class FileScanner
{
    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(250);

    private readonly ExclusionRules _rules;
    private readonly ILog _log;
    private readonly LogLevel _summaryLevel;

    /// <param name="summaryLevel">Level of the per-root summary line (live updates use Debug to stay quiet).</param>
    public FileScanner(ExclusionRules rules, ILog? log = null, LogLevel summaryLevel = LogLevel.Info)
    {
        _rules = rules;
        _log = log ?? NullLog.Instance;
        _summaryLevel = summaryLevel;
    }

    public ExclusionRules Rules => _rules;

    /// <summary>Roots of all ready fixed drives, e.g. "C:\".</summary>
    public static IReadOnlyList<string> GetFixedDriveRoots()
    {
        var roots = new List<string>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType == DriveType.Fixed && drive.IsReady)
                {
                    roots.Add(drive.RootDirectory.FullName);
                }
            }
            catch (IOException ex)
            {
                // A drive can disappear or fail between enumeration and query.
                Debug.WriteLine($"Skipping drive {drive.Name}: {ex.Message}");
            }
        }

        return roots;
    }

    /// <summary>
    /// Scans several roots (one background-priority thread each) and merges them into one index.
    /// <paramref name="sizeHint"/> (e.g. the previous index size) pre-sizes the result to avoid regrowth.
    /// </summary>
    public FileIndex ScanRoots(
        IReadOnlyList<string> roots,
        IProgress<ScanProgress>? progress = null,
        CancellationToken cancellation = default,
        bool lowPriority = true,
        (int Entries, int Chars)? sizeHint = null)
    {
        var singleHint = roots.Count == 1 ? sizeHint : null;
        var counter = new ProgressCounter(progress);
        var tasks = roots
            .Select(root => Task.Factory.StartNew(
                () =>
                {
                    using var mode = lowPriority ? BackgroundMode.Enter() : null;
                    return ScanRoot(root, counter, cancellation, singleHint);
                },
                cancellation,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default))
            .ToArray();

        try
        {
            Task.WaitAll(tasks, cancellation);
        }
        catch (AggregateException ex) when (ex.InnerExceptions.All(e => e is OperationCanceledException))
        {
            throw new OperationCanceledException(cancellation);
        }

        var results = tasks.Select(t => t.Result).ToArray();
        if (results.Length == 1)
        {
            results[0].TrimExcess();
            return results[0];
        }

        var merged = sizeHint is { } hint ? new FileIndex(hint.Entries, hint.Chars) : new FileIndex();
        foreach (var part in results)
        {
            merged.CopyTreesFrom(part, part.Roots);
        }

        merged.TrimExcess();
        return merged;
    }

    /// <summary>Scans one folder tree into a new index whose single root is <paramref name="rootPath"/>.</summary>
    public FileIndex ScanRoot(string rootPath, IProgress<ScanProgress>? progress = null, CancellationToken cancellation = default)
    {
        return ScanRoot(rootPath, new ProgressCounter(progress), cancellation, null);
    }

    private FileIndex ScanRoot(string rootPath, ProgressCounter counter, CancellationToken cancellation, (int Entries, int Chars)? sizeHint)
    {
        var stopwatch = Stopwatch.StartNew();
        var index = sizeHint is { } hint ? new FileIndex(hint.Entries, hint.Chars) : new FileIndex();
        var enumerationRoot = rootPath.EndsWith(':') ? rootPath + "\\" : rootPath;
        var rootModified = 0u;
        try
        {
            rootModified = TimeStamp.FromDateTime(Directory.GetLastWriteTimeUtc(enumerationRoot));
        }
        catch (IOException ex)
        {
            _log.Warn($"Cannot read root timestamp of {enumerationRoot}", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            _log.Warn($"Cannot read root timestamp of {enumerationRoot}", ex);
        }

        var root = index.AddRoot(rootPath.TrimEnd('\\'), rootModified);
        var queue = new Queue<(int Entry, string Path)>();
        queue.Enqueue((root, enumerationRoot));
        var skipped = 0;
        var pending = new List<(int Entry, string Path)>();

        while (queue.Count > 0)
        {
            cancellation.ThrowIfCancellationRequested();
            var (directory, path) = queue.Dequeue();
            pending.Clear();
            index.BeginChildren(directory);
            try
            {
                EnumerateDirectory(index, directory, path, pending, counter, cancellation);
            }
            catch (UnauthorizedAccessException ex)
            {
                skipped++;
                _log.Debug($"Access denied: {path} ({ex.Message})");
            }
            catch (IOException ex)
            {
                skipped++;
                _log.Debug($"Cannot list {path} ({ex.Message})");
            }
            finally
            {
                index.EndChildren();
            }

            foreach (var item in pending)
            {
                queue.Enqueue(item);
            }
        }

        _log.Write(_summaryLevel, $"Scanned {enumerationRoot}: {index.TotalCount:N0} entries in {stopwatch.Elapsed.TotalSeconds:F1}s, {skipped} folders skipped");
        return index;
    }

    private void EnumerateDirectory(FileIndex index, int directory, string path, List<(int Entry, string Path)> pending, ProgressCounter counter, CancellationToken cancellation)
    {
        var options = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            RecurseSubdirectories = false,
            ReturnSpecialDirectories = false,
            AttributesToSkip = _rules.AttributesToSkip,
            BufferSize = 64 * 1024,
        };

        var rules = _rules;
        var enumerable = new FileSystemEnumerable<int>(
            path,
            (ref FileSystemEntry entry) =>
            {
                var isDirectory = entry.IsDirectory;
                var added = index.AddEntry(directory, entry.FileName, isDirectory, TimeStamp.FromDateTimeOffset(entry.LastWriteTimeUtc));
                if (isDirectory)
                {
                    var fullPath = entry.ToFullPath();
                    if ((entry.Attributes & FileAttributes.ReparsePoint) == 0 || !IsLinkOrJunction(fullPath))
                    {
                        pending.Add((added, fullPath));
                    }
                }

                return added;
            },
            options)
        {
            ShouldIncludePredicate = (ref FileSystemEntry entry) =>
                !entry.IsDirectory || !rules.IsDirectoryExcluded(Path.Join(entry.Directory, entry.FileName), entry.FileName),
        };

        foreach (var unused in enumerable)
        {
            counter.Increment(path, cancellation);
        }
    }

    /// <summary>Symbolic links and junctions are not followed (cycles, duplicates). Cloud placeholders are.</summary>
    private bool IsLinkOrJunction(string path)
    {
        try
        {
            return new DirectoryInfo(path).LinkTarget is not null;
        }
        catch (IOException ex)
        {
            _log.Debug($"Cannot read reparse point {path}: {ex.Message}");
            return true;
        }
        catch (UnauthorizedAccessException ex)
        {
            _log.Debug($"Cannot read reparse point {path}: {ex.Message}");
            return true;
        }
    }

    /// <summary>Thread-safe entry counter that reports progress at most every 250 ms.</summary>
    private sealed class ProgressCounter(IProgress<ScanProgress>? progress)
    {
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private long _count;
        private long _lastReportTicks = -ProgressInterval.Ticks;

        public void Increment(string currentDirectory, CancellationToken cancellation)
        {
            var count = Interlocked.Increment(ref _count);
            if ((count & 0x3FF) != 0)
            {
                return;
            }

            cancellation.ThrowIfCancellationRequested();
            var now = _clock.Elapsed.Ticks;
            var last = Interlocked.Read(ref _lastReportTicks);
            if (progress is not null && now - last >= ProgressInterval.Ticks
                && Interlocked.CompareExchange(ref _lastReportTicks, now, last) == last)
            {
                progress.Report(new ScanProgress(count, currentDirectory));
            }
        }
    }
}
