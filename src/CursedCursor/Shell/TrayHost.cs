using System.Diagnostics;
using System.Runtime.InteropServices;
using CursedCursor.Core;
using CursedCursor.Native;
using CursedCursor.UI;

namespace CursedCursor.Shell;

/// <summary>
/// A hidden top-level window on the UI thread. It owns the tray icon and the global hotkeys, and receives system
/// broadcasts (display, scaling, theme and settings changes, resume, unlock, Explorer restarts) and forwards them
/// to the app. It's a real top-level window rather than a message-only one, because message-only windows don't
/// receive broadcasts.
/// </summary>
public sealed unsafe class TrayHost : IDisposable
{
    public const string ClassName = "CursedCursor.TrayHost";
    public const string ShowSettingsMessageName = "CursedCursor.ShowSettings";

    private const uint WM_TRAY = Win32.WM_APP + 10;
    private const uint WM_APP_TOPOLOGY = Win32.WM_APP + 11;
    private const nuint TIMER_SETTLE = 1;
    private const nuint TIMER_POLL = 2;
    private const nuint TIMER_REHOOK = 3;
    private const nuint TIMER_FADE = 4;
    private const uint IconId = 1;
    private const int HotkeyProbeId = 0xBFFE;

    private static TrayHost? s_instance;

    private readonly App _app;
    private readonly TrayMenu _menu;
    private readonly uint _msgTaskbarCreated;
    private readonly uint _msgShowSettings;
    // The tray icon from on (first) to off (last), with the steps in between that make it fade, like the logo in
    // the settings. Windows only sometimes animates a tray icon change by itself (never for a shortcut), so we do.
    private readonly nint[] _icons = new nint[AppAssets.TrayIcons(default).Length];
    private IconColor _iconColor; // of the loaded icons
    private int _shownIcon = -1; // index into _icons; -1 until the icon is first shown
    // The fade under way: where it started, toward which icon, and when. Each timer tick shows the icon for the time
    // passed, not the next one, since timers tick only every 15.6 ms or so and late; it then lasts as long as the logo's.
    private int _fadeFrom, _fadeTo = -1;
    private long _fadeStart;
    private const uint FadeTickMs = 15;
    private ShortcutSettings? _shortcuts;
    private readonly HashSet<HotkeyAction> _registered = [];
    private readonly HashSet<HotkeyAction> _unavailable = [];

    public nint Hwnd { get; }

    /// <summary>Press shortcuts that are taken by another app. They're retried periodically.</summary>
    public IReadOnlySet<HotkeyAction> UnavailableHotkeys => _unavailable;

    public TrayHost(App app)
    {
        _app = app;
        _menu = new TrayMenu(app);
        s_instance = this;
        _msgTaskbarCreated = Win32.RegisterWindowMessageW("TaskbarCreated");
        _msgShowSettings = Win32.RegisterWindowMessageW(ShowSettingsMessageName);

        nint hInstance = Win32.GetModuleHandleW(null);
        fixed (char* cls = ClassName)
        {
            var wc = new WNDCLASSEXW
            {
                cbSize = (uint)sizeof(WNDCLASSEXW),
                lpfnWndProc = &WndProc,
                hInstance = hInstance,
                lpszClassName = cls,
            };
            Win32.RegisterClassExW(&wc);
        }

        Hwnd = Win32.CreateWindowExW(Win32.WS_EX_TOOLWINDOW, ClassName, "Cursed Cursor", Win32.WS_POPUP,
            0, 0, 0, 0, 0, 0, hInstance, 0);

        // When we run elevated, Windows would otherwise block these from Explorer and from a non-elevated second instance.
        Win32.ChangeWindowMessageFilterEx(Hwnd, _msgTaskbarCreated, Win32.MSGFLT_ALLOW, 0);
        Win32.ChangeWindowMessageFilterEx(Hwnd, _msgShowSettings, Win32.MSGFLT_ALLOW, 0);

        Win32.WTSRegisterSessionNotification(Hwnd, Win32.NOTIFY_FOR_THIS_SESSION);
        Win32.SetTimer(Hwnd, TIMER_POLL, 3000, 0);
        Win32.SetTimer(Hwnd, TIMER_REHOOK, 5 * 60 * 1000, 0);

        LoadIcons();
        AddIcon();
    }

    public void Dispose()
    {
        UnregisterHotkeys();
        RemoveIcon();
        Win32.WTSUnRegisterSessionNotification(Hwnd);
        Win32.DestroyWindow(Hwnd);
        foreach (var icon in _icons) if (icon != 0) Win32.DestroyIcon(icon);
        s_instance = null;
    }

    /// <summary>Thread-safe: asks the UI thread to re-scan monitors (used by the hook thread).</summary>
    public void PostTopologyRefresh() => Win32.PostMessageW(Hwnd, WM_APP_TOPOLOGY, 0, 0);

    // ------------------------------------------------------------------ tray icon

    /// <summary>
    /// Loads the icons in the chosen color at the taskbar's current scaling. Called again when displays or scaling
    /// change, and by Refresh when the color does.
    /// </summary>
    public void ReloadIcons()
    {
        LoadIcons();
        Refresh();
    }

    private void LoadIcons()
    {
        var old = (nint[])_icons.Clone();

        uint dpi = 96;
        nint taskbar = Win32.FindWindowW("Shell_TrayWnd", null);
        if (taskbar != 0) dpi = Win32.GetDpiForWindow(taskbar);
        if (dpi == 0) dpi = 96;
        int size = Win32.GetSystemMetricsForDpi(Win32.SM_CXSMICON, dpi);

        _iconColor = _app.Settings.IconColor;
        var files = AppAssets.TrayIcons(_iconColor);
        for (int i = 0; i < files.Length; i++)
            _icons[i] = Win32.LoadImageW(0, files[i], Win32.IMAGE_ICON, size, size, Win32.LR_LOADFROMFILE);

        // Destroy the old ones only after the tray has been given the new ones (see Refresh).
        foreach (var icon in old) if (icon != 0) Win32.DestroyIcon(icon);
    }

    private NOTIFYICONDATAW MakeData(uint flags) => new()
    {
        cbSize = (uint)sizeof(NOTIFYICONDATAW),
        hWnd = Hwnd,
        uID = IconId,
        uFlags = flags,
        uCallbackMessage = WM_TRAY,
    };

    private void AddIcon()
    {
        var d = MakeData(Win32.NIF_MESSAGE | Win32.NIF_ICON | Win32.NIF_TIP | Win32.NIF_SHOWTIP);
        FillState(ref d);
        Win32.Shell_NotifyIconW(Win32.NIM_ADD, &d);
        d.uVersion = Win32.NOTIFYICON_VERSION_4;
        Win32.Shell_NotifyIconW(Win32.NIM_SETVERSION, &d);
    }

    private void RemoveIcon()
    {
        // Always, not only if NIM_ADD said it worked: while Explorer is busy (at sign-in) it can time out and still
        // add the icon, which would then stay in the tray after we exit until the pointer passes over it.
        var d = MakeData(0);
        Win32.Shell_NotifyIconW(Win32.NIM_DELETE, &d);
    }

    private int TargetIcon => _app.Settings.Enabled ? 0 : _icons.Length - 1;

    /// <summary>Updates icon and tooltip to the current state. A switch between on and off fades.</summary>
    public void Refresh()
    {
        if (_app.Settings.IconColor != _iconColor) LoadIcons(); // the same steps in another color, so a fade carries on
        int target = TargetIcon;
        if (_shownIcon >= 0 && _shownIcon != target && Motion.Enabled)
        {
            // From wherever it is, so turning back midway reverses it. The icon itself changes in FadeStep.
            if (target != _fadeTo)
            {
                _fadeFrom = _shownIcon;
                _fadeTo = target;
                _fadeStart = Stopwatch.GetTimestamp();
                Win32.SetTimer(Hwnd, TIMER_FADE, FadeTickMs, 0);
            }
        }
        else
        {
            StopFade();
            _shownIcon = target;
        }
        Update(Win32.NIF_ICON);
    }

    private void FadeStep()
    {
        // The whole way from on to off takes Motion.FadeDuration; part of the way, that part of it.
        double steps = Stopwatch.GetElapsedTime(_fadeStart) / Motion.FadeDuration * (_icons.Length - 1);
        int distance = Math.Abs(_fadeTo - _fadeFrom);
        int icon = _fadeFrom + Math.Sign(_fadeTo - _fadeFrom) * Math.Min((int)Math.Round(steps), distance);
        if (icon == _fadeTo) StopFade();
        if (icon == _shownIcon) return;
        _shownIcon = icon;
        Update(Win32.NIF_ICON);
    }

    private void StopFade()
    {
        if (_fadeTo < 0) return;
        Win32.KillTimer(Hwnd, TIMER_FADE);
        _fadeTo = -1;
    }

    private void Update(uint flags)
    {
        var d = ModifyData(flags);
        if (Win32.Shell_NotifyIconW(Win32.NIM_MODIFY, &d) == 0) AddIcon();
    }

    /// <summary>
    /// For changing the icon: <paramref name="flags"/> plus the tooltip, every time. With NOTIFYICON_VERSION_4, a
    /// change without NIF_SHOWTIP turns the standard tooltip off, so the icon would show nothing on hover.
    /// </summary>
    private NOTIFYICONDATAW ModifyData(uint flags)
    {
        var d = MakeData(flags | Win32.NIF_TIP | Win32.NIF_SHOWTIP);
        FillState(ref d);
        return d;
    }

    private void FillState(ref NOTIFYICONDATAW d)
    {
        var s = _app.Settings;
        if (_shownIcon < 0) _shownIcon = TargetIcon;
        d.hIcon = _icons[_shownIcon];

        string state;
        if (!s.Enabled) state = "Off";
        else if (s.WrapHorizontal && s.WrapVertical) state = "Wrapping all edges";
        else if (s.WrapHorizontal) state = "Wrapping left and right";
        else if (s.WrapVertical) state = "Wrapping top and bottom";
        else state = "Wrapping is off";
        if (s.Enabled && s.AxisLock) state += "\nAxis lock on";

        string tip = $"Cursed Cursor\n{state}";
        fixed (char* p = d.szTip) Copy(tip, p, 128);
    }

    /// <summary>Copies text into one of the struct's fixed-size buffers, cut short if needed, and ends it.</summary>
    private static void Copy(string text, char* buffer, int size)
    {
        var span = new Span<char>(buffer, size);
        int len = Math.Min(text.Length, size - 1);
        text.AsSpan(0, len).CopyTo(span);
        span[len] = '\0';
    }

    private Action? _onNotificationClick;

    /// <summary>
    /// A Windows notification from the tray icon, which Windows shows like any other app's (Do not disturb holds it
    /// in the notification center). <paramref name="onClick"/> runs if it's clicked while the app runs. False if
    /// there's no tray icon to show it from (Explorer isn't running just now).
    /// </summary>
    public bool ShowNotification(string title, string text, Action onClick)
    {
        _onNotificationClick = onClick;
        var d = ModifyData(Win32.NIF_INFO);
        Copy(title, d.szInfoTitle, 64);
        Copy(text, d.szInfo, 256);
        // No icon flag: Windows shows the app's own. (NIIF_RESPECT_QUIET_TIME would drop it, without telling us,
        // during the first hour after a new Windows account first signs in.)
        if (Win32.Shell_NotifyIconW(Win32.NIM_MODIFY, &d) != 0) return true;
        AddIcon();
        return Win32.Shell_NotifyIconW(Win32.NIM_MODIFY, &d) != 0;
    }

    // ------------------------------------------------------------------ hotkeys

    /// <summary>(Re)registers all press shortcuts. Hold shortcuts are checked by the engine instead.</summary>
    public void RegisterHotkeys(ShortcutSettings shortcuts)
    {
        UnregisterHotkeys();
        _shortcuts = shortcuts;
        _unavailable.Clear();
        foreach (var a in HotkeyActions.All)
        {
            if (!a.IsHold() && !TryRegister(a)) _unavailable.Add(a);
        }
    }

    public void UnregisterHotkeys()
    {
        foreach (var a in _registered) Win32.UnregisterHotKey(Hwnd, (int)a + 1);
        _registered.Clear();
        _shortcuts = null;
    }

    /// <summary>Retries shortcuts that were taken: the other app may have released them.</summary>
    /// <returns>true if anything changed.</returns>
    public bool RetryUnavailableHotkeys()
    {
        if (_shortcuts == null || _unavailable.Count == 0) return false;
        int before = _unavailable.Count;
        _unavailable.RemoveWhere(TryRegister);
        return _unavailable.Count != before;
    }

    private bool TryRegister(HotkeyAction a)
    {
        var sc = _shortcuts!.Get(a);
        if (!sc.IsValidPress) return true; // nothing to register counts as fine
        if (!Register((int)a + 1, sc)) return false;
        _registered.Add(a);
        return true;
    }

    /// <summary>True if no other app holds this combination. Call while our own hotkeys are unregistered.</summary>
    public bool IsHotkeyAvailable(Shortcut sc)
    {
        if (!sc.IsValidPress) return true;
        if (!Register(HotkeyProbeId, sc)) return false;
        Win32.UnregisterHotKey(Hwnd, HotkeyProbeId);
        return true;
    }

    private bool Register(int id, Shortcut sc)
        => Win32.RegisterHotKey(Hwnd, id, (uint)(sc.Modifiers & Mods.AnySide) | Win32.MOD_NOREPEAT, (uint)sc.Key) != 0;

    // ------------------------------------------------------------------ window proc

    [UnmanagedCallersOnly]
    private static nint WndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        var self = s_instance;
        if (self != null && hwnd == self.Hwnd)
        {
            try
            {
                if (self.Handle(msg, wParam, lParam, out nint result)) return result;
            }
            catch (Exception ex)
            {
                App.ReportError(ex);
            }
        }
        return Win32.DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private bool Handle(uint msg, nint wParam, nint lParam, out nint result)
    {
        result = 0;

        if (msg == WM_TRAY)
        {
            switch ((uint)Win32.LoWord(lParam))
            {
                case Win32.NIN_SELECT:
                case Win32.NIN_KEYSELECT:
                    if (_app.Settings.TrayClick == TrayClickAction.OpenSettings) _app.ShowSettings();
                    else _app.Toggle(HotkeyAction.ToggleEnabled, fromHotkey: false);
                    break;
                case Win32.WM_CONTEXTMENU:
                    _menu.Show(Win32.LoWord(wParam), Win32.HiWord(wParam));
                    break;
                case Win32.NIN_BALLOONUSERCLICK:
                    _onNotificationClick?.Invoke();
                    break;
            }
            return true;
        }

        if (msg == _msgTaskbarCreated)
        {
            // Explorer restarted (or the taskbar moved to another DPI): the icon is gone, add it again.
            LoadIcons();
            AddIcon();
            return true;
        }

        if (msg == _msgShowSettings)
        {
            _app.ShowSettings();
            return true;
        }

        switch (msg)
        {
            case Win32.WM_HOTKEY:
            {
                int id = (int)wParam - 1;
                if (id >= 0 && id < HotkeyActions.All.Length) _app.Toggle((HotkeyAction)id, fromHotkey: true);
                return true;
            }

            case Win32.WM_DISPLAYCHANGE:
            case Win32.WM_DEVICECHANGE:
            case Win32.WM_DPICHANGED:
                OnDisplaysMayHaveChanged();
                return false;

            case Win32.WM_SETTINGCHANGE:
                OnDisplaysMayHaveChanged(); // work area, scaling
                _app.OnSystemSettingsChanged();
                return false;

            case WM_APP_TOPOLOGY:
                _app.RefreshTopology();
                return true;

            case Win32.WM_TIMER:
                switch ((nuint)wParam)
                {
                    case TIMER_SETTLE:
                        Win32.KillTimer(Hwnd, TIMER_SETTLE);
                        _app.RefreshTopology();
                        ReloadIcons();
                        break;
                    case TIMER_POLL:
                        _app.OnPoll();
                        break;
                    case TIMER_REHOOK:
                        _app.Engine.Rehook();
                        break;
                    case TIMER_FADE:
                        FadeStep();
                        break;
                }
                return true;

            case Win32.WM_POWERBROADCAST:
                if ((int)wParam is Win32.PBT_APMRESUMEAUTOMATIC or Win32.PBT_APMRESUMESUSPEND)
                {
                    _app.Engine.Rehook();
                    OnDisplaysMayHaveChanged();
                }
                result = 1;
                return true;

            case Win32.WM_WTSSESSION_CHANGE:
                if ((int)wParam is Win32.WTS_SESSION_UNLOCK or Win32.WTS_CONSOLE_CONNECT or Win32.WTS_REMOTE_CONNECT)
                {
                    _app.Engine.Rehook();
                    OnDisplaysMayHaveChanged();
                }
                return true;
        }
        return false;
    }

    private void OnDisplaysMayHaveChanged()
    {
        // Refresh right away so wrapping is never wrong for long, then again once the burst of changes settles.
        _app.RefreshTopology();
        Win32.SetTimer(Hwnd, TIMER_SETTLE, 400, 0);
    }
}
