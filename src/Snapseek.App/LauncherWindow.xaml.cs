using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using Snapseek.App.Resources;
using Snapseek.App.Services;
using Snapseek.App.ViewModels;
using Snapseek.Core.Logging;

namespace Snapseek.App;

public partial class LauncherWindow : Window
{
    private const double ShadowMargin = 24;

    private readonly LauncherViewModel _viewModel;
    private readonly ILog _log;
    private bool _isShown;
    private ListBoxItem? _pressedItem;
    private HashSet<string> _previousPaths = new(StringComparer.OrdinalIgnoreCase);

    internal LauncherWindow(LauncherViewModel viewModel, ILog log)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _log = log;
        DataContext = viewModel;

        viewModel.HideRequested += (_, _) => HideLauncher();
        viewModel.ResultsReplaced += (_, _) => AnimateNewRows();
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        PreviewKeyDown += OnPreviewKeyDown;
        Deactivated += (_, _) =>
        {
            _log.Debug("Launcher deactivated");
            HideLauncher();
        };
        ResultsList.PreviewMouseLeftButtonDown += OnResultPressed;
        ResultsList.PreviewMouseLeftButtonUp += OnResultClicked;
    }

    /// <summary>Raised when the user copied a path (the app shows a short confirmation).</summary>
    public event EventHandler<string>? PathCopied;

    public bool IsLauncherVisible => _isShown;

    public void ToggleLauncher()
    {
        if (_isShown)
        {
            HideLauncher();
        }
        else
        {
            ShowLauncher();
        }
    }

    public void ShowLauncher()
    {
        _viewModel.Reset();
        WindowPlacement.PlaceOnCursorMonitor(this, ShadowMargin);
        _previousPaths.Clear();
        Show();
        Motion.Appear(Chrome, ChromeScale);
        var foreground = WindowPlacement.ForceForeground(this);
        _log.Debug($"Launcher shown (foreground: {foreground}, active: {IsActive})");
        SearchBox.Focus();
        Keyboard.Focus(SearchBox);
        _isShown = true;
        _viewModel.OnShown();
    }

    public void HideLauncher()
    {
        if (!_isShown)
        {
            return;
        }

        _isShown = false;
        _pressedItem = null;
        Hide();
        _viewModel.OnHidden();
    }

    /// <summary>Only rows that were not visible before animate in, so typing does not make the list flicker.</summary>
    private void AnimateNewRows()
    {
        var results = _viewModel.Results;
        var newRows = new HashSet<int>();
        for (var i = 0; i < results.Count; i++)
        {
            if (!_previousPaths.Contains(results[i].FullPath))
            {
                newRows.Add(i);
            }
        }

        _previousPaths = results.Select(r => r.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Dispatcher.InvokeAsync(() => Motion.StaggerRows(ResultsList, newRows), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        switch (e.Key)
        {
            case Key.Escape:
                HideLauncher();
                e.Handled = true;
                break;
            case Key.Down:
                _viewModel.MoveSelection(1);
                e.Handled = true;
                break;
            case Key.Up:
                _viewModel.MoveSelection(-1);
                e.Handled = true;
                break;
            case Key.PageDown:
                _viewModel.MoveSelection(VisibleRows());
                e.Handled = true;
                break;
            case Key.PageUp:
                _viewModel.MoveSelection(-VisibleRows());
                e.Handled = true;
                break;
            case Key.Home when ctrl:
                _viewModel.SelectFirst();
                e.Handled = true;
                break;
            case Key.End when ctrl:
                _viewModel.SelectLast();
                e.Handled = true;
                break;
            case Key.Enter when ctrl:
                _viewModel.RevealSelected();
                e.Handled = true;
                break;
            case Key.Enter:
                _viewModel.OpenSelected();
                e.Handled = true;
                break;
            case Key.C when ctrl && SearchBox.SelectionLength == 0:
                e.Handled = CopySelectedPath();
                break;
        }
    }

    private int VisibleRows() => Math.Max(2, (int)(ResultsList.ActualHeight / 58));

    private bool CopySelectedPath()
    {
        if (_viewModel.SelectedPath is not { } path)
        {
            return false;
        }

        _ = CopyToClipboardAsync(path);
        return true;
    }

    /// <summary>The clipboard can be briefly locked by another process: retry without blocking the UI.</summary>
    private async Task CopyToClipboardAsync(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                Clipboard.SetText(path);
                _viewModel.ShowNotice(Strings.CopiedPath);
                Announce(Strings.CopiedPath);
                PathCopied?.Invoke(this, path);
                return;
            }
            catch (COMException ex) when (attempt < 5)
            {
                _log.Debug($"Clipboard busy ({ex.HResult:X}), retrying");
                await Task.Delay(40);
            }
            catch (COMException ex)
            {
                _log.Warn("Cannot copy path to the clipboard", ex);
                return;
            }
        }
    }

    private ListBoxItem? ItemAt(MouseButtonEventArgs e) =>
        e.OriginalSource is DependencyObject source ? ItemsControl.ContainerFromElement(ResultsList, source) as ListBoxItem : null;

    private void OnResultPressed(object sender, MouseButtonEventArgs e)
    {
        _pressedItem = ItemAt(e);
    }

    /// <summary>
    /// Opens only on a full click (press and release on the same row): a release alone can come from a
    /// click that started in another window just before the launcher appeared under the mouse.
    /// </summary>
    private void OnResultClicked(object sender, MouseButtonEventArgs e)
    {
        var pressed = _pressedItem;
        _pressedItem = null;
        if (ItemAt(e) is { } item && ReferenceEquals(item, pressed))
        {
            ResultsList.SelectedItem = item.DataContext;
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                _viewModel.RevealSelected();
            }
            else
            {
                _viewModel.OpenSelected();
            }

            e.Handled = true;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(LauncherViewModel.SelectedItem) || _viewModel.SelectedItem is not { } selected)
        {
            return;
        }

        ResultsList.ScrollIntoView(selected);
        Announce(selected);
    }

    private void Announce(ResultItemViewModel item) =>
        Announce(Strings.Format(
            nameof(Strings.ResultAnnouncement),
            item.Name,
            item.IsDirectory ? Strings.FolderKind : Strings.FileKind,
            _viewModel.SelectedIndex + 1,
            _viewModel.Results.Count));

    private void Announce(string text)
    {
        Announcer.Text = text;
        var peer = UIElementAutomationPeer.FromElement(Announcer) ?? UIElementAutomationPeer.CreatePeerForElement(Announcer);
        peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
