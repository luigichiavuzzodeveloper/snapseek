namespace Snapseek.Core.Indexing;

/// <summary>
/// Which folders and attributes are left out of the index.
/// </summary>
/// <remarks>
/// <para><see cref="ExcludedPaths"/> holds either absolute folders ("C:\Windows", excluded with everything below)
/// or relative folder sequences ("AppData\Local\Temp", excluded wherever they occur).
/// Environment variables such as %SystemRoot% are expanded.</para>
/// <para><see cref="ExcludedNames"/> holds folder names excluded at any depth ("node_modules").</para>
/// </remarks>
public sealed class ExclusionRules
{
    public static readonly IReadOnlyList<string> DefaultPaths = new[]
    {
        @"%SystemRoot%",
        @"AppData\Local\Temp",
    };

    public static readonly IReadOnlyList<string> DefaultNames = new[]
    {
        "$Recycle.Bin",
        "System Volume Information",
        "node_modules",
        ".git",
        "obj",
        "bin",
    };

    private readonly string[] _absolute;
    private readonly string[] _relative;
    private readonly HashSet<string> _names;
    private readonly string[] _nameArray;

    public ExclusionRules(IEnumerable<string>? paths = null, IEnumerable<string>? names = null, bool includeHidden = false, bool includeSystem = false)
    {
        var normalized = (paths ?? DefaultPaths)
            .Select(p => Environment.ExpandEnvironmentVariables(p.Trim()).Replace('/', '\\').TrimEnd('\\'))
            .Where(p => p.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        _absolute = normalized.Where(IsAbsolute).ToArray();
        _relative = normalized.Where(p => !IsAbsolute(p)).Select(p => p.Trim('\\')).ToArray();
        _names = new HashSet<string>(
            (names ?? DefaultNames).Select(n => n.Trim()).Where(n => n.Length > 0),
            StringComparer.OrdinalIgnoreCase);
        _nameArray = _names.ToArray();
        IncludeHidden = includeHidden;
        IncludeSystem = includeSystem;
        ExcludedPaths = normalized;
        ExcludedNames = _names.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static ExclusionRules Default { get; } = new();

    public IReadOnlyList<string> ExcludedPaths { get; }

    public IReadOnlyList<string> ExcludedNames { get; }

    public bool IncludeHidden { get; }

    public bool IncludeSystem { get; }

    public FileAttributes AttributesToSkip =>
        (IncludeHidden ? 0 : FileAttributes.Hidden) | (IncludeSystem ? 0 : FileAttributes.System);

    /// <summary>A stable string that changes whenever the rules change (stored with the index).</summary>
    public string Fingerprint =>
        string.Join('|', ExcludedPaths.Select(p => p.ToUpperInvariant()).Order(StringComparer.Ordinal))
        + "#" + string.Join('|', ExcludedNames.Select(n => n.ToUpperInvariant()))
        + "#" + (IncludeHidden ? "H" : "") + (IncludeSystem ? "S" : "");

    /// <summary>True when a directory with this full path and name must not be indexed or entered.</summary>
    public bool IsDirectoryExcluded(ReadOnlySpan<char> fullPath, ReadOnlySpan<char> name)
    {
        if (IsNameExcluded(name))
        {
            return true;
        }

        fullPath = fullPath.TrimEnd('\\');
        foreach (var absolute in _absolute)
        {
            if (fullPath.Equals(absolute, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        foreach (var relative in _relative)
        {
            if (fullPath.EndsWith(relative, StringComparison.OrdinalIgnoreCase)
                && fullPath.Length > relative.Length
                && fullPath[fullPath.Length - relative.Length - 1] == '\\')
            {
                return true;
            }
        }

        return false;
    }

    public bool IsNameExcluded(ReadOnlySpan<char> name)
    {
        // A handful of names: a linear span compare avoids allocating a string per entry.
        foreach (var excluded in _nameArray)
        {
            if (name.Equals(excluded, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// True when <paramref name="path"/> lies in or below an excluded folder. Relative rules and folder
    /// names are only checked on the part of the path below <paramref name="root"/>, so a root chosen
    /// by the user (even one inside e.g. AppData\Local\Temp) is honoured.
    /// </summary>
    public bool IsPathExcluded(string path, string root)
    {
        path = path.TrimEnd('\\');
        foreach (var absolute in _absolute)
        {
            if (path.StartsWith(absolute, StringComparison.OrdinalIgnoreCase)
                && (path.Length == absolute.Length || path[absolute.Length] == '\\'))
            {
                return true;
            }
        }

        var trimmedRoot = root.TrimEnd('\\');
        var below = path.StartsWith(trimmedRoot, StringComparison.OrdinalIgnoreCase) ? path[trimmedRoot.Length..] : path;
        foreach (var relative in _relative)
        {
            var at = below.IndexOf('\\' + relative, StringComparison.OrdinalIgnoreCase);
            while (at >= 0)
            {
                var end = at + 1 + relative.Length;
                if (end == below.Length || below[end] == '\\')
                {
                    return true;
                }

                at = below.IndexOf('\\' + relative, at + 1, StringComparison.OrdinalIgnoreCase);
            }
        }

        foreach (var part in below.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            if (_names.Contains(part))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsAbsolute(string path) =>
        (path.Length >= 2 && path[1] == ':') || path.StartsWith(@"\\", StringComparison.Ordinal);
}
