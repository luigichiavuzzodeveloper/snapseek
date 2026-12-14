using System.Security.AccessControl;
using System.Security.Principal;
using Snapseek.Core.Indexing;
using Snapseek.Core.Search;

namespace Snapseek.Tests;

public class IndexingTests
{
    private static HashSet<string> AllPaths(FileIndex index)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < index.TotalCount; i++)
        {
            if (!index.IsDeleted(i) && !index.IsRoot(i))
            {
                paths.Add(index.GetFullPath(i));
            }
        }

        return paths;
    }

    private static FileIndex Scan(TempTree tree, ExclusionRules? rules = null) =>
        new FileScanner(rules ?? ExclusionRules.Default).ScanRoot(tree.Root);

    [Fact]
    public void ScansFilesAndFoldersRecursively()
    {
        using var tree = new TempTree().Create(@"a.txt", @"docs\report.docx", @"docs\2024\q1.xlsx", @"empty\");

        var index = Scan(tree);

        Assert.Equal(
            new[] { "a.txt", "docs", @"docs\2024", @"docs\2024\q1.xlsx", @"docs\report.docx", "empty" }
                .Select(tree.Path).Order(StringComparer.OrdinalIgnoreCase),
            AllPaths(index).Order(StringComparer.OrdinalIgnoreCase));
        Assert.True(index.IsDirectory(index.FindPath(tree.Path("empty"))));
        Assert.False(index.IsDirectory(index.FindPath(tree.Path("a.txt"))));
    }

    [Fact]
    public void StoresModificationTime()
    {
        using var tree = new TempTree().Create("old.txt");
        var stamp = new DateTime(2020, 5, 6, 7, 8, 9, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(tree.Path("old.txt"), stamp);

        var index = Scan(tree);

        Assert.Equal(stamp, index.GetModifiedUtc(index.FindPath(tree.Path("old.txt"))));
    }

    [Fact]
    public void ChildrenOfEachFolderAreContiguous()
    {
        using var tree = new TempTree().Create(@"a\1.txt", @"a\2.txt", @"b\3.txt", @"a\c\4.txt");

        var index = Scan(tree);

        Assert.Equal(0, index.ScatteredCount);
        var a = index.FindPath(tree.Path("a"));
        var children = index.EnumerateChildren(a).ToArray();
        Assert.Equal(3, children.Length);
        Assert.Equal(children.Length - 1, children[^1] - children[0]);
    }

    [Fact]
    public void SkipsDefaultExcludedFolderNames()
    {
        using var tree = new TempTree().Create(
            @"app\node_modules\lib\index.js",
            @"app\.git\HEAD",
            @"app\obj\Debug\x.dll",
            @"app\bin\Release\y.dll",
            @"app\src\main.cs");

        var paths = AllPaths(Scan(tree));

        Assert.Contains(tree.Path(@"app\src\main.cs"), paths);
        Assert.DoesNotContain(paths, p => p.Contains("node_modules") || p.Contains(".git") || p.Contains(@"\obj") || p.Contains(@"\bin"));
    }

    [Fact]
    public void SkipsAbsoluteAndRelativeExcludedPaths()
    {
        using var tree = new TempTree().Create(
            @"private\secret.txt",
            @"Users\me\AppData\Local\Temp\junk.tmp",
            @"Users\me\AppData\Local\Keep\keep.txt",
            @"public\ok.txt");
        var rules = new ExclusionRules(new[] { tree.Path("private"), @"AppData\Local\Temp" }, Array.Empty<string>());

        var paths = AllPaths(Scan(tree, rules));

        Assert.Contains(tree.Path(@"public\ok.txt"), paths);
        Assert.Contains(tree.Path(@"Users\me\AppData\Local\Keep\keep.txt"), paths);
        Assert.DoesNotContain(tree.Path("private"), paths);
        Assert.DoesNotContain(paths, p => p.Contains("junk"));
        Assert.DoesNotContain(tree.Path(@"Users\me\AppData\Local\Temp"), paths);
    }

    [Fact]
    public void HiddenFilesAreExcludedUnlessRequested()
    {
        using var tree = new TempTree().Create("visible.txt", "hidden.txt", @"hiddenDir\inner.txt");
        File.SetAttributes(tree.Path("hidden.txt"), FileAttributes.Hidden);
        File.SetAttributes(tree.Path("hiddenDir"), FileAttributes.Directory | FileAttributes.Hidden);

        var byDefault = AllPaths(Scan(tree));
        var withHidden = AllPaths(Scan(tree, new ExclusionRules(includeHidden: true)));

        Assert.Equal(new[] { tree.Path("visible.txt") }, byDefault);
        Assert.Contains(tree.Path(@"hiddenDir\inner.txt"), withHidden);
        Assert.Contains(tree.Path("hidden.txt"), withHidden);
    }

    [Fact]
    public void JunctionsAreListedButNotFollowed()
    {
        using var tree = new TempTree().Create(@"real\deep\file.txt");
        tree.CreateJunction("loop", "");
        tree.CreateJunction("alias", "real");

        var paths = AllPaths(Scan(tree));

        Assert.Contains(tree.Path("loop"), paths);
        Assert.Contains(tree.Path("alias"), paths);
        Assert.DoesNotContain(tree.Path(@"alias\deep"), paths);
        Assert.Single(paths, p => p.EndsWith("file.txt", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void InaccessibleFoldersAreSkippedWithoutFailing()
    {
        using var tree = new TempTree().Create(@"locked\inside.txt", "open.txt");
        var locked = new DirectoryInfo(tree.Path("locked"));
        var user = WindowsIdentity.GetCurrent().User!;
        var deny = new FileSystemAccessRule(user, FileSystemRights.ListDirectory, AccessControlType.Deny);
        var security = locked.GetAccessControl();
        security.AddAccessRule(deny);
        locked.SetAccessControl(security);
        try
        {
            var paths = AllPaths(Scan(tree));

            Assert.Contains(tree.Path("open.txt"), paths);
            Assert.Contains(tree.Path("locked"), paths);
            Assert.DoesNotContain(tree.Path(@"locked\inside.txt"), paths);
        }
        finally
        {
            security.RemoveAccessRule(deny);
            locked.SetAccessControl(security);
        }
    }

    [Fact]
    public void ScanCanBeCancelled()
    {
        using var tree = new TempTree().Create(Enumerable.Range(0, 3000).Select(i => $@"d{i % 10}\f{i}.txt").ToArray());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => new FileScanner(ExclusionRules.Default).ScanRoot(tree.Root, null, cts.Token));
    }

    [Fact]
    public void ScanRootsMergesSeveralRoots()
    {
        using var first = new TempTree().Create(@"one\a.txt");
        using var second = new TempTree().Create(@"two\b.txt");

        var index = new FileScanner(ExclusionRules.Default).ScanRoots(new[] { first.Root, second.Root }, lowPriority: false);

        Assert.Equal(2, index.Roots.Count);
        Assert.Equal(first.Path(@"one\a.txt"), index.GetFullPath(index.FindPath(first.Path(@"one\a.txt"))));
        Assert.Equal(second.Path(@"two\b.txt"), index.GetFullPath(index.FindPath(second.Path(@"two\b.txt"))));
    }

    [Fact]
    public void ReportsProgress()
    {
        using var tree = new TempTree().Create(Enumerable.Range(0, 2100).Select(i => $@"d{i % 3}\f{i}.txt").ToArray());
        var reports = new List<ScanProgress>();

        new FileScanner(ExclusionRules.Default).ScanRoot(tree.Root, new SyncProgress(reports.Add));

        Assert.NotEmpty(reports);
        Assert.True(reports[0].Entries >= 1024);
    }

    [Fact]
    public void ScannedIndexIsSearchable()
    {
        using var tree = new TempTree().Create(@"Projects\Snapseek\README.md", @"Projects\Other\readme-old.txt");

        var response = SearchEngine.Search(Scan(tree), SearchQuery.Parse("readme"));

        Assert.Equal(tree.Path(@"Projects\Snapseek\README.md"), response.Results[0].FullPath);
        Assert.Equal(2, response.TotalMatches);
    }

    [Fact]
    public void PathExclusionChecksOnlyBelowTheRoot()
    {
        var rules = ExclusionRules.Default;

        Assert.True(rules.IsPathExcluded(@"C:\code\app\bin\x.dll", @"C:\"));
        Assert.False(rules.IsPathExcluded(@"C:\tests\bin\Debug\scratch\x.txt", @"C:\tests\bin\Debug\scratch"));
        Assert.True(rules.IsPathExcluded(Environment.ExpandEnvironmentVariables(@"%SystemRoot%\System32\x.dll"), @"C:\"));
        Assert.True(rules.IsPathExcluded(@"C:\Users\me\AppData\Local\Temp\a.tmp", @"C:\"));
        Assert.False(rules.IsPathExcluded(@"C:\Users\me\AppData\Local\Temporary\a.tmp", @"C:\"));
    }

    [Fact]
    public void FingerprintChangesWithRules()
    {
        Assert.Equal(new ExclusionRules().Fingerprint, ExclusionRules.Default.Fingerprint);
        Assert.NotEqual(ExclusionRules.Default.Fingerprint, new ExclusionRules(includeHidden: true).Fingerprint);
        Assert.NotEqual(ExclusionRules.Default.Fingerprint, new ExclusionRules(names: new[] { "x" }).Fingerprint);
    }

    private sealed class SyncProgress(Action<ScanProgress> report) : IProgress<ScanProgress>
    {
        public void Report(ScanProgress value) => report(value);
    }
}
