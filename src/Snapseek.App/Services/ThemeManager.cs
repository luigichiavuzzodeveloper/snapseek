using System.Windows;
using Microsoft.Win32;
using Snapseek.Core.Logging;
using Snapseek.Core.Settings;

namespace Snapseek.App.Services;

/// <summary>Swaps the Sonar theme dictionary at runtime; "System" follows the Windows app theme.</summary>
internal sealed class ThemeManager : IDisposable
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private readonly Application _application;
    private readonly ILog _log;
    private ThemeMode _mode = ThemeMode.Dark;

    public ThemeManager(Application application, ILog log)
    {
        _application = application;
        _log = log;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
    }

    public bool IsDark { get; private set; } = true;

    public void Apply(ThemeMode mode)
    {
        _mode = mode;
        var dark = mode switch
        {
            ThemeMode.Light => false,
            ThemeMode.System => !WindowsUsesLightTheme(),
            _ => true,
        };
        IsDark = dark;

        var source = new Uri(dark ? "Themes/Sonar.Dark.xaml" : "Themes/Sonar.Light.xaml", UriKind.Relative);
        var dictionaries = _application.Resources.MergedDictionaries;
        var existing = dictionaries.FirstOrDefault(d => d.Source?.OriginalString.Contains("Sonar.", StringComparison.Ordinal) == true);
        if (existing?.Source == source)
        {
            return;
        }

        var replacement = new ResourceDictionary { Source = source };
        if (existing is null)
        {
            dictionaries.Add(replacement);
        }
        else
        {
            dictionaries[dictionaries.IndexOf(existing)] = replacement;
        }
    }

    public void Dispose()
    {
        SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
    }

    private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (_mode == ThemeMode.System && e.Category == UserPreferenceCategory.General)
        {
            _application.Dispatcher.InvokeAsync(() => Apply(_mode));
        }
    }

    private bool WindowsUsesLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue("AppsUseLightTheme") is int value && value != 0;
        }
        catch (System.Security.SecurityException ex)
        {
            _log.Warn("Cannot read the Windows theme setting", ex);
            return false;
        }
    }
}
