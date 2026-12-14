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
    public const string BackgroundArgument = "--background";
    public const string VerboseArgument = "--verbose";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showSignal;
    private RegisteredWaitHandle? _showWait;
    private FileLog? _log;
    private AppSettings _settings = new();
    private IndexService? _index;
    private LiveUpdater? _liveUpdater;
    private IconCache? _icons;
    private HotkeyManager? _hotkeys;
    private TrayIcon? _tray;
    private LauncherWindow? _launcher;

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
            SignalRunningInstance();
            Shutdown();
            return;
        }

        var verbose = e.Args.Contains(VerboseArgument, StringComparer.OrdinalIgnoreCase);
        _log = new FileLog(AppPaths.LogDirectory, verbose ? LogLevel.Debug : LogLevel.Info);
        HookUnhandledExceptions();
        _log.Info($"Snapseek {Version} starting ({Environment.OSVersion}, {Environment.ProcessorCount} CPUs)");

        var firstRun = !File.Exists(AppPaths.SettingsFile);
        _settings = SettingsStore.Load(AppPaths.SettingsFile, _log);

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
        ApplyHotkey(_settings.HotkeyGesture, notifyOnFailure: true);

        _showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        _showWait = ThreadPool.RegisterWaitForSingleObject(_showSignal, (_, _) =>
        {
            Log.Debug("Show requested by another instance");
            Dispatcher.InvokeAsync(ShowLauncher);
        }, null, Timeout.Infinite, executeOnlyOnce: false);

        _liveUpdater = new LiveUpdater(_index, _log);
        _index.StartPeriodicRescan(TimeSpan.FromMinutes(_settings.RescanIntervalMinutes));
        _ = _index.StartAsync();

        if (firstRun)
        {
            SaveSettings();
            _tray.ShowNotification(Strings.WelcomeTitle, Strings.Format(nameof(Strings.WelcomeText), _settings.HotkeyGesture));
        }

        if (!e.Args.Contains(BackgroundArgument, StringComparer.OrdinalIgnoreCase))
        {
            ShowLauncher();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _log?.Info("Snapseek exiting");
        _showWait?.Unregister(null);
        _showSignal?.Dispose();
        _hotkeys?.Dispose();
        _tray?.Dispose();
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

    private static void SignalRunningInstance()
    {
        try
        {
            using var signal = EventWaitHandle.OpenExisting(ShowEventName);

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

    private void OpenSettings()
    {
        // Implemented in the settings phase.
        ShowLauncher();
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
