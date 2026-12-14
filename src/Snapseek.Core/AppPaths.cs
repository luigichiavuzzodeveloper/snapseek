namespace Snapseek.Core;

/// <summary>Well-known locations used by Snapseek. Nothing is written anywhere else.</summary>
public static class AppPaths
{
    /// <summary>%LOCALAPPDATA%\Snapseek: index, logs, recent items.</summary>
    public static string LocalDataDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Snapseek");

    /// <summary>%APPDATA%\Snapseek: user settings.</summary>
    public static string RoamingDataDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Snapseek");

    public static string IndexFile => Path.Combine(LocalDataDirectory, "index.bin");
    public static string RecentFile => Path.Combine(LocalDataDirectory, "recent.json");
    public static string LogDirectory => Path.Combine(LocalDataDirectory, "logs");
    public static string SettingsFile => Path.Combine(RoamingDataDirectory, "settings.json");
}
