using Microsoft.Win32;

namespace Snapseek.App.Services;

/// <summary>"Start with Windows" through HKCU\Software\Microsoft\Windows\CurrentVersion\Run (no admin rights needed).</summary>
internal sealed class StartupRegistration(string runKeyPath = StartupRegistration.RunKey, string valueName = "Snapseek")
{
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static string CommandFor(string executable) => $"\"{executable}\" {App.BackgroundArgument}";

    public bool IsEnabled(string executable)
    {
        using var key = Registry.CurrentUser.OpenSubKey(runKeyPath);
        return key?.GetValue(valueName) is string command
            && string.Equals(command, CommandFor(executable), StringComparison.OrdinalIgnoreCase);
    }

    public void Set(bool enabled, string executable)
    {
        using var key = Registry.CurrentUser.CreateSubKey(runKeyPath, writable: true);
        if (enabled)
        {
            key.SetValue(valueName, CommandFor(executable), RegistryValueKind.String);
        }
        else if (key.GetValue(valueName) is not null)
        {
            key.DeleteValue(valueName, throwOnMissingValue: false);
        }
    }
}
