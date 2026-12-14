using Snapseek.Core.Indexing;
using Snapseek.Core.Settings;

namespace Snapseek.Tests;

/// <summary>"Hide program and app data folders": installed programs, app data and tool folders stay out of the index.</summary>
public class AppFolderTests
{
    private static readonly ExclusionRules Hiding = new(hideAppFolders: true);

    [Fact]
    public void IsOnByDefaultInSettingsAndForOlderSettingsFiles()
    {
        Assert.True(new AppSettings().HideAppFolders);
        Assert.True(new AppSettings().ToExclusionRules().HideAppFolders);

        // A settings.json written before this option existed gets the default.
        var old = SettingsStore.Deserialize("""{ "hotkey": "Alt + Space", "excludedPaths": [], "excludedNames": [] }""")!;
        Assert.True(old.HideAppFolders);
        Assert.False(ExclusionRules.Default.HideAppFolders);
    }

    [Theory]
    [InlineData(@"%ProgramFiles%\Vendor\app.exe")]
    [InlineData(@"%ProgramData%\Microsoft\Windows\WER\ReportQueue")]
    [InlineData(@"C:\Users\me\AppData\Roaming\Code\User\settings.json")]
    [InlineData(@"C:\Users\me\AppData\Local\Packages\x.dat")]
    [InlineData(@"C:\Users\me\.vscode\extensions\ms-python\stubs\reportlab")]
    [InlineData(@"C:\code\app\.nuget\packages\x.nupkg")]
    [InlineData(@"C:\Python315\Lib\site-packages\pip\resolver.py")]
    [InlineData(@"C:\code\tool\__pycache__\main.cpython-315.pyc")]
    public void HidesProgramAndAppDataFolders(string path)
    {
        var expanded = Environment.ExpandEnvironmentVariables(path);

        Assert.True(Hiding.IsPathExcluded(expanded, @"C:\"));
        Assert.False(ExclusionRules.Default.IsPathExcluded(expanded, @"C:\"));
    }

    [Theory]
    [InlineData(@"C:\Users\me\Documents\Quarterly report.pdf")]
    [InlineData(@"C:\Users\me\Desktop\photo.jpg")]
    [InlineData(@"C:\code\app\.env")]
    [InlineData(@"C:\code\app\.gitignore")]
    [InlineData(@"D:\Archive\Programs\notes.txt")]
    public void KeepsUserFiles(string path)
    {
        Assert.False(Hiding.IsPathExcluded(path, @"C:\"));
    }

    [Fact]
    public void BuiltInFoldersAreNotShownAsUserRulesButChangeTheFingerprint()
    {
        Assert.Equal(ExclusionRules.Default.ExcludedPaths, Hiding.ExcludedPaths);
        Assert.Equal(ExclusionRules.Default.ExcludedNames, Hiding.ExcludedNames);
        Assert.NotEqual(ExclusionRules.Default.Fingerprint, Hiding.Fingerprint);
    }

    [Fact]
    public void ScanSkipsToolFoldersButKeepsDotFiles()
    {
        using var tree = new TempTree().Create(
            @"project\main.py",
            @"project\.env",
            @"project\.vscode\settings.json",
            @"project\__pycache__\main.pyc",
            @".cache\blob.bin",
            @"docs\report.docx");

        var index = new FileScanner(Hiding).ScanRoot(tree.Root);
        var names = Enumerable.Range(0, index.TotalCount).Where(i => !index.IsRoot(i)).Select(i => index.GetName(i).ToString()).ToHashSet();

        Assert.Contains("main.py", names);
        Assert.Contains(".env", names);
        Assert.Contains("report.docx", names);
        Assert.DoesNotContain(".vscode", names);
        Assert.DoesNotContain("settings.json", names);
        Assert.DoesNotContain("__pycache__", names);
        Assert.DoesNotContain(".cache", names);
        Assert.DoesNotContain("blob.bin", names);
    }

    [Fact]
    public void SettingsWindowEditsAndResetsTheOption()
    {
        var vm = new Snapseek.App.ViewModels.SettingsViewModel(new AppSettings { HideAppFolders = false }, false, _ => true, () => null);
        Assert.False(vm.HideAppFolders);
        Assert.False(vm.BuildSettings().HideAppFolders);

        vm.ResetIndexDefaults();
        Assert.True(vm.HideAppFolders);
        Assert.True(vm.BuildSettings().HideAppFolders);
    }
}
