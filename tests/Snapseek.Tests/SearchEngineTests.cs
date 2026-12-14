using Snapseek.Core.Indexing;
using Snapseek.Core.Search;

namespace Snapseek.Tests;

public class SearchEngineTests
{
    private static SearchResponse Search(FileIndex index, string query, SearchOptions? options = null) =>
        SearchEngine.Search(index, SearchQuery.Parse(query), options);

    private static string[] Names(SearchResponse response) => response.Results.Select(r => r.Name).ToArray();

    [Fact]
    public void TiersRankPrefixThenWordStartThenSubstringThenFuzzy()
    {
        var index = TestIndex.FromPaths(
            @"C:\data\r_x_e_p.txt",
            @"C:\data\unrepeatable.txt",
            @"C:\data\my-report.txt",
            @"C:\data\report.docx");

        var response = Search(index, "rep");

        Assert.Equal(new[] { "report.docx", "my-report.txt", "unrepeatable.txt", "r_x_e_p.txt" }, Names(response));
        Assert.Equal(
            new[] { MatchKind.Prefix, MatchKind.WordStart, MatchKind.Substring, MatchKind.Fuzzy },
            response.Results.Select(r => r.Kind).ToArray());
    }

    [Theory]
    [InlineData("annual_report.pdf")]
    [InlineData("annual-report.pdf")]
    [InlineData("annual.report.pdf")]
    [InlineData("annual report.pdf")]
    [InlineData("AnnualReport.pdf")]
    [InlineData("ANNUALReport.pdf")]
    [InlineData("annual2024report.pdf")]
    public void WordStartsAfterSeparatorsCamelCaseAndDigits(string name)
    {
        var index = TestIndex.FromPaths(@"C:\x\" + name);

        var result = Assert.Single(Search(index, "report").Results);

        Assert.Equal(MatchKind.WordStart, result.Kind);
        Assert.Equal(name.IndexOf("eport", StringComparison.OrdinalIgnoreCase) - 1, result.NameMatches[0].Start);
    }

    [Fact]
    public void LowercaseRunInsideWordIsOnlySubstring()
    {
        var index = TestIndex.FromPaths(@"C:\x\Annualreport.pdf");

        Assert.Equal(MatchKind.Substring, Assert.Single(Search(index, "report").Results).Kind);
    }

    [Fact]
    public void FuzzyMatchesLettersInOrderAndHighlightsEachLetter()
    {
        var index = TestIndex.FromPaths(@"C:\src\SearchEngineTests.cs");

        var result = Assert.Single(Search(index, "set").Results);

        Assert.Equal(MatchKind.Fuzzy, result.Kind);
        Assert.Equal(new[] { new MatchRange(0, 1), new MatchRange(6, 1), new MatchRange(12, 1) }, result.NameMatches);
    }

    [Fact]
    public void FuzzyRequiresLettersInOrder()
    {
        var index = TestIndex.FromPaths(@"C:\src\abc.txt");

        Assert.Empty(Search(index, "cba").Results);
    }

    [Fact]
    public void MultipleWordsMustAllAppear()
    {
        var index = TestIndex.FromPaths(
            @"C:\docs\annual report 2024.pdf",
            @"C:\docs\report.pdf",
            @"C:\docs\2024 budget.xlsx");

        var response = Search(index, "report 2024");

        Assert.Equal("annual report 2024.pdf", Assert.Single(response.Results).Name);
        Assert.Equal(1, response.TotalMatches);
    }

    [Fact]
    public void MultipleWordsHighlightEveryToken()
    {
        var index = TestIndex.FromPaths(@"C:\docs\annual report 2024.pdf");

        var result = Assert.Single(Search(index, "2024 annual").Results);

        Assert.Equal(new[] { new MatchRange(0, 6), new MatchRange(14, 4) }, result.NameMatches);
    }

    [Theory]
    [InlineData("cafe")]
    [InlineData("CAFÉ")]
    [InlineData("Café")]
    [InlineData("cAfE")]
    public void IgnoresCaseAndAccents(string query)
    {
        var index = TestIndex.FromPaths(@"C:\menus\Café Menu.pdf");

        var result = Assert.Single(Search(index, query).Results);

        Assert.Equal(MatchKind.Prefix, result.Kind);
        Assert.Equal(new MatchRange(0, 4), result.NameMatches[0]);
    }

    [Fact]
    public void MatchesAccentedQueryAgainstPlainName()
    {
        var index = TestIndex.FromPaths(@"C:\x\resume.docx", @"C:\x\Ærø.txt");

        Assert.Equal("resume.docx", Assert.Single(Search(index, "résumé").Results).Name);
        Assert.Equal("Ærø.txt", Assert.Single(Search(index, "æro").Results).Name);
    }

    [Fact]
    public void FindsEntriesWithVeryLongPaths()
    {
        var deep = @"C:\" + string.Join('\\', Enumerable.Range(0, 40).Select(i => $"folder{i:00}")) + @"\needle.txt";
        Assert.True(deep.Length > 300);
        var index = TestIndex.FromPaths(deep);

        var result = Assert.Single(Search(index, "needle").Results);

        Assert.Equal(deep, result.FullPath);
    }

    [Fact]
    public void SupportsUnicodeNamesIncludingSurrogatePairs()
    {
        var index = TestIndex.FromPaths(
            @"C:\x\報告書.txt",
            @"C:\x\🎉party.txt",
            @"C:\x\Ελληνικά.doc",
            @"C:\x\Привет мир.txt");

        Assert.Equal("報告書.txt", Assert.Single(Search(index, "報告").Results).Name);
        var party = Assert.Single(Search(index, "party").Results);
        Assert.Equal(new MatchRange(2, 5), party.NameMatches[0]);
        Assert.Equal("Ελληνικά.doc", Assert.Single(Search(index, "ελληνικα").Results).Name);
        Assert.Equal("Привет мир.txt", Assert.Single(Search(index, "МИР").Results).Name);
    }

    [Fact]
    public void TrailingBackslashPrefersFolders()
    {
        var index = TestIndex.FromPaths(@"C:\docs.txt", @"C:\projects\work\docs-2023\");

        Assert.Equal("docs.txt", Search(index, "docs").Results[0].Name);

        var preferFolders = Search(index, @"docs\");
        Assert.True(preferFolders.Results[0].IsDirectory);
        Assert.Equal(@"C:\projects\work\docs-2023", preferFolders.Results[0].FullPath);
    }

    [Fact]
    public void ShorterPathsRankFirstWhenMatchIsEqual()
    {
        var index = TestIndex.FromPaths(@"C:\a\b\c\d\notes.txt", @"C:\a\notes.txt");

        Assert.Equal(@"C:\a\notes.txt", Search(index, "notes").Results[0].FullPath);
    }

    [Fact]
    public void ExactNameBeatsLongerPrefixMatch()
    {
        var index = TestIndex.FromPaths(@"C:\x\todo-list-archive.txt", @"C:\x\y\z\todo.txt");

        Assert.Equal("todo.txt", Search(index, "todo").Results[0].Name);
    }

    [Fact]
    public void BoostedPathsRankHigher()
    {
        var index = TestIndex.FromPaths(@"C:\a\notes.txt", @"C:\a\b\c\notes.txt");
        var options = new SearchOptions
        {
            PathBoosts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase) { [@"c:\A\B\C\NOTES.TXT"] = 5_000_000 },
        };

        Assert.Equal(@"C:\a\b\c\notes.txt", Search(index, "notes", options).Results[0].FullPath);
    }

    [Fact]
    public void LimitsResultsButCountsAllMatches()
    {
        var paths = Enumerable.Range(0, 120).Select(i => $@"C:\many\file{i:000}.txt").ToArray();
        var index = TestIndex.FromPaths(paths);

        var response = Search(index, "file");

        Assert.Equal(SearchOptions.DefaultMaxResults, response.Results.Count);
        Assert.Equal(120, response.TotalMatches);
        Assert.Equal("file000.txt", response.Results[0].Name);
    }

    [Fact]
    public void SkipsFuzzyPassWhenStrongMatchesFillTheList()
    {
        var paths = Enumerable.Range(0, 60).Select(i => $@"C:\many\abc{i}.txt").Append(@"C:\many\a_b_c.txt").ToArray();
        var index = TestIndex.FromPaths(paths);

        var response = Search(index, "abc");

        Assert.DoesNotContain(response.Results, r => r.Kind == MatchKind.Fuzzy);
        Assert.Equal(60, response.TotalMatches);
    }

    [Fact]
    public void DeletedEntriesAndTheirChildrenAreNotReturned()
    {
        var index = TestIndex.FromPaths(@"C:\keep\report.txt", @"C:\gone\report-old.txt");
        index.Remove(index.FindPath(@"C:\gone"));

        var response = Search(index, "report");

        Assert.Equal(@"C:\keep\report.txt", Assert.Single(response.Results).FullPath);
    }

    [Fact]
    public void RootsAreNotReturned()
    {
        var index = TestIndex.FromPaths(@"C:\c-file.txt");

        Assert.Equal("c-file.txt", Assert.Single(Search(index, "c").Results).Name);
    }

    [Fact]
    public void EmptyQueryReturnsNothing()
    {
        var index = TestIndex.FromPaths(@"C:\a.txt");

        Assert.Empty(Search(index, "   ").Results);
    }

    [Fact]
    public void CancelledTokenThrows()
    {
        var index = TestIndex.FromPaths(@"C:\a.txt");
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() =>
            SearchEngine.Search(index, SearchQuery.Parse("a"), null, cts.Token));
    }

    [Fact]
    public void ParallelSearchMatchesSequentialSearch()
    {
        var index = new FileIndex();
        var root = index.AddRoot("C:");
        var random = new Random(42);
        string[] words = { "alpha", "beta", "gamma", "report", "invoice", "photo", "data", "Final", "draft" };
        for (var d = 0; d < 300; d++)
        {
            var dir = index.AddEntry(root, $"dir{d}", true, 0);
            index.BeginChildren(dir);
            for (var f = 0; f < 700; f++)
            {
                var name = $"{words[random.Next(words.Length)]}_{words[random.Next(words.Length)]}{f}.txt";
                index.AddEntry(dir, name, false, 0);
            }

            index.EndChildren();
        }

        foreach (var query in new[] { "report", "fin", "a", "rpt", "photo draft" })
        {
            var sequential = Search(index, query, new SearchOptions { MaxDegreeOfParallelism = 1 });
            var parallel = Search(index, query, new SearchOptions { MaxDegreeOfParallelism = 4 });
            Assert.Equal(sequential.TotalMatches, parallel.TotalMatches);
            Assert.Equal(sequential.Results.Select(r => r.FullPath), parallel.Results.Select(r => r.FullPath));
        }
    }

    [Fact]
    public void ResultsCarryMetadata()
    {
        var index = new FileIndex();
        var root = index.AddRoot("D:");
        var stamp = TimeStamp.FromDateTime(new DateTime(2025, 3, 4, 5, 6, 7, DateTimeKind.Utc));
        index.AddEntry(root, "Photos", true, stamp);

        var result = Assert.Single(Search(index, "photos").Results);

        Assert.True(result.IsDirectory);
        Assert.Equal(@"D:\Photos", result.FullPath);
        Assert.Equal(new DateTime(2025, 3, 4, 5, 6, 7, DateTimeKind.Utc), result.ModifiedUtc);
    }
}
