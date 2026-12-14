namespace Snapseek.Core.Indexing;

/// <summary>
/// Which folders and attributes are left out of the index.
/// </summary>
/// <remarks>
/// <para><see cref="ExcludedPaths"/> holds either absolute folders ("C:\Windows", excluded with everything below)
/// or relative folder sequences ("AppData\Local\Temp", excluded wherever they occur).
/// Environment variables such as %SystemRoot% are expanded.</para>
/// <para><see cref="ExcludedNames"/> holds folder names excluded at any depth ("node_modules").</para>
/// <para><see cref="HideAppFolders"/> adds <see cref="AppFolderPaths"/>, <see cref="AppFolderNames"/> and every
/// folder whose name starts with '.' (tool caches such as .vscode, .nuget, .cache): installed programs and app
/// data that people rarely look for.</para>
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

    /// <summary>Program installs, app data and Windows maintenance folders (see <see cref="HideAppFolders"/>).</summary>
    public static readonly IReadOnlyList<string> AppFolderPaths = new[]
    {
        "%ProgramFiles%",
        "%ProgramFiles(x86)%",
        "%ProgramW6432%",
        "%ProgramData%",
        @"%SystemDrive%\Recovery",
        @"%SystemDrive%\PerfLogs",
        @"%SystemDrive%\$WinREAgent",
        @"%SystemDrive%\Windows.old",
        @"%SystemDrive%\MSOCache",
        @"%SystemDrive%\OneDriveTemp",
        "AppData",
    };

    /// <summary>Package and cache folders hidden at any depth with <see cref="HideAppFolders"/>.</summary>
    public static readonly IReadOnlyList<string> AppFolderNames = new[] { "__pycache__", "site-packages", "dist-packages" };

    private readonly string[] _absolute;
    private readonly string[] _relative;
    private readonly HashSet<string> _names;
    private readonly string[] _nameArray;

    public ExclusionRules(
        IEnumerable<string>? paths = null,
        IEnumerable<string>? names = null,
        bool includeHidden = false,
        bool includeSystem = false,
        bool hideAppFolders = false)
    {
        var normalized = Normalize(paths ?? DefaultPaths);
        ExcludedPaths = normalized;
        ExcludedNames = (names ?? DefaultNames).Select(n => n.Trim()).Where(n => n.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToArray();

        // Built-in app folders are matched like user rules but kept out of ExcludedPaths/ExcludedNames,
        // which mirror what the user edits in the settings. A built-in variable that is not set on this PC
        // (e.g. %ProgramFiles(x86)% on 32-bit Windows) is dropped.
        var allPaths = hideAppFolders ? normalized.Concat(Normalize(AppFolderPaths, dropUnexpanded: true)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray() : normalized;
        _absolute = allPaths.Where(IsAbsolute).ToArray();
        _relative = allPaths.Where(p => !IsAbsolute(p)).Select(p => p.Trim('\\')).ToArray();
        _names = new HashSet<string>(hideAppFolders ? ExcludedNames.Concat(AppFolderNames) : ExcludedNames, StringComparer.OrdinalIgnoreCase);
        _nameArray = _names.ToArray();
        IncludeHidden = includeHidden;
        IncludeSystem = includeSystem;
        HideAppFolders = hideAppFolders;
    }

    public static ExclusionRules Default { get; } = new();

    public IReadOnlyList<string> ExcludedPaths { get; }

    public IReadOnlyList<string> ExcludedNames { get; }

    public bool IncludeHidden { get; }

    public bool IncludeSystem { get; }

    /// <summary>Also skip program, app data and tool folders (see the class remarks).</summary>
    public bool HideAppFolders { get; }

    public FileAttributes AttributesToSkip =>
        (IncludeHidden ? 0 : FileAttributes.Hidden) | (IncludeSystem ? 0 : FileAttributes.System);

    /// <summary>A stable string that changes whenever the rules change (stored with the index).</summary>
    public string Fingerprint =>
        string.Join('|', ExcludedPaths.Select(p => p.ToUpperInvariant()).Order(StringComparer.Ordinal))
        + "#" + string.Join('|', ExcludedNames.Select(n => n.ToUpperInvariant()))
        + "#" + (IncludeHidden ? "H" : "") + (IncludeSystem ? "S" : "") + (HideAppFolders ? "A" : "");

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

    /// <summary>True for a folder name excluded at any depth.</summary>
    public bool IsNameExcluded(ReadOnlySpan<char> name)
    {
        if (HideAppFolders && name.Length > 1 && name[0] == '.')
        {
            return true;
        }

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

        // Folder-name rules apply to the folders on the path; the last part may be a file, and files are
        // only excluded through their folders (the caller checks a last part that is a folder).
        var parts = below.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        for (var i = 0; i < parts.Length; i++)
        {
            if (_names.Contains(parts[i]) || (i < parts.Length - 1 && IsNameExcluded(parts[i])))
            {
                return true;
            }
        }

        return false;
    }

    private static string[] Normalize(IEnumerable<string> paths, bool dropUnexpanded = false) => paths
        .Select(p => Environment.ExpandEnvironmentVariables(p.Trim()).Replace('/', '\\').TrimEnd('\\'))
        .Where(p => p.Length > 0 && !(dropUnexpanded && p.Contains('%')))
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToArray();

    private static bool IsAbsolute(string path) =>
        (path.Length >= 2 && path[1] == ':') || path.StartsWith(@"\\", StringComparison.Ordinal);
}
