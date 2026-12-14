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
            Process.Start(new ProcessStartInfo("explorer.exe", RevealArguments(path)) { UseShellExecute = true })?.Dispose();
            return null;
        }
        catch (Win32Exception ex)
        {
            log.Warn($"Cannot reveal {path}", ex);
            return ex.Message;
        }
    }

    /// <summary>Explorer arguments that open the parent folder with <paramref name="path"/> selected.</summary>
    internal static string RevealArguments(string path)
    {
        // A trailing backslash before the closing quote would escape it; drive roots keep theirs.
        var trimmed = path.TrimEnd('\\', '/');
        return $"/select,\"{(trimmed.Length > 2 ? trimmed : path)}\"";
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
