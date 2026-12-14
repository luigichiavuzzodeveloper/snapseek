using System.Diagnostics;
using System.Runtime;
using Snapseek.Core.Indexing;
using Snapseek.Core.Logging;
using Snapseek.Core.Search;

namespace Snapseek.Core.Services;

public enum IndexStatus
{
    Starting,
    Loading,
    Scanning,
    Ready,
    Failed,
}

public sealed class IndexServiceOptions
{
    public string IndexFile { get; init; } = AppPaths.IndexFile;

    public Func<IReadOnlyList<string>> RootsProvider { get; init; } = FileScanner.GetFixedDriveRoots;

    public ExclusionRules Rules { get; init; } = ExclusionRules.Default;

    /// <summary>Scan threads run in Windows background mode (low CPU and I/O priority).</summary>
    public bool LowPriority { get; init; } = true;
}

/// <summary>
/// Owns the live <see cref="FileIndex"/>: loads it from disk, (re)builds it in the background,
/// swaps in new versions atomically and answers searches.
/// </summary>
public sealed class IndexService : IDisposable
{
    private readonly IndexServiceOptions _options;
    private readonly RecentStore _recents;
    private readonly ILog _log;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _scanGate = new();
    private FileIndex _index = new();
    private ExclusionRules _rules;
    private IReadOnlyList<string> _roots = Array.Empty<string>();
    private Task? _currentScan;
    private bool _rescanRequested;
    private Timer? _periodic;

    public IndexService(IndexServiceOptions options, RecentStore recents, ILog? log = null)
    {
        _options = options;
        _recents = recents;
        _log = log ?? NullLog.Instance;
        _rules = options.Rules;
    }

    public event EventHandler? StatusChanged;

    /// <summary>Raised on a background thread just before a full scan starts reading the disk.</summary>
    public event EventHandler? ScanStarting;

    /// <summary>Raised after a new index replaced the previous one (argument: the new index).</summary>
    public event EventHandler<FileIndex>? IndexReplaced;

    public FileIndex Index => Volatile.Read(ref _index);

    public IndexStatus Status { get; private set; } = IndexStatus.Starting;

    /// <summary>Entries seen by the running scan (for progress display).</summary>
    public long ScanProgress { get; private set; }

    public ExclusionRules Rules => Volatile.Read(ref _rules);

    public IReadOnlyList<string> Roots => Volatile.Read(ref _roots);

    public RecentStore Recents => _recents;

    /// <summary>Loads the saved index (if compatible) and then refreshes it with a background scan.</summary>
    public Task StartAsync()
    {
        return Task.Run(async () =>
        {
            Volatile.Write(ref _roots, _options.RootsProvider());
            SetStatus(IndexStatus.Loading);
            if (TryLoadSaved())
            {
                SetStatus(IndexStatus.Ready);
            }

            await RescanAsync().ConfigureAwait(false);
        });
    }

    /// <summary>Starts a full re-scan, or joins the one already running (a further one is queued).</summary>
    public Task RescanAsync()
    {
        lock (_scanGate)
        {
            if (_currentScan is { IsCompleted: false })
            {
                _rescanRequested = true;
                return _currentScan;
            }

            _currentScan = Task.Run(ScanLoopAsync);
            return _currentScan;
        }
    }

    /// <summary>Applies new exclusion rules; triggers a re-scan when they differ.</summary>
    public Task ApplyRulesAsync(ExclusionRules rules)
    {
        var previous = Interlocked.Exchange(ref _rules, rules);
        return previous.Fingerprint == rules.Fingerprint ? Task.CompletedTask : RescanAsync();
    }

    public SearchResponse Search(string text, CancellationToken cancellation, int maxResults = SearchOptions.DefaultMaxResults)
    {
        var options = new SearchOptions { MaxResults = maxResults, PathBoosts = _recents.GetBoosts() };
        return SearchEngine.Search(Index, SearchQuery.Parse(text), options, cancellation);
    }

    public void Dispose()
    {
        _periodic?.Dispose();
        _lifetime.Cancel();
        try
        {
            _currentScan?.Wait(TimeSpan.FromSeconds(3));
        }
        catch (AggregateException ex)
        {
            _log.Debug($"Scan ended with {ex.InnerException?.GetType().Name} during shutdown");
        }

        _lifetime.Dispose();
    }

    private async Task ScanLoopAsync()
    {
        do
        {
            lock (_scanGate)
            {
                _rescanRequested = false;
            }

            await ScanOnceAsync().ConfigureAwait(false);
        }
        while (ShouldRepeat());

        bool ShouldRepeat()
        {
            lock (_scanGate)
            {
                return _rescanRequested && !_lifetime.IsCancellationRequested;
            }
        }
    }

    private async Task ScanOnceAsync()
    {
        var token = _lifetime.Token;
        var rules = Rules;
        var roots = _options.RootsProvider();
        Volatile.Write(ref _roots, roots);
        if (Index.LiveCount == 0)
        {
            SetStatus(IndexStatus.Scanning);
        }

        var stopwatch = Stopwatch.StartNew();
        ScanStarting?.Invoke(this, EventArgs.Empty);
        try
        {
            var scanner = new FileScanner(rules, _log);
            // Pre-size from the current index (+3%) so a re-scan does not regrow its arrays.
            var current = Index;
            var hint = current.TotalCount > 0
                ? ((int)Math.Min(Array.MaxLength, current.TotalCount * 1.03), (int)Math.Min(Array.MaxLength, current.CharCount * 1.03))
                : ((int, int)?)null;
            var fresh = scanner.ScanRoots(roots, new InlineProgress(p => ScanProgress = p.Entries), token, _options.LowPriority, hint);
            _log.Info($"Full scan of {roots.Count} root(s): {fresh.LiveCount:N0} entries in {stopwatch.Elapsed.TotalSeconds:F1}s");

            Replace(fresh);
            SetStatus(IndexStatus.Ready);
            await Task.Run(() => SaveIndex(fresh, rules, roots), token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _log.Info("Scan cancelled");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or AggregateException)
        {
            _log.Error("Scan failed", ex);
            if (Index.LiveCount == 0)
            {
                SetStatus(IndexStatus.Failed);
            }
        }
    }

    private void Replace(FileIndex fresh)
    {
        Interlocked.Exchange(ref _index, fresh);
        IndexReplaced?.Invoke(this, fresh);

        // The previous index lived on the large object heap: give that memory back now.
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(2, GCCollectionMode.Optimized, blocking: false, compacting: true);
    }

    /// <summary>Swaps in <paramref name="replacement"/> only if <paramref name="expected"/> is still current (used by compaction).</summary>
    internal bool TryReplace(FileIndex expected, FileIndex replacement)
    {
        if (Interlocked.CompareExchange(ref _index, replacement, expected) != expected)
        {
            return false;
        }

        IndexReplaced?.Invoke(this, replacement);
        return true;
    }

    /// <summary>Starts periodic low-priority full re-scans (a safety net for missed watcher events).</summary>
    public void StartPeriodicRescan(TimeSpan interval)
    {
        _periodic?.Dispose();
        _periodic = interval > TimeSpan.Zero
            ? new Timer(_ => _ = RescanAsync(), null, interval, interval)
            : null;
    }

    private bool TryLoadSaved()
    {
        var file = _options.IndexFile;
        if (!File.Exists(file))
        {
            return false;
        }

        try
        {
            var stopwatch = Stopwatch.StartNew();
            var loaded = IndexStore.Load(file);
            if (loaded.Fingerprint != Fingerprint(Rules, Roots))
            {
                _log.Info("Saved index was built with different rules or drives; rebuilding");
                return false;
            }

            Replace(loaded.Index);
            _log.Info($"Loaded index: {loaded.Index.LiveCount:N0} entries in {stopwatch.ElapsedMilliseconds} ms (saved {loaded.SavedUtc:u})");
            return true;
        }
        catch (InvalidDataException ex)
        {
            _log.Warn("Saved index is unusable; rebuilding", ex);
            return false;
        }
        catch (IOException ex)
        {
            _log.Warn("Cannot read saved index; rebuilding", ex);
            return false;
        }
    }

    private void SaveIndex(FileIndex index, ExclusionRules rules, IReadOnlyList<string> roots)
    {
        try
        {
            var stopwatch = Stopwatch.StartNew();
            IndexStore.Save(index, _options.IndexFile, Fingerprint(rules, roots));
            _log.Info($"Saved index in {stopwatch.ElapsedMilliseconds} ms");
        }
        catch (IOException ex)
        {
            _log.Warn("Cannot save index", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            _log.Warn("Cannot save index", ex);
        }
    }

    /// <summary>Saves the current index now (e.g. on exit, to keep live updates).</summary>
    public void SaveNow()
    {
        if (Status == IndexStatus.Ready)
        {
            SaveIndex(Index, Rules, Roots);
        }
    }

    internal static string Fingerprint(ExclusionRules rules, IReadOnlyList<string> roots) =>
        rules.Fingerprint + "#roots:" + string.Join('|', roots.Select(r => r.ToUpperInvariant()).Order(StringComparer.Ordinal));

    private void SetStatus(IndexStatus status)
    {
        Status = status;
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Progress callback that runs on the reporting thread (no SynchronizationContext hop).</summary>
    private sealed class InlineProgress(Action<ScanProgress> report) : IProgress<ScanProgress>
    {
        public void Report(ScanProgress value) => report(value);
    }
}
