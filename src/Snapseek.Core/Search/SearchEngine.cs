using System.Diagnostics;
using Snapseek.Core.Indexing;

namespace Snapseek.Core.Search;

internal readonly struct SearchContext
{
    public SearchContext(FileIndex index, SearchQuery query, string[] tokens, Dictionary<int, int>? boosts, CancellationToken cancellation)
    {
        Index = index;
        Query = query;
        Tokens = tokens;
        Boosts = boosts;
        Cancellation = cancellation;
    }

    public FileIndex Index { get; }
    public SearchQuery Query { get; }
    public string[] Tokens { get; }
    public Dictionary<int, int>? Boosts { get; }
    public CancellationToken Cancellation { get; }
}

/// <summary>
/// Searches a <see cref="FileIndex"/>. Thread-safe: takes the index read lock for the duration of a query.
/// </summary>
public static class SearchEngine
{
    private const int MinEntriesPerPartition = 16 * 1024;
    private const EntryFlags Skipped = EntryFlags.Deleted | EntryFlags.Root;
    private const int PartsPerWorker = 4;

    public static SearchResponse Search(FileIndex index, SearchQuery query, SearchOptions? options = null, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(index);
        ArgumentNullException.ThrowIfNull(query);
        options ??= new SearchOptions();
        cancellation.ThrowIfCancellationRequested();
        if (query.IsEmpty || options.MaxResults <= 0)
        {
            return SearchResponse.Empty(query);
        }

        var stopwatch = Stopwatch.StartNew();
        index.Lock.EnterReadLock();
        try
        {
            var context = new SearchContext(index, query, query.Tokens.ToArray(), ResolveBoosts(index, options.PathBoosts), cancellation);
            var partitions = Partition(index.Count, options.MaxDegreeOfParallelism);

            var strong = Run(context, partitions, options, StrongScan);
            var total = strong.Matches;
            var top = strong.Top;

            // The fuzzy tier only matters when the stronger tiers leave room in the result list.
            if (total < options.MaxResults && context.Tokens.Any(t => t.Length > 1))
            {
                var fuzzy = Run(context, partitions, options, FuzzyScan);
                total += fuzzy.Matches;
                top.AddRange(fuzzy.Top);
            }

            var results = BuildResults(context, top.SortedDescending());
            return new SearchResponse(query, results, total, stopwatch.Elapsed);
        }
        finally
        {
            index.Lock.ExitReadLock();
        }
    }

    private delegate void Scan(in SearchContext context, int startEntry, int endEntry, Collector collector);

    private static Collector Run(SearchContext context, (int Start, int End)[] partitions, SearchOptions options, Scan scan)
    {
        if (partitions.Length == 1)
        {
            var single = new Collector(options.MaxResults);
            scan(context, partitions[0].Start, partitions[0].End, single);
            return single;
        }

        var collectors = new Collector[partitions.Length];
        var parallel = new ParallelOptions
        {
            CancellationToken = context.Cancellation,
            MaxDegreeOfParallelism = options.MaxDegreeOfParallelism,
        };
        Parallel.For(0, partitions.Length, parallel, i =>
        {
            var collector = new Collector(options.MaxResults);
            scan(context, partitions[i].Start, partitions[i].End, collector);
            collectors[i] = collector;
        });

        var merged = new Collector(options.MaxResults);
        foreach (var collector in collectors)
        {
            merged.AddRange(collector);
        }

        return merged;
    }

    /// <summary>Vectorized scan of the folded name buffer for the most selective token.</summary>
    private static void StrongScan(in SearchContext context, int startEntry, int endEntry, Collector collector)
    {
        var index = context.Index;
        var offsets = index.NameOffsets;
        var flags = index.Flags;
        var anchor = context.Tokens[0].AsSpan();
        var startChar = offsets[startEntry];
        var endChar = endEntry < index.Count ? offsets[endEntry] : index.CharCount;
        var buffer = index.Folded.AsSpan(0, endChar);

        var position = startChar;
        var low = startEntry;
        var hits = 0;
        while (position < endChar)
        {
            var relative = buffer[position..].IndexOf(anchor);
            if (relative < 0)
            {
                break;
            }

            var entry = FindEntry(offsets, low, endEntry - 1, position + relative);
            low = entry;
            position = offsets[entry] + index.NameLengths[entry] + 1;

            if ((++hits & 0x3FF) == 0)
            {
                context.Cancellation.ThrowIfCancellationRequested();
            }

            if ((flags[entry] & Skipped) != 0)
            {
                continue;
            }

            if (Scoring.TryScoreStrong(context, entry, out var score))
            {
                collector.Add(score, entry);
            }
        }
    }

    private static void FuzzyScan(in SearchContext context, int startEntry, int endEntry, Collector collector)
    {
        var index = context.Index;
        var flags = index.Flags;
        var lengths = index.NameLengths;
        var shortest = context.Tokens[^1].Length;
        for (var entry = startEntry; entry < endEntry; entry++)
        {
            if ((entry & 0xFFF) == 0)
            {
                context.Cancellation.ThrowIfCancellationRequested();
            }

            if ((flags[entry] & Skipped) != 0 || lengths[entry] < shortest)
            {
                continue;
            }

            if (Scoring.TryScoreFuzzy(context, entry, out var score))
            {
                collector.Add(score, entry);
            }
        }
    }

    /// <summary>Last entry in [low, high] whose name starts at or before <paramref name="charPosition"/>.</summary>
    private static int FindEntry(int[] offsets, int low, int high, int charPosition)
    {
        while (low < high)
        {
            var mid = low + ((high - low + 1) >> 1);
            if (offsets[mid] <= charPosition)
            {
                low = mid;
            }
            else
            {
                high = mid - 1;
            }
        }

        return low;
    }

    /// <summary>
    /// Up to 4 parts per worker: if one pool thread starts late (or runs on a slower core), the others
    /// take its share instead of the whole search waiting for it.
    /// </summary>
    private static (int Start, int End)[] Partition(int count, int maxDegree)
    {
        var parts = Math.Clamp(count / MinEntriesPerPartition, 1, maxDegree <= 1 ? 1 : maxDegree * PartsPerWorker);
        var result = new (int, int)[parts];
        for (var i = 0; i < parts; i++)
        {
            result[i] = ((int)((long)count * i / parts), (int)((long)count * (i + 1) / parts));
        }

        return result;
    }

    private static Dictionary<int, int>? ResolveBoosts(FileIndex index, IReadOnlyDictionary<string, int>? pathBoosts)
    {
        if (pathBoosts is null || pathBoosts.Count == 0)
        {
            return null;
        }

        var result = new Dictionary<int, int>(pathBoosts.Count);
        foreach (var (path, boost) in pathBoosts)
        {
            var entry = index.FindPath(path);
            if (entry >= 0 && boost > 0)
            {
                result[entry] = Math.Min(boost, Scoring.MaxBoost);
            }
        }

        return result;
    }

    private static List<SearchResult> BuildResults(in SearchContext context, IEnumerable<(long Score, int Entry)> ranked)
    {
        var index = context.Index;
        var results = new List<SearchResult>();
        foreach (var (score, entry) in ranked)
        {
            var ranges = new List<MatchRange>(4);
            var kind = Scoring.ComputeHighlights(context, entry, ranges);
            results.Add(new SearchResult(
                index.GetName(entry).ToString(),
                index.GetFullPath(entry),
                index.IsDirectory(entry),
                index.GetModifiedUtc(entry),
                kind,
                score,
                ranges));
        }

        return results;
    }

    /// <summary>Counts matches and keeps the best K (min-heap on score, ties broken by lower entry index).</summary>
    private sealed class Collector
    {
        private readonly PriorityQueue<int, Key> _heap;
        private readonly int _capacity;

        public Collector(int capacity)
        {
            _capacity = capacity;
            _heap = new PriorityQueue<int, Key>(capacity + 1);
        }

        public int Matches { get; private set; }

        public Collector Top => this;

        public void Add(long score, int entry)
        {
            Matches++;
            Offer(new Key(score, entry), entry);
        }

        public void AddRange(Collector other)
        {
            Matches += other.Matches;
            foreach (var (entry, key) in other._heap.UnorderedItems)
            {
                Offer(key, entry);
            }
        }

        private void Offer(Key key, int entry)
        {
            if (_heap.Count < _capacity)
            {
                _heap.Enqueue(entry, key);
            }
            else if (_heap.TryPeek(out _, out var min) && key.CompareTo(min) > 0)
            {
                _heap.EnqueueDequeue(entry, key);
            }
        }

        public IEnumerable<(long Score, int Entry)> SortedDescending() =>
            _heap.UnorderedItems
                .Select(item => (item.Priority.Score, item.Element))
                .OrderByDescending(item => item.Score)
                .ThenBy(item => item.Element)
                .ToList();
    }

    private readonly record struct Key(long Score, int Entry) : IComparable<Key>
    {
        // Lower entry index ranks higher on ties, so results are deterministic.
        public int CompareTo(Key other)
        {
            var byScore = Score.CompareTo(other.Score);
            return byScore != 0 ? byScore : other.Entry.CompareTo(Entry);
        }
    }
}
