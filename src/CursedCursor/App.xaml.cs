using System.Diagnostics;
using CursedCursor.Core;
using CursedCursor.Engine;
using CursedCursor.Shell;
using CursedCursor.UI;
using Microsoft.UI.Xaml;
using Microsoft.Win32;

namespace CursedCursor;

public partial class App : Application
{
    public static new App Current => (App)Application.Current;

    public CommandLine Options { get; }
    public SettingsStore Store { get; } = new();
    public AppSettings Settings => Store.Settings;
    public MouseEngine Engine { get; } = new();
    public ScreenTopology Topology { get; private set; } = new([]);
    public TrayHost Tray { get; private set; } = null!;
    public Indicator Indicator { get; } = new();

    /// <summary>"Start with Windows" as it actually is in the system (Task Manager can change it behind our back).</summary>
    public StartupState StartupState { get; private set; }

    public StartupMode Startup => StartupState.Mode;

    /// <summary>
    /// Raised on the UI thread whenever anything the UI shows may have changed: settings (from any source: tray,
    /// shortcut, settings window), axis lock, shortcut availability, startup registration, related Windows settings.
    /// </summary>
    public event Action? StateChanged;

    /// <summary>For parts of the app with state of their own (like <see cref="Updates"/>) to announce a change.</summary>
    public void NotifyStateChanged() => StateChanged?.Invoke();

    public Updates Updates { get; private set; } = null!;

    /// <summary>Raised on the UI thread when the monitor layout or scaling changes.</summary>
    public event Action? TopologyChanged;

    private SettingsWindow? _settingsWindow;

    public App(CommandLine options)
    {
        Options = options;
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            ReportError(e.Exception);
            e.Handled = true; // a background utility shouldn't quit over a UI glitch
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;

        if (Options.Trace)
        {
            Directory.CreateDirectory(SettingsStore.Folder);
            TraceLog.Writer = new StreamWriter(Path.Combine(SettingsStore.Folder, "trace.log"), append: false) { AutoFlush = true };
        }

        Store.Load();

        Topology = ScreenTopology.Capture();
        Engine.UpdateTopology(Topology);
        UpdateEngine();

        Tray = new TrayHost(this);
        Engine.TopologySuspect = Tray.PostTopologyRefresh;
        Engine.Start();
        Tray.RegisterHotkeys(Settings.Shortcuts);
        Tray.Refresh();

        _ = RefreshStartupAsync();

        Updates = new Updates(this);
        Updates.Start();

        if (Store.LoadIssues is { } issues)
        {
            // Shown whatever the popup setting says: the user should know some of their settings were reset.
            Indicator.Show("\uE7BA", issues.WholeFile ? "Your settings file couldn't be read" : "Some settings weren't valid",
                "Click to see what was changed", IndicatorTone.Warning, ShowSettings);
        }

        if (Store.IsFirstRun || Options.OpenSettings)
        {
            Store.Save();
            ShowSettings();
        }
        else if (!Options.Background && Store.LoadIssues == null)
        {
            // Started by hand and nothing else appears, so say where it went.
            Indicator.Show(HotkeyAction.ToggleEnabled.Glyph(),
                StartupManager.IsElevated ? "Cursed Cursor is running as administrator" : "Cursed Cursor is running",
                "Right-click its icon in the taskbar corner for options", Settings.Enabled ? IndicatorTone.On : IndicatorTone.Off,
                ShowSettings);
        }
    }

    // ------------------------------------------------------------------ settings

    /// <summary>Push the current settings everywhere and save them.</summary>
    public void ApplySettings(bool reregisterHotkeys = false)
    {
        Settings.Normalize();
        UpdateEngine();
        if (reregisterHotkeys) Tray.RegisterHotkeys(Settings.Shortcuts);
        Tray.Refresh();
        Store.Save();
        StateChanged?.Invoke();
    }

    public void ResetSettings()
    {
        Store.Reset();
        ApplySettings(reregisterHotkeys: true);
    }

    /// <summary>
    /// Handles a toggle from a shortcut, the tray menu or a tray icon click.
    /// "Enabled" is the master switch: while it's off nothing works, but every feature keeps its own state and can
    /// still be changed; nothing turns the master switch back on by itself.
    /// </summary>
    public void Toggle(HotkeyAction action, bool fromHotkey)
    {
        var s = Settings;
        switch (action)
        {
            case HotkeyAction.ToggleEnabled:
                s.Enabled = !s.Enabled;
                ApplySettings();
                if (fromHotkey) Notify(action, "Cursed Cursor", s.Enabled ? "On" : "Off", s.Enabled);
                break;
            case HotkeyAction.ToggleHorizontal:
                s.WrapHorizontal = !s.WrapHorizontal;
                ApplySettings();
                if (fromHotkey) NotifyFeature(action, "Horizontal wrap", s.WrapHorizontal);
                break;
            case HotkeyAction.ToggleVertical:
                s.WrapVertical = !s.WrapVertical;
                ApplySettings();
                if (fromHotkey) NotifyFeature(action, "Vertical wrap", s.WrapVertical);
                break;
            case HotkeyAction.ToggleAxisLock:
                SetAxisLock(!s.AxisLock, notify: fromHotkey);
                break;
            case HotkeyAction.OpenSettings:
                ShowSettings();
                break;
        }
    }

    public void SetAxisLock(bool on, bool notify)
    {
        Settings.AxisLock = on;
        ApplySettings();
        if (notify) NotifyFeature(HotkeyAction.ToggleAxisLock, "Axis lock", on);
    }

    /// <summary>A feature switched on while the master switch is off is shown as paused.</summary>
    private void NotifyFeature(HotkeyAction action, string title, bool on)
        => Notify(action, title, !on ? "Off" : Settings.Enabled ? "On" : "On, but paused while Cursed Cursor is off", on && Settings.Enabled);

    /// <summary>Feedback for a shortcut, which otherwise changes things with nothing visible happening.</summary>
    private void Notify(HotkeyAction action, string title, string state, bool on)
    {
        if (Settings.ShowIndicator) Indicator.Show(action.Glyph(), title, state, on ? IndicatorTone.On : IndicatorTone.Off);
    }

    // ------------------------------------------------------------------ startup registration

    public async Task<string?> SetStartupAsync(StartupMode mode)
    {
        var error = await StartupManager.ApplyAsync(mode);
        await RefreshStartupAsync();
        return error;
    }

    private async Task RefreshStartupAsync()
    {
        var state = await Task.Run(StartupManager.DetectAndRepair);
        if (state == StartupState) return;
        StartupState = state;
        StateChanged?.Invoke();
    }

    // ------------------------------------------------------------------ shortcuts

    /// <summary>Stop listening for our own shortcuts (while the user records a new one).</summary>
    public void SuspendHotkeys() => Tray.UnregisterHotkeys();

    public void ResumeHotkeys() => Tray.RegisterHotkeys(Settings.Shortcuts);

    public void SetShortcut(HotkeyAction action, Shortcut shortcut)
    {
        Settings.Shortcuts.Set(action, shortcut);
        ApplySettings(reregisterHotkeys: true);
    }

    // ------------------------------------------------------------------ system changes

    public void RefreshTopology()
    {
        var fresh = ScreenTopology.Capture();
        if (fresh.SameLayoutAs(Topology)) return;
        Topology = fresh;
        Engine.UpdateTopology(fresh);
        Tray.ReloadIcons(); // the taskbar's scaling may have changed
        TopologyChanged?.Invoke();
    }

    /// <summary>Every few seconds: catches changes Windows doesn't announce.</summary>
    public void OnPoll()
    {
        RefreshTopology();
        if (Tray.RetryUnavailableHotkeys()) StateChanged?.Invoke();
    }

    public void OnSystemSettingsChanged()
    {
        UpdateEngine();
        StateChanged?.Invoke();
    }

    /// <summary>The settings window came to the front: re-read things that other apps may have changed.</summary>
    public void OnSettingsWindowActivated()
    {
        OnPoll();
        UpdateEngine();
        _ = RefreshStartupAsync();
    }

    /// <summary>Windows 11's "Ease cursor movement between displays" (on by default).</summary>
    public static bool WindowsEasesDeadZones()
    {
        if (Environment.OSVersion.Version.Build < 22000) return false;
        using var key = Registry.CurrentUser.OpenSubKey(@"Control Panel\Cursors");
        return key?.GetValue("CursorDeadzoneJumpingSetting") is not int v || v != 0;
    }

    public bool CrossesDeadZones => Settings.DeadZones switch
    {
        DeadZoneMode.CrossToNeighbor => true,
        DeadZoneMode.Wrap => false,
        _ => WindowsEasesDeadZones(),
    };

    /// <summary>Hands the engine a fresh snapshot of the settings (and of the Windows setting they may depend on).</summary>
    private void UpdateEngine() => Engine.UpdateConfig(EngineConfig.From(Settings, CrossesDeadZones));

    // ------------------------------------------------------------------ windows / lifetime

    /// <summary>Opens the settings, or brings them to the front.</summary>
    public void ShowSettings() => ShowSettings(null);

    /// <summary>Opens the settings, or brings them to the front, on this page.</summary>
    public void ShowSettings(SettingsPage? page)
    {
        if (_settingsWindow == null)
        {
            _settingsWindow = new SettingsWindow();
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        }
        if (page is { } p) _settingsWindow.ShowPage(p);
        _settingsWindow.BringToFront();
    }

    public void RestartElevated()
    {
        // Pick up where the user was: the settings window comes back only if it was open (e.g. its button was used).
        if (StartupManager.RestartElevated(openSettings: _settingsWindow != null, trace: Options.Trace)) Shutdown();
    }

    public void Shutdown()
    {
        _settingsWindow?.Close();
        Engine.Dispose();
        Tray.Dispose();
        Exit();
    }

    public static void ReportError(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(SettingsStore.Folder);
            var log = Path.Combine(SettingsStore.Folder, "errors.log");
            // An error that keeps happening must not fill the disk over months: past 1 MB, the log starts over,
            // keeping the previous one.
            if (new FileInfo(log) is { Exists: true, Length: > 1024 * 1024 }) File.Move(log, log + ".old", overwrite: true);
            File.AppendAllText(log, $"[{DateTime.Now:u}] {ex}\n\n");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        Debug.WriteLine(ex);
    }
}
