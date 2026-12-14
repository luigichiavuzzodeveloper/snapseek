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
    private Point _pressPoint;
    private HashSet<string> _previousPaths = new(StringComparer.OrdinalIgnoreCase);

    internal LauncherWindow(LauncherViewModel viewModel, ILog log)
    {
        InitializeComponent();
        _viewModel = viewModel;
        _log = log;
        DataContext = viewModel;

        viewModel.ResultsReplaced += (_, _) => AnimateNewRows();
        viewModel.PropertyChanged += OnViewModelPropertyChanged;
        PreviewKeyDown += OnPreviewKeyDown;

        // The window only closes when the user asks (Esc, the shortcut, the close button). When another
        // app comes to the front (for example the file just opened) it stays open behind it, and is on
        // top again as soon as it is used.
        Deactivated += (_, _) =>
        {
            _log.Debug("Launcher deactivated (stays open)");
            Topmost = false;
        };
        Activated += (_, _) => Topmost = true;

        HeaderBar.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                DragMove();
            }
        };
        CloseButton.Click += (_, _) => HideLauncher();

        ResultsList.PreviewMouseLeftButtonDown += OnResultPressed;
        ResultsList.PreviewMouseMove += OnResultMouseMove;
        ResultsList.PreviewMouseLeftButtonUp += OnResultClicked;
    }

    /// <summary>Raised when the user copied a path (the app shows a short confirmation).</summary>
    public event EventHandler<string>? PathCopied;

    public bool IsLauncherVisible => _isShown;

    /// <summary>The shortcut: hides the window when it is in use, brings it back when it is behind other apps.</summary>
    public void ToggleLauncher()
    {
        if (!_isShown)
        {
            ShowLauncher();
        }
        else if (IsActive)
        {
            HideLauncher();
        }
        else
        {
            BringToFront();
        }
    }

    /// <summary>Brings the open window back to the front, keeping the current search.</summary>
    public void BringToFront()
    {
        Topmost = true;
        var foreground = WindowPlacement.ForceForeground(this);
        _log.Debug($"Launcher brought to front (foreground: {foreground})");
        SearchBox.Focus();
        Keyboard.Focus(SearchBox);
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

    private int VisibleRows() => Math.Max(2, (int)(ResultsList.ActualHeight / 50)); // 48 px row + 2 px margin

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
        _pressPoint = e.GetPosition(ResultsList);
    }

    /// <summary>
    /// Dragging a result hands the file to the drop target (Explorer, mail, chat, browser upload...).
    /// Only copy and link are offered, so a drop never moves the user's file away from its folder.
    /// </summary>
    private void OnResultMouseMove(object sender, MouseEventArgs e)
    {
        if (_pressedItem is not { DataContext: ResultItemViewModel result } item || e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        var delta = e.GetPosition(ResultsList) - _pressPoint;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        // A drag is not a click: releasing the button afterwards must not open the item.
        _pressedItem = null;
        ResultsList.SelectedItem = result;
        var data = new DataObject(DataFormats.FileDrop, new[] { result.FullPath });
        data.SetText(result.FullPath);
        try
        {
            var effect = DragDrop.DoDragDrop(item, data, DragDropEffects.Copy | DragDropEffects.Link);
            _log.Debug($"Dragged {result.FullPath}: {effect}");
        }
        catch (COMException ex)
        {
            _log.Warn($"Drag and drop of {result.FullPath} failed", ex);
        }

        e.Handled = true;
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
