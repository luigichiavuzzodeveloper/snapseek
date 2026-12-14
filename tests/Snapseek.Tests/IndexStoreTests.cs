using Snapseek.Core.Indexing;
using Snapseek.Core.Logging;
using Snapseek.Core.Search;

namespace Snapseek.Tests;

public class IndexStoreTests
{
    private static string[] AllPaths(FileIndex index) =>
        Enumerable.Range(0, index.TotalCount)
            .Where(i => !index.IsDeleted(i))
            .Select(index.GetFullPath)
            .Order(StringComparer.Ordinal)
            .ToArray();

    [Fact]
    public void RoundTripsEntriesMetadataAndFingerprint()
    {
        using var tree = new TempTree();
        var index = TestIndex.FromPaths(@"C:\Users\me\Café.txt", @"C:\Users\me\docs\", @"D:\🎉\報告.pdf");
        index.SetModified(index.FindPath(@"C:\Users\me\Café.txt"), 1_700_000_000);
        var file = tree.Path("index.bin");

        IndexStore.Save(index, file, "rules-1");
        var loaded = IndexStore.Load(file);

        Assert.Equal("rules-1", loaded.Fingerprint);
        Assert.Equal(AllPaths(index), AllPaths(loaded.Index));
        var cafe = loaded.Index.FindPath(@"c:\users\ME\café.txt");
        Assert.Equal(1_700_000_000u, loaded.Index.Modified[cafe]);
        Assert.True(loaded.Index.IsDirectory(loaded.Index.FindPath(@"C:\Users\me\docs")));
        Assert.Equal(2, loaded.Index.Roots.Count);
        Assert.Equal("Café.txt", Assert.Single(SearchEngine.Search(loaded.Index, SearchQuery.Parse("cafe")).Results).Name);
    }

    [Fact]
    public void SavingCompactsTombstonesAndScatteredChildren()
    {
        using var tree = new TempTree();
        var index = TestIndex.FromPaths(@"C:\a\x.txt", @"C:\b\y.txt");
        index.Remove(index.FindPath(@"C:\a"));
        var file = tree.Path("index.bin");

        IndexStore.Save(index, file, "");
        var loaded = IndexStore.Load(file).Index;

        Assert.Equal(0, loaded.DeletedCount);
        Assert.Equal(new[] { @"C:\", @"C:\b", @"C:\b\y.txt" }, AllPaths(loaded));
        Assert.Equal(new[] { loaded.FindPath(@"C:\b\y.txt") }, loaded.EnumerateChildren(loaded.FindPath(@"C:\b")));
    }

    [Fact]
    public void LoadedIndexAcceptsLiveUpdates()
    {
        using var tree = new TempTree();
        var file = tree.Path("index.bin");
        IndexStore.Save(TestIndex.FromPaths(@"C:\a\x.txt"), file, "");
        var loaded = IndexStore.Load(file).Index;

        loaded.AddEntry(loaded.FindPath(@"C:\a"), "new.txt", false, 0);

        Assert.Equal(@"C:\a\new.txt", loaded.GetFullPath(loaded.FindPath(@"C:\a\new.txt")));
    }

    [Fact]
    public void RejectsOtherFormatVersions()
    {
        using var tree = new TempTree();
        var file = tree.Path("index.bin");
        IndexStore.Save(TestIndex.FromPaths(@"C:\a.txt"), file, "");
        var bytes = File.ReadAllBytes(file);
        BitConverter.GetBytes(IndexStore.FormatVersion + 1).CopyTo(bytes, 8);
        File.WriteAllBytes(file, bytes);

        var error = Assert.Throws<InvalidDataException>(() => IndexStore.Load(file));
        Assert.Contains("format", error.Message);
    }

    [Fact]
    public void RejectsTruncatedFiles()
    {
        using var tree = new TempTree();
        var file = tree.Path("index.bin");
        IndexStore.Save(TestIndex.FromPaths(@"C:\a\b\c.txt"), file, "");
        var bytes = File.ReadAllBytes(file);

        foreach (var length in new[] { 4, 30, bytes.Length / 2, bytes.Length - 2 })
        {
            File.WriteAllBytes(file, bytes[..length]);
            Assert.Throws<InvalidDataException>(() => IndexStore.Load(file));
        }
    }

    [Fact]
    public void RejectsCorruptParentLinks()
    {
        using var tree = new TempTree();
        var file = tree.Path("index.bin");
        var index = TestIndex.FromPaths(@"C:\a\b.txt");
        IndexStore.Save(index, file, "");
        var bytes = File.ReadAllBytes(file);
        // Header: magic(8) format(4) count(4) chars(4) ranges(4) ticks(8) fingerprint(1 byte length + 0)
        var parentsOffset = 8 + 4 + 4 + 4 + 4 + 8 + 1 + (index.TotalCount * 4) + (index.TotalCount * 2);
        BitConverter.GetBytes(2).CopyTo(bytes, parentsOffset + 4); // entry 1 points at a later entry: a cycle risk
        File.WriteAllBytes(file, bytes);

        Assert.Throws<InvalidDataException>(() => IndexStore.Load(file));
    }

    [Fact]
    public void RejectsForeignFiles()
    {
        using var tree = new TempTree();
        var file = tree.Path("index.bin");
        File.WriteAllText(file, "hello world, definitely not an index");

        Assert.Throws<InvalidDataException>(() => IndexStore.Load(file));
    }

    [Fact]
    public void FileLogRotates()
    {
        using var tree = new TempTree();
        using (var log = new FileLog(tree.Root, LogLevel.Debug, maxFileBytes: 2_000, maxArchives: 2))
        {
            for (var i = 0; i < 200; i++)
            {
                log.Info($"line {i} " + new string('x', 50));
            }

            log.Flush(TimeSpan.FromSeconds(5));
        }

        var files = Directory.GetFiles(tree.Root, "*.log").Select(Path.GetFileName).Order().ToArray();
        Assert.Equal(new[] { "snapseek.1.log", "snapseek.2.log", "snapseek.log" }, files);
        Assert.Contains("line 199", File.ReadAllText(tree.Path("snapseek.log")));
    }
}
