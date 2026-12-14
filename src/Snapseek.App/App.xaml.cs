using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Snapseek.App.Resources;
using Snapseek.App.Services;
using Snapseek.App.ViewModels;
using Snapseek.Core;
using Snapseek.Core.Logging;
using Snapseek.Core.Services;
using Snapseek.Core.Settings;

namespace Snapseek.App;

public partial class App : Application
{
    private const string InstanceMutexName = @"Local\Snapseek.Instance";
    private const string ShowEventName = @"Local\Snapseek.Show";
    private const string SettingsEventName = @"Local\Snapseek.Settings";
    public const string SettingsArgument = "--settings";
    public const string BackgroundArgument = "--background";
    public const string VerboseArgument = "--verbose";
    public const string GpuArgument = "--gpu";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showSignal;
    private RegisteredWaitHandle? _showWait;
    private EventWaitHandle? _settingsSignal;
    private RegisteredWaitHandle? _settingsWait;
    private FileLog? _log;
    private AppSettings _settings = new();
    private IndexService? _index;
    private LiveUpdater? _liveUpdater;
    private IconCache? _icons;
    private HotkeyManager? _hotkeys;
    private TrayIcon? _tray;
    private LauncherWindow? _launcher;
    private SettingsWindow? _settingsWindow;
    private ThemeManager? _themes;
    private readonly StartupRegistration _startup = new();

    internal ILog Log => (ILog?)_log ?? NullLog.Instance;

    public static string Version =>
        Assembly.GetEntryAssembly()?.GetName().Version?.ToString(3) ?? "1.0.0";

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Single instance: a second launch only asks the running one to show its window.
        _instanceMutex = new Mutex(initiallyOwned: true, InstanceMutexName, out var isFirstInstance);
        if (!isFirstInstance)
        {
            SignalRunningInstance(e.Args.Contains(SettingsArgument, StringComparer.OrdinalIgnoreCase) ? SettingsEventName : ShowEventName);
            Shutdown();
            return;
        }

        // Software rendering: the launcher is small and mostly static, and the Direct3D path loads the
        // GPU driver into the process (measured: +26 driver threads, about +100 MB private memory).
        // See docs/PERF.md and DECISIONS.md D6.
        if (!e.Args.Contains(GpuArgument, StringComparer.OrdinalIgnoreCase))
        {
            System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        }

        var verbose = e.Args.Contains(VerboseArgument, StringComparer.OrdinalIgnoreCase);
        _log = new FileLog(AppPaths.LogDirectory, verbose ? LogLevel.Debug : LogLevel.Info);
        HookUnhandledExceptions();
        _log.Info($"Snapseek {Version} starting ({Environment.OSVersion}, {Environment.ProcessorCount} CPUs)");
        if (verbose)
        {
            _log.Debug($"Memory at start: {MemoryReport.Describe()}");
        }

        var firstRun = !File.Exists(AppPaths.SettingsFile);
        _settings = SettingsStore.Load(AppPaths.SettingsFile, _log);
        _themes = new ThemeManager(this, _log);
        _themes.Apply(_settings.Theme);
        SyncStartupRegistration();

        var recents = new RecentStore(AppPaths.RecentFile, _log);
        recents.Load();
        _index = new IndexService(new IndexServiceOptions { Rules = _settings.ToExclusionRules() }, recents, _log);
        _icons = new IconCache(_log);

        var viewModel = new LauncherViewModel(_index, _icons, new FileLauncher(_log), _log);
        _launcher = new LauncherWindow(viewModel, _log);
        viewModel.ErrorRaised += (_, error) => _tray?.ShowNotification(error.Title, error.Message, warning: true);

        _tray = new TrayIcon(AppIcon.Load(), ShowLauncher, OpenSettings, Rebuild, OpenLogFolder, ExitApplication);
        _index.StatusChanged += (_, _) => Dispatcher.InvokeAsync(UpdateTrayToolTip);
        UpdateTrayToolTip();

        _hotkeys = new HotkeyManager();
        _hotkeys.Pressed += (_, _) => _launcher.ToggleLauncher();
        var hotkeyOk = ApplyHotkey(_settings.HotkeyGesture, notifyOnFailure: true);

        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) =>
        {
            Log.Debug("Show requested by another instance");
            Dispatcher.InvokeAsync(ShowLauncher);
        }, null, Timeout.Infinite, executeOnlyOnce: false);

        _liveUpdater = new LiveUpdater(_index, _log);
        _index.StartPeriodicRescan(TimeSpan.FromMinutes(_settings.RescanIntervalMinutes));
        _settingsSignal = new EventWaitHandle(false, EventResetMode.AutoReset, SettingsEventName);
        _settingsWait = ThreadPool.RegisterWaitForSingleObject(_settingsSignal, (_, _) => Dispatcher.InvokeAsync(OpenSettings), null, Timeout.Infinite, executeOnlyOnce: false);

        if (verbose)
        {
            Log.Debug($"Memory after UI setup: {MemoryReport.Describe()}");
            _index.IndexReplaced += (_, index) => Log.Debug($"Memory after index swap ({index.LiveCount:N0} entries): {MemoryReport.Describe()}");
        }

        _ = _index.StartAsync();

        if (firstRun)
        {
            SaveSettings();
            _tray.ShowNotification(Strings.WelcomeTitle, Strings.Format(nameof(Strings.WelcomeText), _settings.HotkeyGesture));
        }

        if (!hotkeyOk || e.Args.Contains(SettingsArgument, StringComparer.OrdinalIgnoreCase))
        {
            // The shortcut is taken: open the settings with a free alternative proposed.
            OpenSettings(focusShortcut: !hotkeyOk);
        }
        else if (!e.Args.Contains(BackgroundArgument, StringComparer.OrdinalIgnoreCase))
        {
            ShowLauncher();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _log?.Info("Snapseek exiting");
        _showWait?.Unregister(null);
        _showSignal?.Dispose();
        _settingsWait?.Unregister(null);
        _settingsSignal?.Dispose();
        _hotkeys?.Dispose();
        _tray?.Dispose();
        _themes?.Dispose();
        _liveUpdater?.Dispose();

        // Keep live changes for the next start (the saved index is reloaded before re-scanning).
        _index?.SaveNow();
        _index?.Dispose();
        _icons?.Dispose();
        _log?.Dispose();
        if (_instanceMutex is not null)
        {
            _instanceMutex.Dispose();
        }

        base.OnExit(e);
    }

    private static void SignalRunningInstance(string eventName)
    {
        try
        {
            using var signal = EventWaitHandle.OpenExisting(eventName);

            // This new process may take the foreground; pass that right on so the running instance can activate.
            Interop.NativeMethods.AllowSetForegroundWindow(Interop.NativeMethods.ASFW_ANY);
            signal.Set();
        }
        catch (WaitHandleCannotBeOpenedException)
        {
            // The first instance is still starting; it shows its window by itself.
        }
    }

    private void ShowLauncher()
    {
        if (_launcher is { IsLauncherVisible: false })
        {
            if (_launcher.DataContext is LauncherViewModel viewModel)
            {
                viewModel.HotkeyText = (_hotkeys?.Current ?? _settings.HotkeyGesture).ToString();
            }

            _launcher.ShowLauncher();
        }
        else
        {
            // Already open while another app has the focus (tray "Open", a second launch): focus it again.
            _launcher?.BringToFront();
        }
    }

    /// <summary>Registers the shortcut; on failure tells the user and suggests a free alternative.</summary>
    internal bool ApplyHotkey(HotkeyGesture gesture, bool notifyOnFailure)
    {
        if (_hotkeys is null)
        {
            return false;
        }

        if (_hotkeys.TryRegister(gesture))
        {
            _log?.Info($"Registered shortcut {gesture}");
            return true;
        }

        var suggestion = _hotkeys.SuggestAlternative();
        _log?.Warn($"Shortcut {gesture} is taken; suggested {suggestion?.ToString() ?? "none"}");
        if (notifyOnFailure)
        {
            _tray?.ShowNotification(
                Strings.HotkeyTakenTitle,
                Strings.Format(nameof(Strings.HotkeyTakenText), gesture, suggestion?.ToString() ?? "-"),
                warning: true);
        }

        return false;
    }

    private void UpdateTrayToolTip()
    {
        if (_index is null || _tray is null)
        {
            return;
        }

        var hotkey = (_hotkeys?.Current ?? _settings.HotkeyGesture).ToString();
        _tray.SetToolTip(Strings.Format(nameof(Strings.TrayTooltip), hotkey));
    }

    private void OpenSettings() => OpenSettings(focusShortcut: false);

    private void OpenSettings(bool focusShortcut)
    {
        if (_settingsWindow is not null)
        {
            _settingsWindow.Activate();
            return;
        }

        _launcher?.HideLauncher();
        var startup = _settings.StartWithWindows;
        try
        {
            startup = _startup.IsEnabled(ExecutablePath);
        }
        catch (System.Security.SecurityException ex)
        {
            Log.Warn("Cannot read the startup registration", ex);
        }

        var viewModel = new SettingsViewModel(
            _settings,
            startup,
            gesture => _hotkeys?.IsAvailable(gesture) ?? false,
            () => _hotkeys?.SuggestAlternative())
        {
            IndexStats = IndexStatsText(),
        };
        var window = new SettingsWindow(viewModel, SuspendHotkey, Rebuild, () => _index?.Recents.Clear());
        window.Saved += (_, updated) => ApplySettings(updated);

        // Live theme preview; closing restores the saved theme (Cancel reverts the preview).
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(SettingsViewModel.Theme))
            {
                _themes?.Apply(viewModel.Theme);
            }
        };
        // Keep the stats current: the window can open while the index is still loading or scanning.
        EventHandler refreshStats = (_, _) => Dispatcher.InvokeAsync(() => viewModel.IndexStats = IndexStatsText());
        EventHandler<Snapseek.Core.Indexing.FileIndex> refreshOnReplace = (s, _) => refreshStats(s, EventArgs.Empty);
        if (_index is not null)
        {
            _index.StatusChanged += refreshStats;
            _index.IndexReplaced += refreshOnReplace;
        }

        window.Closed += (_, _) =>
        {
            if (_index is not null)
            {
                _index.StatusChanged -= refreshStats;
                _index.IndexReplaced -= refreshOnReplace;
            }

            _settingsWindow = null;
            _themes?.Apply(_settings.Theme);
        };
        if (focusShortcut)
        {
            window.FocusShortcut();
        }

        _settingsWindow = window;
        window.Show();
        window.Activate();
    }

    private string IndexStatsText()
    {
        var roots = _index?.Roots ?? Array.Empty<string>();
        return Strings.Format(nameof(Strings.SettingsIndexStats), _index?.Index.LiveCount ?? 0, string.Join(", ", roots));
    }

    private static string ExecutablePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "Snapseek.exe");

    /// <summary>While the shortcut box is focused the global shortcut is released, so it can be typed.</summary>
    private void SuspendHotkey(bool suspend)
    {
        if (suspend)
        {
            _hotkeys?.Unregister();
        }
        else if (_hotkeys is { Current: null })
        {
            _hotkeys.TryRegister(_settings.HotkeyGesture);
        }
    }

    private void ApplySettings(AppSettings updated)
    {
        if (_hotkeys is not null && updated.HotkeyGesture != _hotkeys.Current && !ApplyHotkey(updated.HotkeyGesture, notifyOnFailure: true))
        {
            // Keep the previous working shortcut.
            updated.Hotkey = _settings.Hotkey;
            _hotkeys.TryRegister(_settings.HotkeyGesture);
        }

        try
        {
            _startup.Set(updated.StartWithWindows, ExecutablePath);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Log.Warn("Cannot update the startup registration", ex);
        }

        _themes?.Apply(updated.Theme);
        var rulesChanged = _settings.ToExclusionRules().Fingerprint != updated.ToExclusionRules().Fingerprint;
        _settings = updated;
        SaveSettings();
        if (_index is not null)
        {
            _index.StartPeriodicRescan(TimeSpan.FromMinutes(updated.RescanIntervalMinutes));
            if (rulesChanged)
            {
                _ = _index.ApplyRulesAsync(updated.ToExclusionRules());
            }
        }

        UpdateTrayToolTip();
        Log.Info($"Settings saved (shortcut {updated.Hotkey}, theme {updated.Theme}, startup {updated.StartWithWindows})");
    }

    /// <summary>Keeps the Run entry pointing at this executable (it may have been moved or updated).</summary>
    private void SyncStartupRegistration()
    {
        try
        {
            if (_settings.StartWithWindows && !_startup.IsEnabled(ExecutablePath))
            {
                _startup.Set(true, ExecutablePath);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Log.Warn("Cannot update the startup registration", ex);
        }
    }

    private void Rebuild()
    {
        _ = _index?.RescanAsync();
    }

    private void OpenLogFolder()
    {
        try
        {
            Directory.CreateDirectory(AppPaths.LogDirectory);
            Process.Start(new ProcessStartInfo(AppPaths.LogDirectory) { UseShellExecute = true })?.Dispose();
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            Log.Warn("Cannot open the log folder", ex);
        }
    }

    private void ExitApplication()
    {
        _launcher?.HideLauncher();
        Shutdown();
    }

    private void SaveSettings()
    {
        try
        {
            SettingsStore.Save(_settings, AppPaths.SettingsFile);
        }
        catch (IOException ex)
        {
            Log.Warn("Cannot save settings", ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            Log.Warn("Cannot save settings", ex);
        }
    }

    private void HookUnhandledExceptions()
    {
        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error("Unhandled UI exception", args.Exception);
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            Log.Error("Unhandled exception (terminating: " + args.IsTerminating + ")", args.ExceptionObject as Exception);
            _log?.Flush(TimeSpan.FromSeconds(1));
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            Log.Error("Unobserved task exception", args.Exception);
            args.SetObserved();
        };
    }
}
