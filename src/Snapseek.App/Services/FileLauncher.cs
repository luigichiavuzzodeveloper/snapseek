using System.ComponentModel;
using System.Diagnostics;
using Snapseek.Core.Logging;

namespace Snapseek.App.Services;

/// <summary>Opens files with their default program, reveals them in Explorer and copies paths.</summary>
internal sealed class FileLauncher(ILog log)
{
    /// <summary>Opens with the default program; returns an error message on failure.</summary>
    public string? Open(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
            return null;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1155)
        {
            // ERROR_NO_ASSOCIATION: let the user pick a program.
            return TryOpenWith(path);
        }
        catch (Win32Exception ex)
        {
            log.Warn($"Cannot open {path}", ex);
            return ex.Message;
        }
        catch (InvalidOperationException ex)
        {
            log.Warn($"Cannot open {path}", ex);
            return ex.Message;
        }
    }

    /// <summary>Opens the containing folder in Explorer with the item selected.</summary>
    public string? RevealInFolder(string path)
    {
        try
        {
            var arguments = $"/select,\"{path}\"";
            Process.Start(new ProcessStartInfo("explorer.exe", arguments) { UseShellExecute = true })?.Dispose();
            return null;
        }
        catch (Win32Exception ex)
        {
            log.Warn($"Cannot reveal {path}", ex);
            return ex.Message;
        }
    }

    private string? TryOpenWith(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = "openas" })?.Dispose();
            return null;
        }
        catch (Win32Exception ex)
        {
            log.Warn($"Cannot show Open With for {path}", ex);
            return ex.Message;
        }
    }
}
