using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;
using Snapseek.App.Resources;
using Snapseek.App.ViewModels;
using Snapseek.Core.Settings;

namespace Snapseek.App;

public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _viewModel;
    private readonly Action<bool> _suspendHotkey;

    /// <param name="suspendHotkey">Called with true while the shortcut box has focus, so the current global
    /// shortcut can be typed into it, and with false afterwards.</param>
    internal SettingsWindow(SettingsViewModel viewModel, Action<bool> suspendHotkey, Action rebuild, Action clearRecent)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _suspendHotkey = suspendHotkey;
        DataContext = viewModel;

        TitleBar.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                DragMove();
            }
        };
        CloseButton.Click += (_, _) => Close();
        CancelButton.Click += (_, _) => Close();
        SaveButton.Click += (_, _) => Save();
        SuggestionButton.Click += (_, _) => viewModel.UseSuggestion();
        AddPathButton.Click += (_, _) => PickFolder();
        RemovePathButton.Click += (_, _) => RemoveSelected(PathsList, viewModel.ExcludedPaths);
        AddNameButton.Click += (_, _) => viewModel.AddName();
        RemoveNameButton.Click += (_, _) => RemoveSelected(NamesList, viewModel.ExcludedNames);
        NewNameBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                viewModel.AddName();
                e.Handled = true;
            }
        };
        ResetButton.Click += (_, _) => viewModel.ResetIndexDefaults();
        RebuildButton.Click += (_, _) => rebuild();
        ClearRecentButton.Click += (_, _) => clearRecent();

        HotkeyBox.GotKeyboardFocus += (_, _) =>
        {
            _suspendHotkey(true);
            HotkeyBox.Text = Strings.SettingsShortcutPress;
        };
        HotkeyBox.LostKeyboardFocus += (_, _) =>
        {
            _suspendHotkey(false);
            HotkeyBox.Text = viewModel.HotkeyText;
        };
        HotkeyBox.PreviewKeyDown += OnHotkeyBoxKeyDown;
        Closed += (_, _) => _suspendHotkey(false);
    }

    /// <summary>Raised when the user saves; the argument holds the new settings.</summary>
    public event EventHandler<AppSettings>? Saved;

    /// <summary>Shows the dialog focused on the shortcut, e.g. when the default one is taken.</summary>
    public void FocusShortcut()
    {
        Loaded += (_, _) => SuggestionButton.Focus();
    }

    private void OnHotkeyBoxKeyDown(object sender, KeyEventArgs e)
    {
        // Alt combinations arrive as Key.System with the real key in SystemKey.
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.Tab or Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            return; // keep normal keyboard navigation and Esc-to-close
        }

        e.Handled = true;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
        {
            return;
        }

        var modifiers = HotkeyModifiers.None;
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            modifiers |= HotkeyModifiers.Control;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Alt) != 0)
        {
            modifiers |= HotkeyModifiers.Alt;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Shift) != 0)
        {
            modifiers |= HotkeyModifiers.Shift;
        }

        if (Keyboard.IsKeyDown(Key.LWin) || Keyboard.IsKeyDown(Key.RWin))
        {
            modifiers |= HotkeyModifiers.Windows;
        }

        _viewModel.SetHotkey(new HotkeyGesture(modifiers, KeyInterop.VirtualKeyFromKey(key)));
        HotkeyBox.Text = _viewModel.HotkeyText;
    }

    private void PickFolder()
    {
        var dialog = new OpenFolderDialog { Title = Strings.SettingsPickFolder, Multiselect = true };
        if (dialog.ShowDialog(this) == true)
        {
            foreach (var folder in dialog.FolderNames)
            {
                _viewModel.AddPath(folder);
            }
        }
    }

    private static void RemoveSelected(System.Windows.Controls.ListBox list, IList<string> items)
    {
        foreach (var item in list.SelectedItems.Cast<string>().ToList())
        {
            items.Remove(item);
        }
    }

    private void Save()
    {
        if (!_viewModel.HotkeyValid)
        {
            return;
        }

        Saved?.Invoke(this, _viewModel.BuildSettings());
        Close();
    }
}
