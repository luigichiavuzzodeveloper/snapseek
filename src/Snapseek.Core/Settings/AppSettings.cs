using System.Text.Json;
using System.Text.Json.Serialization;
using Snapseek.Core.Indexing;
using Snapseek.Core.Logging;

namespace Snapseek.Core.Settings;

public enum ThemeMode
{
    Dark,
    Light,
    System,
}

/// <summary>User settings, stored as JSON in %APPDATA%\Snapseek\settings.json.</summary>
public sealed class AppSettings
{
    public string Hotkey { get; set; } = HotkeyGesture.Default.ToString();

    public bool StartWithWindows { get; set; }

    public ThemeMode Theme { get; set; } = ThemeMode.Dark;

    public List<string> ExcludedPaths { get; set; } = ExclusionRules.DefaultPaths.ToList();

    public List<string> ExcludedNames { get; set; } = ExclusionRules.DefaultNames.ToList();

    public bool IncludeHidden { get; set; }

    public bool IncludeSystem { get; set; }

    /// <summary>Skip installed programs, app data and tool folders (on by default; see ExclusionRules.HideAppFolders).</summary>
    public bool HideAppFolders { get; set; } = true;

    /// <summary>Full low-priority re-scan interval; 0 disables it.</summary>
    public int RescanIntervalMinutes { get; set; } = 120;

    [JsonIgnore]
    public HotkeyGesture HotkeyGesture =>
        Settings.HotkeyGesture.TryParse(Hotkey, out var gesture) ? gesture : Settings.HotkeyGesture.Default;

    public ExclusionRules ToExclusionRules() => new(ExcludedPaths, ExcludedNames, IncludeHidden, IncludeSystem, HideAppFolders);

    public AppSettings Clone() => SettingsStore.Deserialize(SettingsStore.Serialize(this)) ?? new AppSettings();
}

public static class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Serialize(AppSettings settings) => JsonSerializer.Serialize(settings, Options);

    public static AppSettings? Deserialize(string json) => JsonSerializer.Deserialize<AppSettings>(json, Options);

    /// <summary>Loads settings; a missing file gives defaults, a corrupt one is kept aside as settings.corrupt.json.</summary>
    public static AppSettings Load(string path, ILog? log = null)
    {
        log ??= NullLog.Instance;
        if (!File.Exists(path))
        {
            return new AppSettings();
        }

        try
        {
            var settings = Deserialize(File.ReadAllText(path)) ?? new AppSettings();
            settings.ExcludedPaths ??= new List<string>();
            settings.ExcludedNames ??= new List<string>();
            settings.RescanIntervalMinutes = Math.Max(0, settings.RescanIntervalMinutes);
            return settings;
        }
        catch (JsonException ex)
        {
            log.Warn($"Settings file is corrupt; using defaults ({path})", ex);
            TryBackupCorrupt(path, log);
            return new AppSettings();
        }
        catch (IOException ex)
        {
            log.Warn($"Cannot read settings; using defaults ({path})", ex);
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, Serialize(settings));
        File.Move(temp, path, overwrite: true);
    }

    private static void TryBackupCorrupt(string path, ILog log)
    {
        try
        {
            File.Copy(path, Path.Combine(Path.GetDirectoryName(path)!, "settings.corrupt.json"), overwrite: true);
        }
        catch (IOException ex)
        {
            log.Warn("Could not back up the corrupt settings file", ex);
        }
    }
}
