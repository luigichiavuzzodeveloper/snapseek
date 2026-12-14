using System.Globalization;
using System.Resources;

namespace Snapseek.App.Resources;

/// <summary>
/// Typed access to Strings.resx (all user-visible text, ready for translation).
/// Hand-written because the resx code generator only runs inside Visual Studio;
/// StringsTests checks that every resource key has a property and vice versa.
/// </summary>
public static class Strings
{
    private static readonly ResourceManager Manager = new("Snapseek.App.Resources.Strings", typeof(Strings).Assembly);

    public static CultureInfo? Culture { get; set; }

    public static string Get(string key) => Manager.GetString(key, Culture) ?? key;

    public static string Format(string key, params object[] args) =>
        string.Format(Culture ?? CultureInfo.CurrentCulture, Get(key), args);

    public static string SearchPlaceholder => Get(nameof(SearchPlaceholder));

    public static string SearchBoxName => Get(nameof(SearchBoxName));

    public static string ResultsListName => Get(nameof(ResultsListName));

    public static string ResultCountOne => Get(nameof(ResultCountOne));

    public static string ResultCountMany => Get(nameof(ResultCountMany));

    public static string ResultCountMore => Get(nameof(ResultCountMore));

    public static string NoResults => Get(nameof(NoResults));

    public static string OpenHint => Get(nameof(OpenHint));

    public static string OpenFolderHint => Get(nameof(OpenFolderHint));

    public static string CopyPathHint => Get(nameof(CopyPathHint));

    public static string IndexingStatus => Get(nameof(IndexingStatus));

    public static string LoadingStatus => Get(nameof(LoadingStatus));

    public static string IndexFailedStatus => Get(nameof(IndexFailedStatus));

    public static string RecentHeader => Get(nameof(RecentHeader));

    public static string ResultAnnouncement => Get(nameof(ResultAnnouncement));

    public static string FolderKind => Get(nameof(FolderKind));

    public static string FileKind => Get(nameof(FileKind));

    public static string TrayTooltip => Get(nameof(TrayTooltip));

    public static string TrayOpen => Get(nameof(TrayOpen));

    public static string TraySettings => Get(nameof(TraySettings));

    public static string TrayRebuild => Get(nameof(TrayRebuild));

    public static string TrayOpenLogs => Get(nameof(TrayOpenLogs));

    public static string TrayExit => Get(nameof(TrayExit));

    public static string WelcomeTitle => Get(nameof(WelcomeTitle));

    public static string WelcomeText => Get(nameof(WelcomeText));

    public static string HotkeyTakenTitle => Get(nameof(HotkeyTakenTitle));

    public static string HotkeyTakenText => Get(nameof(HotkeyTakenText));

    public static string OpenFailedTitle => Get(nameof(OpenFailedTitle));

    public static string CopiedPath => Get(nameof(CopiedPath));

    public static string SettingsTitle => Get(nameof(SettingsTitle));

    public static string SettingsShortcut => Get(nameof(SettingsShortcut));

    public static string SettingsShortcutHelp => Get(nameof(SettingsShortcutHelp));

    public static string SettingsShortcutPress => Get(nameof(SettingsShortcutPress));

    public static string SettingsShortcutInvalid => Get(nameof(SettingsShortcutInvalid));

    public static string SettingsShortcutTaken => Get(nameof(SettingsShortcutTaken));

    public static string SettingsShortcutSuggest => Get(nameof(SettingsShortcutSuggest));

    public static string SettingsStartup => Get(nameof(SettingsStartup));

    public static string SettingsTheme => Get(nameof(SettingsTheme));

    public static string ThemeDark => Get(nameof(ThemeDark));

    public static string ThemeLight => Get(nameof(ThemeLight));

    public static string ThemeSystem => Get(nameof(ThemeSystem));

    public static string SettingsIndex => Get(nameof(SettingsIndex));

    public static string SettingsExcludedFolders => Get(nameof(SettingsExcludedFolders));

    public static string SettingsExcludedNames => Get(nameof(SettingsExcludedNames));

    public static string SettingsIncludeHidden => Get(nameof(SettingsIncludeHidden));

    public static string SettingsIncludeSystem => Get(nameof(SettingsIncludeSystem));

    public static string SettingsHideAppFolders => Get(nameof(SettingsHideAppFolders));

    public static string SettingsHideAppFoldersHint => Get(nameof(SettingsHideAppFoldersHint));

    public static string LauncherByline => Get(nameof(LauncherByline));

    public static string CloseLauncher => Get(nameof(CloseLauncher));

    public static string DragHint => Get(nameof(DragHint));

    public static string SettingsAdd => Get(nameof(SettingsAdd));

    public static string SettingsAddName => Get(nameof(SettingsAddName));

    public static string SettingsRemove => Get(nameof(SettingsRemove));

    public static string SettingsReset => Get(nameof(SettingsReset));

    public static string SettingsIndexStats => Get(nameof(SettingsIndexStats));

    public static string SettingsRebuild => Get(nameof(SettingsRebuild));

    public static string SettingsSave => Get(nameof(SettingsSave));

    public static string SettingsCancel => Get(nameof(SettingsCancel));

    public static string SettingsAbout => Get(nameof(SettingsAbout));

    public static string SettingsPickFolder => Get(nameof(SettingsPickFolder));

    public static string SettingsNamePlaceholder => Get(nameof(SettingsNamePlaceholder));

    public static string SettingsClearRecent => Get(nameof(SettingsClearRecent));
}
