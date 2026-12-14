using Snapseek.Core.Indexing;
using Snapseek.Core.Services;

namespace Snapseek.Tests;

public class ServicesTests
{
    [Fact]
    public void RecentItemsRankByFrequencyAndRecency()
    {
        var now = new DateTime(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);
        var clock = now;
        var store = new RecentStore(null, utcNow: () => clock);

        clock = now.AddDays(-60);
        for (var i = 0; i < 10; i++)
        {
            store.Record(@"C:\old-but-frequent.txt");
        }

        clock = now;
        store.Record(@"C:\fresh.txt");
        store.Record(@"C:\fresh.txt");
        store.Record(@"C:\once.txt");

        Assert.Equal(new[] { @"C:\fresh.txt", @"C:\once.txt", @"C:\old-but-frequent.txt" }, store.GetTop(3).Select(r => r.Path));
        var boosts = store.GetBoosts();
        Assert.True(boosts[@"c:\FRESH.txt"] > boosts[@"C:\once.txt"]);
    }

    [Fact]
    public void RecentItemsPersist()
    {
        using var tree = new TempTree();
        var file = tree.Path("recent.json");
        var store = new RecentStore(file);
        store.Record(@"C:\a.txt");
        store.Record(@"C:\a.txt");
        store.Save();

        var reloaded = new RecentStore(file);
        reloaded.Load();

        var item = Assert.Single(reloaded.GetTop(10));
        Assert.Equal(2, item.Count);
    }

    [Fact]
    public void RecentItemsArePruned()
    {
        var store = new RecentStore(null);
        for (var i = 0; i < RecentStore.MaxItems + 25; i++)
        {
            store.Record($@"C:\f{i}.txt");
        }

        Assert.Equal(RecentStore.MaxItems, store.GetTop(1000).Count);
    }

    [Fact]
    public async Task IndexServiceScansSavesAndReloads()
    {
        using var tree = new TempTree().Create(@"docs\Quarterly Report.docx", @"src\main.cs");
        var indexFile = tree.Path(@"state\index.bin");
        var options = new IndexServiceOptions
        {
            IndexFile = indexFile,
            RootsProvider = () => new[] { tree.Path("docs"), tree.Path("src") },
            LowPriority = false,
        };

        using (var service = new IndexService(options, new RecentStore(null)))
        {
            await service.StartAsync();

            Assert.Equal(IndexStatus.Ready, service.Status);
            Assert.Equal("Quarterly Report.docx", service.Search("report", CancellationToken.None).Results[0].Name);
            Assert.True(File.Exists(indexFile));
        }

        // A second start loads the saved file before re-scanning.
        File.Delete(tree.Path(@"src\main.cs"));
        using (var service = new IndexService(options, new RecentStore(null)))
        {
            var loaded = new TaskCompletionSource<int>();
            service.IndexReplaced += (_, index) => loaded.TrySetResult(index.LiveCount);
            var start = service.StartAsync();

            // First replacement is the saved index: 2 roots + 2 files, main.cs still included.
            Assert.Equal(4, await loaded.Task);
            await start;
            Assert.Empty(service.Search("main", CancellationToken.None).Results);
        }
    }

    [Fact]
    public async Task IndexServiceIgnoresSavedIndexBuiltWithOtherRules()
    {
        using var tree = new TempTree().Create(@"a\x.txt");
        var indexFile = tree.Path(@"state\index.bin");
        IndexStore.Save(TestIndex.FromPaths(@"Q:\stale.txt"), indexFile, "other-rules");
        var options = new IndexServiceOptions
        {
            IndexFile = indexFile,
            RootsProvider = () => new[] { tree.Path("a") },
            LowPriority = false,
        };

        using var service = new IndexService(options, new RecentStore(null));
        var replacements = 0;
        service.IndexReplaced += (_, _) => replacements++;
        await service.StartAsync();

        Assert.Equal(1, replacements);
        Assert.Empty(service.Search("stale", CancellationToken.None).Results);
        Assert.Single(service.Search("x.txt", CancellationToken.None).Results);
    }

    [Fact]
    public async Task ChangingRulesTriggersRescan()
    {
        using var tree = new TempTree().Create(@"proj\dist\bundle.js", @"proj\src\app.js");
        var options = new IndexServiceOptions
        {
            IndexFile = tree.Path("index.bin"),
            RootsProvider = () => new[] { tree.Path("proj") },
            LowPriority = false,
        };
        using var service = new IndexService(options, new RecentStore(null));
        await service.StartAsync();
        Assert.Single(service.Search("bundle", CancellationToken.None).Results);

        await service.ApplyRulesAsync(new ExclusionRules(names: new[] { "dist" }));

        Assert.Empty(service.Search("bundle", CancellationToken.None).Results);
        Assert.Single(service.Search("app.js", CancellationToken.None).Results);
    }
}
