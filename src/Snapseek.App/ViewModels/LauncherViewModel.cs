using System.Windows.Threading;
using Snapseek.App.Resources;
using Snapseek.App.Services;
using Snapseek.Core.Logging;
using Snapseek.Core.Search;
using Snapseek.Core.Services;

namespace Snapseek.App.ViewModels;

/// <summary>State and commands of the launcher window. All members are used on the UI thread.</summary>
public sealed class LauncherViewModel : ObservableObject
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(30);

    private readonly IndexService _index;
    private readonly IconCache _icons;
    private readonly FileLauncher _launcher;
    private readonly ILog _log;
    private readonly DispatcherTimer _progressTimer;
    private readonly Dispatcher _dispatcher;
    private CancellationTokenSource? _searchCancellation;
    private string _query = string.Empty;
    private IReadOnlyList<ResultItemViewModel> _results = Array.Empty<ResultItemViewModel>();
    private int _selectedIndex = -1;
    private string _statusText = string.Empty;
    private string _hotkeyText = string.Empty;
    private int _totalMatches;
    private bool _showingRecent;
    private string? _notice;
    private DispatcherTimer? _noticeTimer;

    internal LauncherViewModel(IndexService index, IconCache icons, FileLauncher launcher, ILog log)
    {
        _index = index;
        _icons = icons;
        _launcher = launcher;
        _log = log;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _progressTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(400), DispatcherPriority.Background, (_, _) => UpdateStatus(), _dispatcher);

        // Index events come from background threads.
        _index.StatusChanged += (_, _) => _dispatcher.InvokeAsync(OnIndexChanged);
        _index.IndexReplaced += (_, _) => _dispatcher.InvokeAsync(OnIndexChanged);
        UpdateStatus();
    }

    /// <summary>Asks the view to hide (after opening an item, or on Escape).</summary>
    public event EventHandler? HideRequested;

    /// <summary>Raised when an action failed and the user should be told (title, message).</summary>
    public event EventHandler<(string Title, string Message)>? ErrorRaised;

    /// <summary>Raised after the result list was replaced (lets the view restart its entry animation).</summary>
    public event EventHandler? ResultsReplaced;

    public string Query
    {
        get => _query;
        set
        {
            if (SetProperty(ref _query, value ?? string.Empty))
            {
                OnPropertyChanged(nameof(HasQuery));
                ClearNotice();
                ScheduleSearch();
            }
        }
    }

    public bool HasQuery => _query.Length > 0;

    public IReadOnlyList<ResultItemViewModel> Results
    {
        get => _results;
        private set
        {
            if (SetProperty(ref _results, value))
            {
                OnPropertyChanged(nameof(HasResults));
            }
        }
    }

    public bool HasResults => _results.Count > 0;

    /// <summary>True when the list shows recent items for an empty query.</summary>
    public bool ShowingRecent
    {
        get => _showingRecent;
        private set => SetProperty(ref _showingRecent, value);
    }

    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            if (SetProperty(ref _selectedIndex, value))
            {
                OnPropertyChanged(nameof(SelectedItem));
            }
        }
    }

    public ResultItemViewModel? SelectedItem =>
        _selectedIndex >= 0 && _selectedIndex < _results.Count ? _results[_selectedIndex] : null;

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public string HotkeyText
    {
        get => _hotkeyText;
        set => SetProperty(ref _hotkeyText, value);
    }

    /// <summary>Called by the view each time the window is shown.</summary>
    public void OnShown()
    {
        _progressTimer.Start();
        if (_query.Length == 0)
        {
            ScheduleSearch();
        }
    }

    public void OnHidden()
    {
        _progressTimer.Stop();
        _searchCancellation?.Cancel();
    }

    public void Reset()
    {
        Query = string.Empty;
    }

    public void MoveSelection(int delta)
    {
        if (_results.Count == 0)
        {
            return;
        }

        var next = _selectedIndex + delta;
        if (Math.Abs(delta) == 1)
        {
            // Arrow keys wrap around; page keys stop at the ends.
            next = (next + _results.Count) % _results.Count;
        }

        SelectedIndex = Math.Clamp(next, 0, _results.Count - 1);
    }

    public void SelectFirst() => SelectedIndex = _results.Count > 0 ? 0 : -1;

    public void SelectLast() => SelectedIndex = _results.Count - 1;

    public void OpenSelected()
    {
        if (SelectedItem is not { } item)
        {
            return;
        }

        HideRequested?.Invoke(this, EventArgs.Empty);
        var error = _launcher.Open(item.FullPath);
        if (error is null)
        {
            _index.Recents.Record(item.FullPath);
        }
        else
        {
            ErrorRaised?.Invoke(this, (Strings.OpenFailedTitle, $"{item.FullPath}\n{error}"));
        }
    }

    public void RevealSelected()
    {
        if (SelectedItem is not { } item)
        {
            return;
        }

        HideRequested?.Invoke(this, EventArgs.Empty);
        var error = _launcher.RevealInFolder(item.FullPath);
        if (error is null)
        {
            _index.Recents.Record(item.FullPath);
        }
        else
        {
            ErrorRaised?.Invoke(this, (Strings.OpenFailedTitle, $"{item.FullPath}\n{error}"));
        }
    }

    /// <summary>Returns the selected path for the clipboard, or null when nothing is selected.</summary>
    public string? SelectedPath => SelectedItem?.FullPath;

    private void OnIndexChanged()
    {
        UpdateStatus();
        if (_progressTimer.IsEnabled)
        {
            // Window is visible: refresh results against the new index.
            ScheduleSearch();
        }
    }

    private async void ScheduleSearch()
    {
        _searchCancellation?.Cancel();
        var cancellation = new CancellationTokenSource();
        _searchCancellation = cancellation;
        var text = _query;
        try
        {
            if (text.Trim().Length == 0)
            {
                var recent = await Task.Run(LoadRecentItems, cancellation.Token);
                if (!cancellation.IsCancellationRequested)
                {
                    ApplyResults(recent, recent.Count, recent: true);
                }

                return;
            }

            await Task.Delay(Debounce, cancellation.Token);
            var response = await Task.Run(() => _index.Search(text, cancellation.Token), cancellation.Token);
            if (!cancellation.IsCancellationRequested)
            {
                ApplyResults(response.Results.Select((r, i) => new ResultItemViewModel(r, i)).ToList(), response.TotalMatches, recent: false);
            }
        }
        catch (OperationCanceledException)
        {
            // Superseded by a newer keystroke.
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or AggregateException)
        {
            _log.Error($"Search failed for '{text}'", ex);
        }
    }

    /// <summary>Recent items that still exist (runs on a background thread: it touches the disk).</summary>
    private List<ResultItemViewModel> LoadRecentItems()
    {
        return _index.Recents.GetTop(8)
            .Where(r => File.Exists(r.Path) || Directory.Exists(r.Path))
            .Select((r, i) => new ResultItemViewModel(
                Path.GetFileName(r.Path.TrimEnd('\\')) is { Length: > 0 } name ? name : r.Path,
                r.Path,
                Directory.Exists(r.Path),
                Array.Empty<MatchRange>(),
                i))
            .ToList();
    }

    private void ApplyResults(List<ResultItemViewModel> items, int totalMatches, bool recent)
    {
        _totalMatches = totalMatches;
        ShowingRecent = recent && items.Count > 0;
        Results = items;
        SelectedIndex = items.Count > 0 ? 0 : -1;
        ResultsReplaced?.Invoke(this, EventArgs.Empty);
        UpdateStatus();
        LoadIconsAsync(items);
    }

    private void LoadIconsAsync(List<ResultItemViewModel> items)
    {
        foreach (var item in items)
        {
            var cached = _icons.TryGetCached(item.FullPath, item.IsDirectory);
            if (cached is not null)
            {
                item.Icon = cached;
                continue;
            }

            _icons.GetAsync(item.FullPath, item.IsDirectory).ContinueWith(
                task => item.Icon = task.Result,
                CancellationToken.None,
                TaskContinuationOptions.OnlyOnRanToCompletion,
                TaskScheduler.FromCurrentSynchronizationContext());
        }
    }

    /// <summary>Shows a short confirmation (e.g. "Path copied") in the footer for a moment.</summary>
    public void ShowNotice(string text, TimeSpan? duration = null)
    {
        _notice = text;
        _noticeTimer ??= new DispatcherTimer(DispatcherPriority.Background, _dispatcher);
        _noticeTimer.Stop();
        _noticeTimer.Interval = duration ?? TimeSpan.FromSeconds(1.5);
        _noticeTimer.Tick -= OnNoticeElapsed;
        _noticeTimer.Tick += OnNoticeElapsed;
        _noticeTimer.Start();
        UpdateStatus();
    }

    /// <summary>The footer text currently shown is a transient notice.</summary>
    public bool IsShowingNotice => _notice is not null;

    private void OnNoticeElapsed(object? sender, EventArgs e) => ClearNotice();

    private void ClearNotice()
    {
        if (_notice is null)
        {
            return;
        }

        _notice = null;
        _noticeTimer?.Stop();
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        if (_notice is not null)
        {
            StatusText = _notice;
            return;
        }

        var status = _index.Status;
        if (_index.Index.LiveCount == 0 && status is IndexStatus.Starting or IndexStatus.Loading)
        {
            StatusText = Strings.LoadingStatus;
        }
        else if (_index.Index.LiveCount == 0 && status == IndexStatus.Scanning)
        {
            StatusText = Strings.Format(nameof(Strings.IndexingStatus), _index.ScanProgress);
        }
        else if (_index.Index.LiveCount == 0 && status == IndexStatus.Failed)
        {
            StatusText = Strings.IndexFailedStatus;
        }
        else if (_showingRecent)
        {
            StatusText = Strings.RecentHeader;
        }
        else if (_query.Trim().Length == 0)
        {
            StatusText = string.Empty;
        }
        else if (_totalMatches == 0)
        {
            StatusText = Strings.NoResults;
        }
        else if (_totalMatches == 1)
        {
            StatusText = Strings.ResultCountOne;
        }
        else if (_totalMatches > _results.Count)
        {
            StatusText = Strings.Format(nameof(Strings.ResultCountMore), _totalMatches, _results.Count);
        }
        else
        {
            StatusText = Strings.Format(nameof(Strings.ResultCountMany), _totalMatches);
        }
    }
}
