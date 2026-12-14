using System.Windows.Interop;
using Snapseek.App.Interop;
using Snapseek.Core.Settings;

namespace Snapseek.App.Services;

/// <summary>
/// Global shortcut through RegisterHotKey on a message-only window. RegisterHotKey takes precedence over
/// the system's Alt+Space window menu, so the default shortcut works while any window is focused.
/// </summary>
internal sealed class HotkeyManager : IDisposable
{
    private const int HotkeyId = 0x5EE1;
    private const int ProbeId = 0x5EE2;
    private static readonly IntPtr MessageOnlyParent = new(-3);

    private readonly HwndSource _source;

    public HotkeyManager()
    {
        _source = new HwndSource(new HwndSourceParameters("Snapseek hotkey sink")
        {
            ParentWindow = MessageOnlyParent,
            WindowStyle = 0,
            Width = 0,
            Height = 0,
        });
        _source.AddHook(WndProc);
    }

    public event EventHandler? Pressed;

    public HotkeyGesture? Current { get; private set; }

    /// <summary>Replaces the registered shortcut. On failure nothing stays registered.</summary>
    public bool TryRegister(HotkeyGesture gesture)
    {
        Unregister();
        if (!gesture.IsValid)
        {
            return false;
        }

        if (!NativeMethods.RegisterHotKey(_source.Handle, HotkeyId, (uint)gesture.Modifiers | NativeMethods.MOD_NOREPEAT, (uint)gesture.VirtualKey))
        {
            return false;
        }

        Current = gesture;
        return true;
    }

    /// <summary>True when the shortcut is ours already or nobody else holds it.</summary>
    public bool IsAvailable(HotkeyGesture gesture)
    {
        if (Current == gesture)
        {
            return true;
        }

        if (!gesture.IsValid || !NativeMethods.RegisterHotKey(_source.Handle, ProbeId, (uint)gesture.Modifiers | NativeMethods.MOD_NOREPEAT, (uint)gesture.VirtualKey))
        {
            return false;
        }

        NativeMethods.UnregisterHotKey(_source.Handle, ProbeId);
        return true;
    }

    /// <summary>First free shortcut among <see cref="HotkeyGesture.Alternatives"/>, if any.</summary>
    public HotkeyGesture? SuggestAlternative() =>
        HotkeyGesture.Alternatives.Cast<HotkeyGesture?>().FirstOrDefault(g => IsAvailable(g!.Value));

    public void Unregister()
    {
        if (Current is not null)
        {
            NativeMethods.UnregisterHotKey(_source.Handle, HotkeyId);
            Current = null;
        }
    }

    public void Dispose()
    {
        Unregister();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            Pressed?.Invoke(this, EventArgs.Empty);
        }

        return IntPtr.Zero;
    }
}
