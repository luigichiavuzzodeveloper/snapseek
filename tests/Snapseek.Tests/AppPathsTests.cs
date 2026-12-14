using Snapseek.Core;

namespace Snapseek.Tests;

public class AppPathsTests
{
    [Fact]
    public void DataFilesLiveUnderSnapseekFolders()
    {
        Assert.EndsWith(@"Snapseek\index.bin", AppPaths.IndexFile);
        Assert.EndsWith(@"Snapseek\settings.json", AppPaths.SettingsFile);
        Assert.StartsWith(AppPaths.LocalDataDirectory, AppPaths.LogDirectory);
    }
}
