using Snapseek.App.Resources;
using Snapseek.App.Services;
using Snapseek.App.ViewModels;
using Snapseek.Core.Logging;
using Snapseek.Core.Services;

namespace Snapseek.Tests;

/// <summary>Phase 8 extras: recent items on top, reveal in folder, copy-path confirmation.</summary>
public class ExtrasTests
{
    [Fact]
    public async Task RecentlyOpenedItemRanksAboveAnEquallyGoodMatch()
    {
        using var tree = new TempTree().Create(@"report-a.txt", @"deep\deeper\report-b.txt");
        var recents = new RecentStore(null);
        using var service = new IndexService(
            new IndexServiceOptions { IndexFile = tree.Path(@"state\index.bin"), RootsProvider = () => new[] { tree.Root }, LowPriority = false },
            recents);
        await service.StartAsync();

        // Without history the shorter path wins.
        Assert.Equal("report-a.txt", service.Search("report", CancellationToken.None).Results[0].Name);

        recents.Record(tree.Path(@"deep\deeper\report-b.txt"));

        Assert.Equal("report-b.txt", service.Search("report", CancellationToken.None).Results[0].Name);
    }

    [Fact]
    public async Task FrequentItemCanOutrankAStrongerMatchTier()
    {
        using var tree = new TempTree().Create(@"budget.xlsx", @"old\q3 budget.xlsx");
        var recents = new RecentStore(null);
        using var service = new IndexService(
            new IndexServiceOptions { IndexFile = tree.Path(@"state\index.bin"), RootsProvider = () => new[] { tree.Root }, LowPriority = false },
            recents);
        await service.StartAsync();

        Assert.Equal("budget.xlsx", service.Search("budget", CancellationToken.None).Results[0].Name);

        // Opened once: a modest boost, not enough to beat a better match tier.
        recents.Record(tree.Path(@"old\q3 budget.xlsx"));
        Assert.Equal("budget.xlsx", service.Search("budget", CancellationToken.None).Results[0].Name);

        // Used often today (full frecency): the word-start match moves above the prefix match.
        for (var i = 0; i < 15; i++)
        {
            recents.Record(tree.Path(@"old\q3 budget.xlsx"));
        }

        Assert.Equal("q3 budget.xlsx", service.Search("budget", CancellationToken.None).Results[0].Name);
    }

    [Theory]
    [InlineData(@"C:\Users\me\file.txt", @"/select,""C:\Users\me\file.txt""")]
    [InlineData(@"C:\Users\me\folder\", @"/select,""C:\Users\me\folder""")]
    [InlineData(@"D:\name with spaces.docx", @"/select,""D:\name with spaces.docx""")]
    [InlineData(@"C:\", @"/select,""C:\""")]
    public void RevealSelectsTheItemInExplorer(string path, string expected)
    {
        Assert.Equal(expected, FileLauncher.RevealArguments(path));
    }

    [Fact]
    public void CopyNoticeShowsInFooterAndClearsWhenTyping()
    {
        using var tree = new TempTree();
        using var service = new IndexService(
            new IndexServiceOptions { IndexFile = tree.Path("index.bin"), RootsProvider = Array.Empty<string>, LowPriority = false },
            new RecentStore(null));
        using var icons = new IconCache(NullLog.Instance);
        var viewModel = new LauncherViewModel(service, icons, new FileLauncher(NullLog.Instance), NullLog.Instance);

        viewModel.ShowNotice(Strings.CopiedPath);
        Assert.True(viewModel.IsShowingNotice);
        Assert.Equal(Strings.CopiedPath, viewModel.StatusText);

        viewModel.Query = "x";
        Assert.False(viewModel.IsShowingNotice);
        Assert.NotEqual(Strings.CopiedPath, viewModel.StatusText);
    }
}
