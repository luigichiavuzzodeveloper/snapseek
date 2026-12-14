using System.Windows.Media;
using Snapseek.Core.Search;

namespace Snapseek.App.ViewModels;

/// <summary>A piece of the result name: matched pieces are highlighted.</summary>
public readonly record struct TextSegment(string Text, bool IsMatch);

public sealed class ResultItemViewModel : ObservableObject
{
    private ImageSource? _icon;

    public ResultItemViewModel(SearchResult result, int position)
        : this(result.Name, result.FullPath, result.IsDirectory, result.NameMatches, position)
    {
    }

    public ResultItemViewModel(string name, string fullPath, bool isDirectory, IReadOnlyList<MatchRange> matches, int position)
    {
        Name = name;
        FullPath = fullPath;
        IsDirectory = isDirectory;
        Position = position;
        Folder = Path.GetDirectoryName(fullPath) ?? fullPath;
        Segments = BuildSegments(name, matches);
    }

    public string Name { get; }

    public string FullPath { get; }

    /// <summary>Containing folder, shown under the name.</summary>
    public string Folder { get; }

    public bool IsDirectory { get; }

    /// <summary>Row number, used to stagger the entry animation.</summary>
    public int Position { get; }

    public IReadOnlyList<TextSegment> Segments { get; }

    public string AccessibleName => $"{Name}, {Folder}";

    public ImageSource? Icon
    {
        get => _icon;
        set => SetProperty(ref _icon, value);
    }

    /// <summary>Splits the name into plain and matched runs (ranges are sorted and merged by the engine).</summary>
    public static IReadOnlyList<TextSegment> BuildSegments(string name, IReadOnlyList<MatchRange> matches)
    {
        var segments = new List<TextSegment>(matches.Count * 2 + 1);
        var position = 0;
        foreach (var match in matches)
        {
            var start = Math.Clamp(match.Start, position, name.Length);
            var end = Math.Clamp(match.End, start, name.Length);
            if (start > position)
            {
                segments.Add(new TextSegment(name[position..start], false));
            }

            if (end > start)
            {
                segments.Add(new TextSegment(name[start..end], true));
            }

            position = end;
        }

        if (position < name.Length)
        {
            segments.Add(new TextSegment(name[position..], false));
        }

        return segments;
    }

    public override string ToString() => AccessibleName;
}
