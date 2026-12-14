using Snapseek.Core.Indexing;

namespace Snapseek.Tests;

public class FileIndexTests
{
    [Fact]
    public void BuildsFullPathsForDriveRoots()
    {
        var index = TestIndex.FromPaths(@"C:\Users\me\file.txt");

        Assert.Equal(@"C:\", index.GetFullPath(index.FindRoot("C:")));
        Assert.Equal(@"C:\Users\me\file.txt", index.GetFullPath(index.FindPath(@"C:\Users\me\file.txt")));
    }

    [Fact]
    public void BuildsFullPathsForFolderRoots()
    {
        var index = new FileIndex();
        var root = index.AddRoot(@"D:\work\scan\");
        var child = index.AddEntry(root, "a.txt", false, 0);

        Assert.Equal(@"D:\work\scan", index.GetFullPath(root));
        Assert.Equal(@"D:\work\scan\a.txt", index.GetFullPath(child));
        Assert.Equal(child, index.FindPath(@"d:\WORK\scan\A.TXT"));
    }

    [Fact]
    public void FindPathIsCaseInsensitiveAndIgnoresTrailingSeparator()
    {
        var index = TestIndex.FromPaths(@"C:\Users\Me\Documents\");

        var expected = index.FindPath(@"C:\Users\Me\Documents");
        Assert.True(expected >= 0);
        Assert.Equal(expected, index.FindPath(@"c:\users\me\documents\"));
        Assert.Equal(-1, index.FindPath(@"C:\Users\Someone"));
        Assert.Equal(-1, index.FindPath(@"E:\Users"));
    }

    [Fact]
    public void ChildrenFromBlocksAndLaterAdditionsAreEnumerated()
    {
        var index = new FileIndex();
        var root = index.AddRoot("C:");
        index.BeginChildren(root);
        var a = index.AddEntry(root, "a", false, 0);
        var b = index.AddEntry(root, "b", true, 0);
        index.EndChildren();
        var later = index.AddEntry(root, "c", false, 0);

        Assert.Equal(new[] { a, b, later }, index.EnumerateChildren(root));
        Assert.Equal(1, index.ScatteredCount);
    }

    [Fact]
    public void RemoveTombstonesWholeSubtree()
    {
        var index = TestIndex.FromPaths(@"C:\a\b\c.txt", @"C:\a\d.txt", @"C:\e.txt");
        var a = index.FindPath(@"C:\a");

        index.Remove(a);

        Assert.Equal(4, index.DeletedCount);
        Assert.Equal(-1, index.FindPath(@"C:\a\b\c.txt"));
        Assert.True(index.FindPath(@"C:\e.txt") >= 0);
        Assert.Equal(2, index.LiveCount);
    }

    [Fact]
    public void CompactDropsTombstonesAndKeepsTree()
    {
        var index = TestIndex.FromPaths(@"C:\a\b\c.txt", @"C:\a\d.txt", @"C:\e.txt", @"D:\x\y.txt");
        index.Remove(index.FindPath(@"C:\a\b"));

        var compacted = index.Compact();

        Assert.Equal(0, compacted.DeletedCount);
        Assert.Equal(0, compacted.ScatteredCount);
        Assert.Equal(index.LiveCount, compacted.TotalCount);
        foreach (var path in new[] { @"C:\a\d.txt", @"C:\e.txt", @"D:\x\y.txt" })
        {
            Assert.Equal(path, compacted.GetFullPath(compacted.FindPath(path)));
        }

        Assert.Equal(-1, compacted.FindPath(@"C:\a\b"));
    }

    [Fact]
    public void RejectsInvalidNames()
    {
        var index = new FileIndex();
        var root = index.AddRoot("C:");

        Assert.Throws<ArgumentException>(() => index.AddEntry(root, "", false, 0));
        Assert.Throws<ArgumentException>(() => index.AddEntry(root, "a\0b", false, 0));
        var file = index.AddEntry(root, "f", false, 0);
        Assert.Throws<ArgumentException>(() => index.AddEntry(file, "x", false, 0));
    }

    [Fact]
    public void TimeStampRoundTripsToTheSecond()
    {
        var value = new DateTime(2031, 12, 31, 23, 59, 58, DateTimeKind.Utc);

        Assert.Equal(value, TimeStamp.ToDateTime(TimeStamp.FromDateTime(value)));
        Assert.Equal(0u, TimeStamp.FromDateTime(new DateTime(1960, 1, 1, 0, 0, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void TrimKeepsDataAndSmallHeadroom()
    {
        var index = new FileIndex();
        var root = index.AddRoot("C:");
        index.BeginChildren(root);
        for (var i = 0; i < 5000; i++)
        {
            index.AddEntry(root, $"file{i}.txt", false, 0);
        }

        index.EndChildren();
        index.TrimExcess();

        Assert.InRange(index.NameOffsets.Length, index.TotalCount, index.TotalCount + (index.TotalCount / 64) + 64);
        Assert.InRange(index.Names.Length, index.CharCount, index.CharCount + (index.CharCount / 64) + 1024);
        Assert.Equal(@"C:\file4999.txt", index.GetFullPath(index.FindPath(@"C:\file4999.txt")));

        // A live addition after trimming still works.
        var added = index.AddEntry(root, "late.txt", false, 0);
        Assert.Equal(@"C:\late.txt", index.GetFullPath(added));
    }

    [Fact]
    public void PresizedIndexDoesNotRegrow()
    {
        var index = new FileIndex(3000, 45_000); // 2500 names x 16 chars + root
        var entries = index.NameOffsets;
        var chars = index.Names;
        var root = index.AddRoot("D:");
        index.BeginChildren(root);
        for (var i = 0; i < 2500; i++)
        {
            index.AddEntry(root, $"photo_{i:D5}.jpg", false, 0);
        }

        index.EndChildren();

        Assert.Same(entries, index.NameOffsets);
        Assert.Same(chars, index.Names);
        Assert.Equal(2501, index.LiveCount);
    }

    [Fact]
    public void LargeArraysGrowByAQuarter()
    {
        var index = new FileIndex(1 << 21, 1024);
        var root = index.AddRoot("E:");
        index.BeginChildren(root);
        for (var i = 1; i < 1 << 21; i++)
        {
            index.AddEntry(root, "a", false, 0);
        }

        index.EndChildren();
        Assert.Equal(1 << 21, index.NameOffsets.Length);

        index.AddEntry(root, "b", false, 0);
        Assert.Equal((1 << 21) + (1 << 19), index.NameOffsets.Length);
    }
}
