using System.Reflection;
using System.Resources;
using Snapseek.App.Controls;
using Snapseek.App.Resources;
using Snapseek.App.ViewModels;
using Snapseek.Core.Search;

namespace Snapseek.Tests;

public class AppLogicTests
{
    [Fact]
    public void SegmentsSplitNameIntoPlainAndMatchedRuns()
    {
        var segments = ResultItemViewModel.BuildSegments("annual report.pdf", new[] { new MatchRange(0, 6), new MatchRange(7, 6) });

        Assert.Equal(
            new[] { new TextSegment("annual", true), new TextSegment(" ", false), new TextSegment("report", true), new TextSegment(".pdf", false) },
            segments);
    }

    [Fact]
    public void SegmentsTolerateOutOfRangeMatches()
    {
        var segments = ResultItemViewModel.BuildSegments("abc", new[] { new MatchRange(2, 10) });

        Assert.Equal(new[] { new TextSegment("ab", false), new TextSegment("c", true) }, segments);
    }

    [Fact]
    public void FolderIsTheContainingDirectory()
    {
        var item = new ResultItemViewModel("x.txt", @"C:\a\b\x.txt", false, Array.Empty<MatchRange>(), 0);

        Assert.Equal(@"C:\a\b", item.Folder);
        Assert.Equal(@"x.txt, C:\a\b", item.AccessibleName);
    }

    [Fact]
    public void MiddleEllipsisKeepsStartAndEnd()
    {
        const string path = @"C:\Users\someone\Documents\Projects\2026\Snapseek\src\Snapseek.Core";
        double Measure(string s) => s.Length; // one unit per character

        Assert.Equal(path, MiddleEllipsis.Trim(path, path.Length, Measure));
        var trimmed = MiddleEllipsis.Trim(path, 30, Measure);

        Assert.Equal(30, trimmed.Length);
        Assert.Contains(MiddleEllipsis.Ellipsis, trimmed);
        Assert.StartsWith(@"C:\Users\", trimmed);
        Assert.EndsWith(@"Snapseek.Core", trimmed);
    }

    [Fact]
    public void MiddleEllipsisDegradesToEllipsisOnly()
    {
        Assert.Equal(MiddleEllipsis.Ellipsis, MiddleEllipsis.Trim("abcdef", 0.5, s => s.Length));
        Assert.Equal(string.Empty, MiddleEllipsis.Trim(string.Empty, 0, s => s.Length));
    }

    [Fact]
    public void EveryResourceStringHasATypedPropertyAndViceVersa()
    {
        var manager = new ResourceManager("Snapseek.App.Resources.Strings", typeof(Strings).Assembly);
        using var set = manager.GetResourceSet(System.Globalization.CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: true)!;
        var keys = set.Cast<System.Collections.DictionaryEntry>().Select(e => (string)e.Key).Order().ToArray();
        var properties = typeof(Strings).GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Where(p => p.PropertyType == typeof(string))
            .Select(p => p.Name)
            .Order()
            .ToArray();

        Assert.NotEmpty(keys);
        Assert.Equal(keys, properties);
        Assert.Equal("Search files and folders…", Strings.SearchPlaceholder);
    }
}
