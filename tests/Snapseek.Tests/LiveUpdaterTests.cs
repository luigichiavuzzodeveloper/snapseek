using System.Diagnostics;
using Snapseek.Core.Indexing;
using Snapseek.Core.Logging;
using Snapseek.Core.Services;

namespace Snapseek.Tests;

public sealed class LiveUpdaterTests : IDisposable
{
    private readonly TempTree _tree = new();
    private readonly string _outside;
    private readonly IndexService _service;
    private readonly LiveUpdater _updater;

    public LiveUpdaterTests()
    {
        _tree.Create(@"watched\docs\existing.txt", @"outside\moved\inner\deep.txt", @"outside\loose.txt");
        _outside = _tree.Path("outside");
        _service = new IndexService(
            new IndexServiceOptions
            {
                IndexFile = _tree.Path("index.bin"),
                RootsProvider = () => new[] { _tree.Path("watched") },
                LowPriority = false,
            },
            new RecentStore(null));
        _updater = new LiveUpdater(_service, batchDelay: TimeSpan.FromMilliseconds(50));
        _service.StartAsync().GetAwaiter().GetResult();
        _updater.SyncWatchers();
    }

    public void Dispose()
    {
        _updater.Dispose();
        _service.Dispose();
        _tree.Dispose();
    }

    private string W(string relative) => _tree.Path(Path.Combine("watched", relative));

    private bool Indexed(string path)
    {
        var index = _service.Index;
        index.Lock.EnterReadLock();
        try
        {
            return index.FindPath(path) >= 0;
        }
        finally
        {
            index.Lock.ExitReadLock();
        }
    }

    private static void WaitFor(Func<bool> condition, string what)
    {
        var stopwatch = Stopwatch.StartNew();
        while (!condition())
        {
            if (stopwatch.Elapsed > TimeSpan.FromSeconds(10))
            {
                throw new TimeoutException("Timed out waiting for: " + what);
            }

            Thread.Sleep(25);
        }
    }

    [Fact]
    public void NewFileIsIndexed()
    {
        File.WriteAllText(W(@"docs\new-note.txt"), "x");

        WaitFor(() => Indexed(W(@"docs\new-note.txt")), "new file");
        Assert.Equal("new-note.txt", _service.Search("new-note", CancellationToken.None).Results[0].Name);
    }

    [Fact]
    public void DeletedFileIsRemoved()
    {
        File.Delete(W(@"docs\existing.txt"));

        WaitFor(() => !Indexed(W(@"docs\existing.txt")), "deleted file");
    }

    [Fact]
    public void RenamedFileMovesInIndex()
    {
        File.Move(W(@"docs\existing.txt"), W(@"docs\renamed.txt"));

        WaitFor(() => Indexed(W(@"docs\renamed.txt")) && !Indexed(W(@"docs\existing.txt")), "rename");
    }

    [Fact]
    public void FolderMovedInBringsItsWholeSubtree()
    {
        Directory.Move(Path.Combine(_outside, "moved"), W("moved"));

        WaitFor(() => Indexed(W(@"moved\inner\deep.txt")), "moved-in subtree");
    }

    [Fact]
    public void RenamedFolderUpdatesDescendants()
    {
        Directory.Move(W("docs"), W("papers"));

        WaitFor(() => Indexed(W(@"papers\existing.txt")) && !Indexed(W(@"docs\existing.txt")), "folder rename");
    }

    [Fact]
    public void FolderMovedOutIsRemovedWithChildren()
    {
        Directory.Move(W("docs"), Path.Combine(_outside, "docs"));

        WaitFor(() => !Indexed(W("docs")) && !Indexed(W(@"docs\existing.txt")), "moved-out folder");
    }

    [Fact]
    public void NestedFoldersCreatedInABurstAreIndexed()
    {
        Directory.CreateDirectory(W(@"a\b\c\d"));
        File.WriteAllText(W(@"a\b\c\d\leaf.txt"), "x");

        WaitFor(() => Indexed(W(@"a\b\c\d\leaf.txt")), "nested burst");
    }

    [Fact]
    public void ExcludedFoldersAreIgnored()
    {
        Directory.CreateDirectory(W(@"app\node_modules\pkg"));
        File.WriteAllText(W(@"app\node_modules\pkg\index.js"), "x");
        File.WriteAllText(W(@"app\visible.js"), "x");

        WaitFor(() => Indexed(W(@"app\visible.js")), "visible file");
        Assert.False(Indexed(W(@"app\node_modules")));
        Assert.False(Indexed(W(@"app\node_modules\pkg\index.js")));
    }

    [Fact]
    public void HiddenFileIsNotIndexed()
    {
        var path = W(@"docs\secret.txt");
        File.WriteAllText(path, "x");
        File.SetAttributes(path, FileAttributes.Hidden);
        File.WriteAllText(W(@"docs\marker.txt"), "x");

        WaitFor(() => Indexed(W(@"docs\marker.txt")), "marker");
        // The hidden attribute may be set after the Created event: refresh once more to settle.
        _updater.Enqueue(path);
        WaitFor(() => !Indexed(path), "hidden file removed");
    }

    [Fact]
    public void ManualRefreshOfAFolderRecoversMissedChanges()
    {
        // Simulates what overflow handling does: refresh a folder whose events were lost.
        _updater.Dispose();
        using var quiet = new LiveUpdater(_service, batchDelay: TimeSpan.FromMilliseconds(10));
        File.WriteAllText(W(@"docs\missed.txt"), "x");
        File.Delete(W(@"docs\existing.txt"));

        quiet.Enqueue(W("docs"));

        WaitFor(() => Indexed(W(@"docs\missed.txt")) && !Indexed(W(@"docs\existing.txt")), "folder refresh");
    }

    [Fact]
    public async Task ChangesDuringAFullScanSurviveTheSwap()
    {
        var rescan = _service.RescanAsync();
        File.WriteAllText(W(@"docs\during-scan.txt"), "x");
        await rescan;

        WaitFor(() => Indexed(W(@"docs\during-scan.txt")), "file created during scan");
    }

    [Fact]
    public void ManyChangesTriggerCompaction()
    {
        var index = _service.Index;
        var root = index.Roots[0];
        index.Lock.EnterWriteLock();
        try
        {
            var dir = index.AddEntry(root, "bulk", true, 0);
            for (var i = 0; i < 25_000; i++)
            {
                index.AddEntry(dir, $"f{i}.tmp", false, 0);
            }

            index.Remove(dir);
        }
        finally
        {
            index.Lock.ExitWriteLock();
        }

        File.WriteAllText(W(@"docs\trigger.txt"), "x");

        WaitFor(() => _service.Index != index && Indexed(W(@"docs\trigger.txt")), "compaction swap");
        Assert.Equal(0, _service.Index.DeletedCount);
        Assert.True(Indexed(W(@"docs\existing.txt")));
    }

    [Fact]
    public void EventsUnderHiddenFoldersNeverTriggerScans()
    {
        _updater.Dispose();
        var log = new RecordingLog();
        using var updater = new LiveUpdater(_service, log, TimeSpan.FromMilliseconds(10));
        updater.SyncWatchers();
        var hidden = W("HiddenData");
        Directory.CreateDirectory(hidden);
        File.SetAttributes(hidden, FileAttributes.Directory | FileAttributes.Hidden);
        Thread.Sleep(300);

        Directory.CreateDirectory(Path.Combine(hidden, @"Local\Cache"));
        for (var i = 0; i < 20; i++)
        {
            File.WriteAllText(Path.Combine(hidden, $@"Local\Cache\blob{i}.bin"), "x");
        }

        File.WriteAllText(W(@"docs\after-hidden.txt"), "x");
        WaitFor(() => Indexed(W(@"docs\after-hidden.txt")), "marker after hidden churn");
        Thread.Sleep(300);

        Assert.False(Indexed(Path.Combine(hidden, "Local")));
        Assert.DoesNotContain(log.Messages, m => m.Contains("Scanned") && m.Contains("HiddenData"));
    }

    private sealed class RecordingLog : ILog
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _messages = new();

        public IEnumerable<string> Messages => _messages;

        public void Write(LogLevel level, string message, Exception? exception = null) => _messages.Enqueue(message);
    }
}
