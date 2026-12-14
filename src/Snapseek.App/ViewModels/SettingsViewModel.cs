using System.Collections.ObjectModel;
using Snapseek.App.Resources;
using Snapseek.Core.Indexing;
using Snapseek.Core.Settings;

namespace Snapseek.App.ViewModels;

/// <summary>Editable copy of the settings shown in the settings window.</summary>
public sealed class SettingsViewModel : ObservableObject
{
    private readonly Func<HotkeyGesture, bool> _isAvailable;
    private readonly Func<HotkeyGesture?> _suggest;
    private readonly AppSettings _original;
    private HotkeyGesture _hotkey;
    private bool _hotkeyValid = true;
    private string _hotkeyMessage = Strings.SettingsShortcutHelp;
    private HotkeyGesture? _suggestion;
    private bool _startWithWindows;
    private ThemeMode _theme;
    private bool _includeHidden;
    private bool _includeSystem;
    private bool _hideAppFolders;
    private string _newName = string.Empty;
    private string _indexStats = string.Empty;

    internal SettingsViewModel(AppSettings current, bool startWithWindows, Func<HotkeyGesture, bool> isAvailable, Func<HotkeyGesture?> suggest)
    {
        _original = current.Clone();
        _isAvailable = isAvailable;
        _suggest = suggest;
        _hotkey = current.HotkeyGesture;
        _startWithWindows = startWithWindows;
        _theme = current.Theme;
        _includeHidden = current.IncludeHidden;
        _includeSystem = current.IncludeSystem;
        _hideAppFolders = current.HideAppFolders;
        ExcludedPaths = new ObservableCollection<string>(current.ExcludedPaths);
        ExcludedNames = new ObservableCollection<string>(current.ExcludedNames);
        ValidateHotkey();
    }

    public string HotkeyText => _hotkey.ToString();

    public HotkeyGesture Hotkey => _hotkey;

    public bool HotkeyValid
    {
        get => _hotkeyValid;
        private set => SetProperty(ref _hotkeyValid, value);
    }

    public string HotkeyMessage
    {
        get => _hotkeyMessage;
        private set => SetProperty(ref _hotkeyMessage, value);
    }

    public string? SuggestionText => _suggestion is { } s ? Strings.Format(nameof(Strings.SettingsShortcutSuggest), s) : null;

    public bool HasSuggestion => _suggestion is not null;

    public bool StartWithWindows
    {
        get => _startWithWindows;
        set => SetProperty(ref _startWithWindows, value);
    }

    public bool IsDark
    {
        get => _theme == ThemeMode.Dark;
        set => SetTheme(value, ThemeMode.Dark);
    }

    public bool IsLight
    {
        get => _theme == ThemeMode.Light;
        set => SetTheme(value, ThemeMode.Light);
    }

    public bool IsSystemTheme
    {
        get => _theme == ThemeMode.System;
        set => SetTheme(value, ThemeMode.System);
    }

    public ThemeMode Theme => _theme;

    public ObservableCollection<string> ExcludedPaths { get; }

    public ObservableCollection<string> ExcludedNames { get; }

    public bool IncludeHidden
    {
        get => _includeHidden;
        set => SetProperty(ref _includeHidden, value);
    }

    public bool IncludeSystem
    {
        get => _includeSystem;
        set => SetProperty(ref _includeSystem, value);
    }

    public bool HideAppFolders
    {
        get => _hideAppFolders;
        set => SetProperty(ref _hideAppFolders, value);
    }

    public string NewName
    {
        get => _newName;
        set => SetProperty(ref _newName, value ?? string.Empty);
    }

    public string IndexStats
    {
        get => _indexStats;
        set => SetProperty(ref _indexStats, value);
    }

    public string AboutText => Strings.Format(nameof(Strings.SettingsAbout), App.Version);

    public void SetHotkey(HotkeyGesture gesture)
    {
        _hotkey = gesture;
        OnPropertyChanged(nameof(HotkeyText));
        OnPropertyChanged(nameof(Hotkey));
        ValidateHotkey();
    }

    public void UseSuggestion()
    {
        if (_suggestion is { } suggestion)
        {
            SetHotkey(suggestion);
        }
    }

    public bool AddPath(string path)
    {
        path = path.Trim().TrimEnd('\\');
        if (path.Length == 0 || ExcludedPaths.Contains(path, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        ExcludedPaths.Add(path);
        return true;
    }

    public bool AddName()
    {
        var name = NewName.Trim().Trim('\\', '/');
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || ExcludedNames.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        ExcludedNames.Add(name);
        NewName = string.Empty;
        return true;
    }

    public void ResetIndexDefaults()
    {
        ExcludedPaths.Clear();
        foreach (var path in ExclusionRules.DefaultPaths)
        {
            ExcludedPaths.Add(path);
        }

        ExcludedNames.Clear();
        foreach (var name in ExclusionRules.DefaultNames)
        {
            ExcludedNames.Add(name);
        }

        IncludeHidden = false;
        IncludeSystem = false;
        HideAppFolders = true;
    }

    /// <summary>The settings to save; untouched fields (e.g. re-scan interval) are kept.</summary>
    public AppSettings BuildSettings()
    {
        var result = _original.Clone();
        result.Hotkey = _hotkey.ToString();
        result.StartWithWindows = _startWithWindows;
        result.Theme = _theme;
        result.ExcludedPaths = ExcludedPaths.ToList();
        result.ExcludedNames = ExcludedNames.ToList();
        result.IncludeHidden = _includeHidden;
        result.IncludeSystem = _includeSystem;
        result.HideAppFolders = _hideAppFolders;
        return result;
    }

    private void SetTheme(bool selected, ThemeMode mode)
    {
        if (!selected || _theme == mode)
        {
            return;
        }

        _theme = mode;
        OnPropertyChanged(nameof(IsDark));
        OnPropertyChanged(nameof(IsLight));
        OnPropertyChanged(nameof(IsSystemTheme));
        OnPropertyChanged(nameof(Theme));
    }

    private void ValidateHotkey()
    {
        _suggestion = null;
        if (!_hotkey.IsValid)
        {
            HotkeyValid = false;
            HotkeyMessage = Strings.SettingsShortcutInvalid;
        }
        else if (!_isAvailable(_hotkey))
        {
            HotkeyValid = false;
            HotkeyMessage = Strings.SettingsShortcutTaken;
            _suggestion = _suggest();
        }
        else
        {
            HotkeyValid = true;
            HotkeyMessage = Strings.SettingsShortcutHelp;
        }

        OnPropertyChanged(nameof(SuggestionText));
        OnPropertyChanged(nameof(HasSuggestion));
    }
}
