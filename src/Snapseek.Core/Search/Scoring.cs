using Snapseek.Core.Text;

namespace Snapseek.Core.Search;

/// <summary>
/// Match classification and score composition.
/// </summary>
/// <remarks>
/// score = tier * <see cref="TierWeight"/> + bonuses. Bonuses other than <see cref="MaxBoost"/> add up
/// to less than one tier, so the match tier always wins (prefix > word start > substring > fuzzy).
/// A boost (recently opened through Snapseek) is at most 1.5 tiers: an item used often outranks any
/// match one tier better, but (apart from the folder bonus) not one two tiers better. One use today
/// gives about a quarter of it.
/// </remarks>
internal static class Scoring
{
    public const long TierWeight = 10_000_000;
    public const int MaxBoost = 15_000_000;

    private const long ExactNameBonus = 2_000_000;
    private const long PreferredDirectoryBonus = 4_000_000;
    private const long CoverageBonus = 1_000_000;
    private const long ShortPathUnit = 500;
    private const int ShortPathLimit = 512;
    private const long EarlyPositionUnit = 1_000;
    private const int EarlyPositionLimit = 64;
    private const int FuzzyBase = 200_000;
    private const int InitialsBonus = 300_000;

    /// <summary>Classifies how <paramref name="token"/> occurs in a name. Returns null when it is not a substring.</summary>
    public static MatchKind? MatchToken(ReadOnlySpan<char> folded, ReadOnlySpan<char> original, ReadOnlySpan<char> token, out int position)
    {
        var pos = folded.IndexOf(token);
        if (pos < 0)
        {
            position = -1;
            return null;
        }

        if (pos == 0)
        {
            position = 0;
            return MatchKind.Prefix;
        }

        var first = pos;
        while (true)
        {
            if (WordBoundaries.IsWordStart(original, pos))
            {
                position = pos;
                return MatchKind.WordStart;
            }

            var next = folded[(pos + 1)..].IndexOf(token);
            if (next < 0)
            {
                break;
            }

            pos += next + 1;
        }

        position = first;
        return MatchKind.Substring;
    }

    /// <summary>
    /// Letters of <paramref name="token"/> in order inside the name. Returns a score &gt;= 0, or -1 if absent.
    /// When <paramref name="positions"/> is not empty it receives the matched indices.
    /// </summary>
    public static int FuzzyMatch(ReadOnlySpan<char> folded, ReadOnlySpan<char> original, ReadOnlySpan<char> token, Span<int> positions)
    {
        if (token.Length > folded.Length)
        {
            return -1;
        }

        // Greedy left-to-right subsequence: cheap rejection for most names. Each step jumps to the
        // next occurrence of the next letter with a vectorized IndexOf instead of testing every char.
        int first = -1, last = -1, wordStarts = 0, from = 0;
        for (var ti = 0; ti < token.Length; ti++)
        {
            var relative = folded[from..].IndexOf(token[ti]);
            if (relative < 0)
            {
                return -1;
            }

            var i = from + relative;
            if (first < 0)
            {
                first = i;
            }

            last = i;
            if (WordBoundaries.IsWordStart(original, i))
            {
                wordStarts++;
            }

            if (!positions.IsEmpty)
            {
                positions[ti] = i;
            }

            from = i + 1;
        }

        // Preferred alignment: every letter on a word start ("set" -> SearchEngineTests).
        var initialsScore = MatchInitials(folded, original, token, positions);
        if (initialsScore >= 0)
        {
            return initialsScore;
        }

        if (!positions.IsEmpty)
        {
            // MatchInitials may have overwritten some slots: redo the greedy alignment.
            for (int i = 0, k = 0; i < folded.Length && k < token.Length; i++)
            {
                if (folded[i] == token[k])
                {
                    positions[k++] = i;
                }
            }
        }

        var gaps = last - first + 1 - token.Length;
        var score = FuzzyBase - (gaps * 4_000) - (Math.Min(first, 50) * 500) + (wordStarts * 10_000);
        return Math.Max(score, 0);
    }

    private static int MatchInitials(ReadOnlySpan<char> folded, ReadOnlySpan<char> original, ReadOnlySpan<char> token, Span<int> positions)
    {
        var k = 0;
        var first = -1;
        for (var i = 0; i < folded.Length && k < token.Length; i++)
        {
            if (folded[i] == token[k] && WordBoundaries.IsWordStart(original, i))
            {
                if (first < 0)
                {
                    first = i;
                }

                if (!positions.IsEmpty)
                {
                    positions[k] = i;
                }

                k++;
            }
        }

        if (k < token.Length)
        {
            return -1;
        }

        return FuzzyBase + InitialsBonus + (Math.Min(token.Length, 20) * 10_000) - (Math.Min(first, 50) * 500);
    }

    public static long Bonuses(in SearchContext context, int entry, int matchedChars, int firstPosition)
    {
        var index = context.Index;
        long bonus = 0;
        var nameLength = index.NameLengths[entry];

        if (context.Query.PreferDirectories && index.IsDirectory(entry))
        {
            bonus += PreferredDirectoryBonus;
        }

        if (context.Boosts is { } boosts && boosts.TryGetValue(entry, out var boost))
        {
            bonus += boost;
        }

        bonus += CoverageBonus * Math.Min(matchedChars, nameLength) / Math.Max(1, (int)nameLength);
        bonus += ShortPathUnit * (ShortPathLimit - Math.Min((int)index.PathLengths[entry], ShortPathLimit));
        if (firstPosition >= 0)
        {
            bonus += EarlyPositionUnit * (EarlyPositionLimit - Math.Min(firstPosition, EarlyPositionLimit));
        }

        return bonus;
    }

    /// <summary>Scores an entry where every token is a substring of the name. False otherwise.</summary>
    public static bool TryScoreStrong(in SearchContext context, int entry, out long score)
    {
        var index = context.Index;
        var folded = index.GetFoldedName(entry);
        var original = index.GetName(entry);
        var tokens = context.Tokens;

        var worst = MatchKind.Prefix;
        var firstPosition = int.MaxValue;
        var matchedChars = 0;
        for (var t = 0; t < tokens.Length; t++)
        {
            var kind = MatchToken(folded, original, tokens[t], out var position);
            if (kind is null)
            {
                score = 0;
                return false;
            }

            if (kind.Value < worst)
            {
                worst = kind.Value;
            }

            firstPosition = Math.Min(firstPosition, position);
            matchedChars += tokens[t].Length;
        }

        score = ((long)worst * TierWeight) + Bonuses(context, entry, matchedChars, firstPosition);
        if (tokens.Length == 1 && IsExactName(folded, tokens[0]))
        {
            score += ExactNameBonus;
        }

        return true;
    }

    /// <summary>
    /// Scores an entry that matches every token at least fuzzily but not every token as a substring.
    /// </summary>
    public static bool TryScoreFuzzy(in SearchContext context, int entry, out long score)
    {
        var index = context.Index;
        var folded = index.GetFoldedName(entry);
        var original = index.GetName(entry);
        var tokens = context.Tokens;

        long fuzzyTotal = 0;
        var matchedChars = 0;
        for (var t = 0; t < tokens.Length; t++)
        {
            var fuzzy = FuzzyMatch(folded, original, tokens[t], Span<int>.Empty);
            if (fuzzy < 0)
            {
                score = 0;
                return false;
            }

            fuzzyTotal += fuzzy;
            matchedChars += tokens[t].Length;
        }

        // Entries where everything is a substring belong to the strong pass.
        var allSubstrings = true;
        for (var t = 0; t < tokens.Length && allSubstrings; t++)
        {
            allSubstrings = folded.IndexOf(tokens[t]) >= 0;
        }

        if (allSubstrings)
        {
            score = 0;
            return false;
        }

        score = (fuzzyTotal / tokens.Length) + Bonuses(context, entry, matchedChars, -1);
        return true;
    }

    private static bool IsExactName(ReadOnlySpan<char> folded, ReadOnlySpan<char> token)
    {
        if (folded.SequenceEqual(token))
        {
            return true;
        }

        var dot = folded.LastIndexOf('.');
        return dot > 0 && folded[..dot].SequenceEqual(token);
    }

    /// <summary>Character ranges to highlight, plus the overall match kind.</summary>
    public static MatchKind ComputeHighlights(in SearchContext context, int entry, List<MatchRange> ranges)
    {
        var index = context.Index;
        var folded = index.GetFoldedName(entry);
        var original = index.GetName(entry);
        var worst = MatchKind.Prefix;
        Span<int> positions = stackalloc int[256];

        foreach (var token in context.Tokens)
        {
            var kind = MatchToken(folded, original, token, out var position);
            if (kind is not null)
            {
                ranges.Add(new MatchRange(position, token.Length));
                if (kind.Value < worst)
                {
                    worst = kind.Value;
                }

                continue;
            }

            worst = MatchKind.Fuzzy;
            Span<int> slots = token.Length <= positions.Length ? positions[..token.Length] : new int[token.Length];
            if (FuzzyMatch(folded, original, token, slots) >= 0)
            {
                foreach (var p in slots)
                {
                    ranges.Add(new MatchRange(p, 1));
                }
            }
        }

        MergeRanges(ranges);
        return worst;
    }

    /// <summary>Sorts and merges overlapping or adjacent ranges in place.</summary>
    public static void MergeRanges(List<MatchRange> ranges)
    {
        if (ranges.Count < 2)
        {
            return;
        }

        ranges.Sort((a, b) => a.Start != b.Start ? a.Start.CompareTo(b.Start) : b.Length.CompareTo(a.Length));
        var write = 0;
        for (var read = 1; read < ranges.Count; read++)
        {
            var current = ranges[write];
            var next = ranges[read];
            if (next.Start <= current.End)
            {
                ranges[write] = new MatchRange(current.Start, Math.Max(current.End, next.End) - current.Start);
            }
            else
            {
                ranges[++write] = next;
            }
        }

        ranges.RemoveRange(write + 1, ranges.Count - write - 1);
    }
}
