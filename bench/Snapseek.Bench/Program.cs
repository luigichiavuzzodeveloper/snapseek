using System.Diagnostics;
using Snapseek.Core;
using Snapseek.Core.Indexing;
using Snapseek.Core.Search;

// Snapseek.Bench query <text> [index.bin]   - run one query against a saved index and print the results
return args.FirstOrDefault() switch
{
    "query" when args.Length >= 2 => Query(args[1], args.Length > 2 ? args[2] : AppPaths.IndexFile),
    _ => Usage(),
};

static int Usage()
{
    Console.WriteLine("Usage: Snapseek.Bench query <text> [index.bin]");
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
    return 0;
}
