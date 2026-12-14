using System.Diagnostics;
using Microsoft.Win32;
using Snapseek.Bench;
using Snapseek.Core;
using Snapseek.Core.Indexing;
using Snapseek.Core.Search;

// Snapseek.Bench query <text> [index.bin]   - run one query against a saved index and print the results
// Snapseek.Bench scan [root] [--low]             - scan a real folder (default C:\) and report time and process memory
// Snapseek.Bench synthetic [entries]        - build a synthetic index (default 2,000,000) and measure
//                                             memory, save/load and query latency (median / p95 of many runs)
return args.FirstOrDefault() switch
{
    "query" when args.Length >= 2 => Query(args[1], args.Length > 2 ? args[2] : AppPaths.IndexFile),
    "scan" => Scan(args.Length > 1 && !args[1].StartsWith('-') ? args[1] : @"C:\", args.Contains("--low")),
    "stats" => Stats(args.Length > 1 ? args[1] : AppPaths.IndexFile),
    "service" => Service(args.Contains("--live")),
    "synthetic" => Synthetic(args.Length > 1 ? int.Parse(args[1], System.Globalization.CultureInfo.InvariantCulture) : 2_000_000),
    _ => Usage(),
};

static int Usage()
{
    Console.WriteLine("Usage: Snapseek.Bench query <text> [index.bin]");
    Console.WriteLine("       Snapseek.Bench scan [root]");
    Console.WriteLine("       Snapseek.Bench synthetic [entries]");
    return 1;
}

static int Query(string text, string file)
{
    var index = IndexStore.Load(file).Index;
    var query = SearchQuery.Parse(text);
    SearchEngine.Search(index, query); // warm-up
    var stopwatch = Stopwatch.StartNew();
    var response = SearchEngine.Search(index, query);
    stopwatch.Stop();
    Console.WriteLine($"{index.LiveCount:N0} entries, '{text}': {response.TotalMatches:N0} matches, {response.Results.Count} shown, {stopwatch.Elapsed.TotalMilliseconds:F2} ms");
    foreach (var result in response.Results.Take(10))
    {
        Console.WriteLine($"  {result.Kind,-9} {result.Score,12:N0}  {result.FullPath}");
    }

    Console.WriteLine($"  kinds: {string.Join(", ", response.Results.GroupBy(r => r.Kind).Select(g => $"{g.Key}={g.Count()}"))}");
    Console.WriteLine($"{"query",-20} {"matches",10} {"median ms",10} {"p95 ms",8} {"max ms",8}");
    Measure(index, text, null);
    return 0;
}

static int Synthetic(int target)
{
    Console.WriteLine($"Machine: {CpuName()}, {Environment.ProcessorCount} logical processors, .NET {Environment.Version}, {Environment.OSVersion.VersionString}");
    Console.WriteLine($"Process: {(Environment.Is64BitProcess ? "x64" : "x86")}, workstation GC, Release build");
    Console.WriteLine();

    var before = GC.GetTotalMemory(forceFullCollection: true);
    var stopwatch = Stopwatch.StartNew();
    var index = SyntheticIndex.Build(target);
    var buildMs = stopwatch.Elapsed.TotalMilliseconds;
    index.TrimExcess();
    var after = GC.GetTotalMemory(forceFullCollection: true);
    var chars = index.CharCount;
    Console.WriteLine($"## Index: {index.TotalCount:N0} entries, {chars:N0} name chars (avg {(double)chars / index.TotalCount:F1} incl. separator)");
    Console.WriteLine($"build (generator + index)   {buildMs,10:F0} ms");
    Console.WriteLine($"managed heap growth         {(after - before) / 1048576.0,10:F1} MB  ({(double)(after - before) / index.TotalCount:F1} bytes/entry)");
    Console.WriteLine($"index arrays (estimate)     {index.EstimateMemoryBytes() / 1048576.0,10:F1} MB");
    Console.WriteLine();

    var file = Path.Combine(AppContext.BaseDirectory, "synthetic-index.bin");
    stopwatch.Restart();
    IndexStore.Save(index, file, "synthetic");
    var saveMs = stopwatch.Elapsed.TotalMilliseconds;
    var loadMs = new List<double>();
    for (var i = 0; i < 5; i++)
    {
        stopwatch.Restart();
        var loaded = IndexStore.Load(file);
        loadMs.Add(stopwatch.Elapsed.TotalMilliseconds);
        if (loaded.Index.TotalCount != index.TotalCount)
        {
            throw new InvalidOperationException("Round trip changed the index.");
        }
    }

    Console.WriteLine("## Persistence");
    Console.WriteLine($"index.bin size              {new FileInfo(file).Length / 1048576.0,10:F1} MB");
    Console.WriteLine($"save                        {saveMs,10:F0} ms");
    Console.WriteLine($"load (5 runs, file cached)  {Median(loadMs),10:F0} ms median, {loadMs.Max():F0} ms max");
    File.Delete(file);
    Console.WriteLine();

    var queries = new[]
    {
        "a", "re", "report", "Report 2023", "budget xlsx", "qrtly", "rprt", "resume", "café", "Projects\\", "zzqx", "invoice final pdf",
    };

    Console.WriteLine("## Search (30 runs each after 3 warm-ups; default parallelism)");
    Console.WriteLine($"{"query",-20} {"matches",10} {"median ms",10} {"p95 ms",8} {"max ms",8}  kinds of top 50");
    foreach (var text in queries)
    {
        Measure(index, text, null);
    }

    Console.WriteLine();
    Console.WriteLine("## Search, single thread (MaxDegreeOfParallelism = 1)");
    foreach (var text in new[] { "re", "report", "rprt", "qrtly" })
    {
        Measure(index, text, new SearchOptions { MaxDegreeOfParallelism = 1 });
    }

    Console.WriteLine();
    Console.WriteLine("## Typing 'quarterly' one key at a time (one search per keystroke, median of 30)");
    var word = "quarterly";
    for (var i = 1; i <= word.Length; i++)
    {
        Measure(index, word[..i], null);
    }

    GC.KeepAlive(index);
    return 0;
}

static int Scan(string root, bool lowPriority)
{
    Console.WriteLine($"before:      {ProcessMemory()}");
    var scanner = new FileScanner(ExclusionRules.Default, Snapseek.Core.Logging.NullLog.Instance);
    for (var run = 1; run <= 3; run++)
    {
        var stopwatch = Stopwatch.StartNew();
        var index = scanner.ScanRoots(new[] { root }, lowPriority: lowPriority);
        Console.WriteLine($"scan {run}: {index.LiveCount:N0} entries in {stopwatch.Elapsed.TotalSeconds:F2} s, arrays {index.EstimateMemoryBytes() / 1048576.0:F1} MB");
        Console.WriteLine($"after scan {run}: {ProcessMemory()}");
        GC.KeepAlive(index);
    }

    GC.Collect();
    GC.WaitForPendingFinalizers();
    GC.Collect();
    Console.WriteLine($"after GC:    {ProcessMemory()}");
    return 0;
}

static int Service(bool live)
{
    // Same pipeline as the app (load saved index, rescan all fixed drives, save), without the UI.
    var file = Path.Combine(AppContext.BaseDirectory, "service-index.bin");
    Console.WriteLine($"start:          {ProcessMemory()}");
    using var service = new Snapseek.Core.Services.IndexService(
        new Snapseek.Core.Services.IndexServiceOptions { IndexFile = file },
        new Snapseek.Core.Services.RecentStore(null));
    using var updater = live ? new Snapseek.Core.Services.LiveUpdater(service) : null;
    service.ScanStarting += (_, _) => Console.WriteLine($"scan starting:  {ProcessMemory()}");
    service.IndexReplaced += (_, index) => Console.WriteLine($"index replaced: {ProcessMemory()} ({index.LiveCount:N0} entries)");
    service.StartAsync().GetAwaiter().GetResult();
    Console.WriteLine($"started:        {ProcessMemory()}");
    Thread.Sleep(5000);
    Console.WriteLine($"after 5 s:      {ProcessMemory()}");
    return 0;
}

static int Stats(string file)
{
    var index = IndexStore.Load(file).Index;
    long same = 0, sameChars = 0, totalChars = 0;
    for (var i = 0; i < index.TotalCount; i++)
    {
        var name = index.GetName(i);
        totalChars += name.Length;
        if (name.SequenceEqual(index.GetFoldedName(i)))
        {
            same++;
            sameChars += name.Length;
        }
    }

    Console.WriteLine($"{index.TotalCount:N0} entries, avg name {(double)totalChars / index.TotalCount:F1} chars");
    Console.WriteLine($"names unchanged by folding: {same:N0} ({100.0 * same / index.TotalCount:F1} %), {100.0 * sameChars / totalChars:F1} % of chars");
    return 0;
}

static string ProcessMemory()
{
    using var process = Process.GetCurrentProcess();
    var info = GC.GetGCMemoryInfo();
    return $"managed {GC.GetTotalMemory(false) / 1048576.0:F1} MB, GC committed {info.TotalCommittedBytes / 1048576.0:F1} MB, private {process.PrivateMemorySize64 / 1048576.0:F1} MB, working set {process.WorkingSet64 / 1048576.0:F1} MB, threads {process.Threads.Count}";
}

static void Measure(FileIndex index, string text, SearchOptions? options)
{
    var query = SearchQuery.Parse(text);
    SearchResponse response = SearchEngine.Search(index, query, options);
    for (var i = 0; i < 2; i++)
    {
        response = SearchEngine.Search(index, query, options);
    }

    var times = new List<double>(30);
    var stopwatch = new Stopwatch();
    var gen0 = GC.CollectionCount(0);
    var gen2 = GC.CollectionCount(2);
    var allocated = GC.GetAllocatedBytesForCurrentThread();
    for (var i = 0; i < 30; i++)
    {
        stopwatch.Restart();
        response = SearchEngine.Search(index, query, options);
        times.Add(stopwatch.Elapsed.TotalMilliseconds);
    }

    var gcs = $"gc0={GC.CollectionCount(0) - gen0} gc2={GC.CollectionCount(2) - gen2}";
    var allocatedKb = (GC.GetTotalAllocatedBytes() > 0 ? GC.GetAllocatedBytesForCurrentThread() - allocated : 0) / 1024.0 / times.Count;
    times.Sort();
    var kinds = string.Join(" ", response.Results.GroupBy(r => r.Kind).Select(g => $"{g.Key}={g.Count()}"));
    Console.WriteLine($"{text,-20} {response.TotalMatches,10:N0} {Median(times),10:F2} {times[(int)Math.Ceiling(times.Count * 0.95) - 1],8:F2} {times[^1],8:F2}  {kinds}  [{gcs}, {allocatedKb:F0} KB/search on caller]");
}

static double Median(List<double> values)
{
    var sorted = values.OrderBy(v => v).ToList();
    return sorted.Count % 2 == 1 ? sorted[sorted.Count / 2] : (sorted[(sorted.Count / 2) - 1] + sorted[sorted.Count / 2]) / 2;
}

static string CpuName()
{
    using var key = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0");
    return (key?.GetValue("ProcessorNameString") as string)?.Trim() ?? "unknown CPU";
}
