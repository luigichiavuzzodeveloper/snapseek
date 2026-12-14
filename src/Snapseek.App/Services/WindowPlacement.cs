using System.Windows;
using System.Windows.Interop;
using Snapseek.App.Interop;

namespace Snapseek.App.Services;

/// <summary>Places a window horizontally centered in the upper part of the monitor under the mouse.</summary>
internal static class WindowPlacement
{
    /// <summary>Fraction of the work area height above the window's visible top edge.</summary>
    private const double TopFraction = 0.18;

    public static void PlaceOnCursorMonitor(Window window, double shadowMargin)
    {
        var handle = new WindowInteropHelper(window).EnsureHandle();
        if (!NativeMethods.GetCursorPos(out var cursor))
        {
            return;
        }

        var monitor = NativeMethods.MonitorFromPoint(cursor, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var info = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        if (!NativeMethods.GetMonitorInfo(monitor, ref info))
        {
            return;
        }

        var scale = 1.0;
        if (NativeMethods.GetDpiForMonitor(monitor, NativeMethods.MDT_EFFECTIVE_DPI, out var dpiX, out _) == 0 && dpiX > 0)
        {
            scale = dpiX / 96.0;
        }

        var work = info.rcWork;

        // Move twice: the first move may change the window's DPI (PerMonitorV2), which resizes it.
        for (var pass = 0; pass < 2; pass++)
        {
            var width = NativeMethods.GetWindowRect(handle, out var rect) && rect.Width > 0
                ? rect.Width
                : (int)(window.Width * scale);
            var x = work.Left + ((work.Width - width) / 2);
            var y = work.Top + (int)(work.Height * TopFraction) - (int)(shadowMargin * scale);
            NativeMethods.SetWindowPos(handle, IntPtr.Zero, x, Math.Max(work.Top, y), 0, 0,
                NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE);
        }
    }

    /// <summary>
    /// Brings the window to the foreground. The hotkey message usually grants that right; if Windows
    /// refuses, temporarily attach to the foreground thread's input queue.
    /// </summary>
    /// <returns>True when the window ended up in the foreground.</returns>
    public static bool ForceForeground(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        window.Activate();
        if (NativeMethods.GetForegroundWindow() == handle || NativeMethods.SetForegroundWindow(handle))
        {
            return true;
        }

        var foregroundThread = NativeMethods.GetWindowThreadProcessId(NativeMethods.GetForegroundWindow(), IntPtr.Zero);
        var ourThread = NativeMethods.GetCurrentThreadId();
        if (foregroundThread == ourThread)
        {
            return true;
        }

        NativeMethods.AttachThreadInput(ourThread, foregroundThread, true);
        try
        {
            NativeMethods.SetForegroundWindow(handle);
            window.Activate();
        }
        finally
        {
            NativeMethods.AttachThreadInput(ourThread, foregroundThread, false);
        }

        return NativeMethods.GetForegroundWindow() == handle;
    }
}
