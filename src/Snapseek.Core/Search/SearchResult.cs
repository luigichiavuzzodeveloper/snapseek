namespace Snapseek.Core.Search;

public enum MatchKind
{
    Fuzzy = 0,
    Substring = 1,
    WordStart = 2,
    Prefix = 3,
}

/// <summary>A run of matched characters inside the result name.</summary>
public readonly record struct MatchRange(int Start, int Length)
{
    public int End => Start + Length;
}

public sealed record SearchResult(
    string Name,
    string FullPath,
    bool IsDirectory,
    DateTime ModifiedUtc,
    MatchKind Kind,
    long Score,
    IReadOnlyList<MatchRange> NameMatches);

public sealed record SearchResponse(
    SearchQuery Query,
    IReadOnlyList<SearchResult> Results,
    int TotalMatches,
    TimeSpan Elapsed)
{
    public static SearchResponse Empty(SearchQuery query) => new(query, Array.Empty<SearchResult>(), 0, TimeSpan.Zero);
}

public sealed class SearchOptions
{
    public const int DefaultMaxResults = 50;

    public int MaxResults { get; init; } = DefaultMaxResults;

    /// <summary>Extra score for specific full paths (e.g. recently opened items), 0..<see cref="Scoring.MaxBoost"/>.</summary>
    public IReadOnlyDictionary<string, int>? PathBoosts { get; init; }

    /// <summary>Upper bound for worker threads; defaults to half the logical processors.</summary>
    public int MaxDegreeOfParallelism { get; init; } = Math.Max(1, Environment.ProcessorCount / 2);
}
