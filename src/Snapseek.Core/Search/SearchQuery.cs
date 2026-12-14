using Snapseek.Core.Text;

namespace Snapseek.Core.Search;

/// <summary>A parsed query: folded tokens that must all appear in the name.</summary>
public sealed class SearchQuery
{
    private SearchQuery(string text, string[] tokens, bool preferDirectories)
    {
        Text = text;
        Tokens = tokens;
        PreferDirectories = preferDirectories;
    }

    public string Text { get; }

    /// <summary>Folded tokens, longest first (the first one is the most selective).</summary>
    public IReadOnlyList<string> Tokens { get; }

    /// <summary>True when the query ends with a path separator ("docs\"): folders get a bonus.</summary>
    public bool PreferDirectories { get; }

    public bool IsEmpty => Tokens.Count == 0;

    public static SearchQuery Parse(string? text)
    {
        text ??= string.Empty;
        var trimmed = text.Trim();
        var preferDirectories = trimmed.EndsWith('\\') || trimmed.EndsWith('/');

        var tokens = trimmed
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => t.Trim('"').TrimEnd('\\', '/'))
            .Where(t => t.Length > 0)
            .Select(CharFolding.Fold)
            .Distinct(StringComparer.Ordinal)
            .OrderByDescending(t => t.Length)
            .ThenBy(t => t, StringComparer.Ordinal)
            .ToArray();

        return new SearchQuery(text, tokens, preferDirectories);
    }

    public override string ToString() => Text;
}
