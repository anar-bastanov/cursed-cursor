using CursedCursor.Native;

namespace CursedCursor.Engine;

/// <summary>
/// Answers "is a fullscreen app / excluded app in front?" for the hook thread. Only consulted when the cursor is
/// actually about to wrap, and cached briefly, so it costs nothing during normal movement.
/// </summary>
internal sealed unsafe class ForegroundInspector
{
    private const long CacheMs = 250;

    private long _stamp = -CacheMs; // so the first call refreshes (TickCount64 starts at 0; MinValue would overflow)
    private nint _hwnd;
    private bool _fullscreen;

    private nint _exeHwnd;
    private readonly char[] _exeName = new char[260];
    private int _exeLen;

    public bool IsFullscreen()
    {
        Refresh();
        return _fullscreen;
    }

    public bool IsExcluded(string[] excluded)
    {
        if (excluded.Length == 0) return false;
        Refresh();
        if (_exeLen == 0) return false;
        var name = new ReadOnlySpan<char>(_exeName, 0, _exeLen);
        foreach (var e in excluded)
            if (name.Equals(e, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private void Refresh()
    {
        long now = Environment.TickCount64;
        if (now - _stamp < CacheMs) return;
        _stamp = now;

        _hwnd = Win32.GetForegroundWindow();
        if (_hwnd != _exeHwnd)
        {
            _exeHwnd = _hwnd;
            _exeLen = 0;
            if (_hwnd != 0) ReadExeName(_hwnd);
        }

        _fullscreen = !IsWindowsOverlay() && DetectFullscreen(_hwnd);
        TraceLog.Write($"foreground {_hwnd:X} ({new string(_exeName, 0, _exeLen)}): fullscreen={_fullscreen}");
    }

    /// <summary>
    /// Windows' own screens that cover the monitor without being a fullscreen app: the desktop, the taskbar,
    /// Alt+Tab and Start (all explorer.exe), and the Snipping Tool's capture overlay.
    /// </summary>
    private bool IsWindowsOverlay()
    {
        var name = new ReadOnlySpan<char>(_exeName, 0, _exeLen);
        foreach (var overlay in WindowsOverlays)
            if (name.Equals(overlay, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private static readonly string[] WindowsOverlays = ["explorer.exe", "ScreenClippingHost.exe"];

    private static bool DetectFullscreen(nint hwnd)
    {
        // Exclusive-mode games and presentation mode, as reported by the shell.
        int state = 0;
        if (Win32.SHQueryUserNotificationState(&state) == 0 &&
            state is Win32.QUNS_RUNNING_D3D_FULL_SCREEN or Win32.QUNS_PRESENTATION_MODE)
            return true;

        if (hwnd == 0) return false;

        // Borderless fullscreen (browsers, video players, most modern games): the window covers its whole monitor.
        RECT r;
        if (Win32.GetWindowRect(hwnd, &r) == 0) return false;
        MONITORINFOEXW mi = default;
        mi.cbSize = (uint)sizeof(MONITORINFOEXW);
        if (Win32.GetMonitorInfoW(Win32.MonitorFromWindow(hwnd, Win32.MONITOR_DEFAULTTONEAREST), &mi) == 0) return false;
        var m = mi.rcMonitor;
        TraceLog.Write($"  window ({r.Left},{r.Top})-({r.Right},{r.Bottom}) monitor ({m.Left},{m.Top})-({m.Right},{m.Bottom}) zoomed={Win32.IsZoomed(hwnd)}");
        if (r.Left > m.Left || r.Top > m.Top || r.Right < m.Right || r.Bottom < m.Bottom) return false;

        // A regular maximized window can cover the monitor too (auto-hide taskbar). Those keep their title bar.
        bool maximized = Win32.IsZoomed(hwnd) != 0;
        bool hasCaption = ((uint)Win32.GetWindowLongPtrW(hwnd, Win32.GWL_STYLE) & Win32.WS_CAPTION) == Win32.WS_CAPTION;
        return !(maximized && hasCaption);
    }

    private void ReadExeName(nint hwnd)
    {
        uint pid = 0;
        Win32.GetWindowThreadProcessId(hwnd, &pid);
        if (pid == 0) return;
        nint h = Win32.OpenProcess(Win32.PROCESS_QUERY_LIMITED_INFORMATION, 0, pid);
        if (h == 0) return;
        try
        {
            char* buf = stackalloc char[1024];
            uint size = 1024;
            if (Win32.QueryFullProcessImageNameW(h, 0, buf, &size) == 0) return;
            var path = new ReadOnlySpan<char>(buf, (int)size);
            int slash = path.LastIndexOf('\\');
            var file = slash >= 0 ? path[(slash + 1)..] : path;
            if (file.Length > _exeName.Length) return;
            file.CopyTo(_exeName);
            _exeLen = file.Length;
        }
        finally
        {
            Win32.CloseHandle(h);
        }
    }
}
