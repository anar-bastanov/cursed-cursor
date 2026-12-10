using System.Runtime.InteropServices;
using CursedCursor.Core;
using CursedCursor.Native;

namespace CursedCursor.Engine;

/// <summary>
/// Owns the low-level mouse hook. Runs on a dedicated high-priority thread with its own message loop so UI work
/// never delays mouse input. The hook callback is allocation-free and only does real work when the cursor is about
/// to leave the desktop (or axis lock is active); otherwise it's a handful of comparisons.
///
/// Why a hook instead of polling: zero CPU while the mouse is idle, and the hook sees where Windows *wants* to
/// move the cursor before it is clipped to the screen, so the overshoot carries over to the other side exactly
/// (no magic 2px offset, no edge ping-pong).
///
/// When the cursor has to go somewhere else (wrap, axis lock), the original move is swallowed and replaced with a
/// real input event (SendInput) to the corrected position. Unlike SetCursorPos, that reaches every app the way the
/// mouse itself does, including apps that read pointer or raw input, so dragging keeps working.
/// </summary>
public sealed unsafe class MouseEngine : IDisposable
{
    private const uint WM_APP_REHOOK = Win32.WM_APP + 1;

    /// <summary>Marks our own injected moves so the hook lets them through instead of processing them again.</summary>
    private const nuint InjectedTag = 0x43_43_55_52; // "CCUR"

    private static MouseEngine? s_instance;

    private volatile EngineConfig _config = new();
    private volatile ScreenTopology _topology = new([]);

    private Thread? _thread;
    private uint _threadId;
    private nint _hook;
    private readonly ManualResetEventSlim _started = new();

    private readonly ForegroundInspector _foreground = new();
    private long _lastRefreshRequest;

    // ---- axis lock state (hook thread only) ----
    private bool _lockActive;
    private bool _lockDecided;
    private double _anchorX, _anchorY;
    private int _dirX, _dirY;          // (1,0) (0,1) (1,1) (1,-1)
    private double _t;                 // distance travelled along the locked direction
    private int _accX, _accY;          // movement collected before the direction is decided
    private long _lastLockMove;

    /// <summary>Invoked on the hook thread when the layout looks stale (cursor is somewhere we don't know about).</summary>
    public Action? TopologySuspect { get; set; }

    public void Start()
    {
        if (_thread != null) return;
        s_instance = this;
        _thread = new Thread(ThreadMain) { IsBackground = true, Name = "Cursed Cursor mouse hook" };
        _thread.Start();
        _started.Wait(TimeSpan.FromSeconds(5));
    }

    public void UpdateConfig(EngineConfig config) => _config = config;

    public void UpdateTopology(ScreenTopology topology) => _topology = topology;

    /// <summary>Re-installs the hook. Windows can silently drop low-level hooks (e.g. after sleep or a long stall).</summary>
    public void Rehook()
    {
        if (_threadId != 0) Win32.PostThreadMessageW(_threadId, WM_APP_REHOOK, 0, 0);
    }

    public void Dispose()
    {
        if (_threadId != 0) Win32.PostThreadMessageW(_threadId, Win32.WM_QUIT, 0, 0);
        _thread?.Join(1000);
        _thread = null;
        s_instance = null;
    }

    // ------------------------------------------------------------------ thread

    private void ThreadMain()
    {
        Win32.SetThreadPriority(Win32.GetCurrentThread(), Win32.THREAD_PRIORITY_HIGHEST);
        _threadId = Win32.GetCurrentThreadId();

        MSG msg;
        Win32.PostThreadMessageW(_threadId, Win32.WM_NULL, 0, 0); // force message queue creation before signalling
        Install();
        _started.Set();

        while (Win32.GetMessageW(&msg, 0, 0, 0) > 0)
        {
            if (msg.hwnd == 0 && msg.message == WM_APP_REHOOK)
            {
                Uninstall();
                Install();
                continue;
            }
            Win32.TranslateMessage(&msg);
            Win32.DispatchMessageW(&msg);
        }
        Uninstall();
    }

    private void Install()
    {
        if (_hook != 0) return;
        _hook = Win32.SetWindowsHookExW(Win32.WH_MOUSE_LL, &HookProc, Win32.GetModuleHandleW(null), 0);
    }

    private void Uninstall()
    {
        if (_hook == 0) return;
        Win32.UnhookWindowsHookEx(_hook);
        _hook = 0;
    }

    [UnmanagedCallersOnly]
    private static nint HookProc(int nCode, nint wParam, nint lParam)
    {
        if (nCode >= 0 && wParam == Win32.WM_MOUSEMOVE)
        {
            var self = s_instance;
            if (self != null)
            {
                try
                {
                    var info = (MSLLHOOKSTRUCT*)lParam;
                    if (info->dwExtraInfo != InjectedTag && self.OnMove(info->pt.X, info->pt.Y))
                        return 1; // swallowed: replaced by our own move
                }
                catch
                {
                    // never let an exception escape into the OS input pipeline
                }
            }
        }
        return Win32.CallNextHookEx(0, nCode, wParam, lParam);
    }

    // ------------------------------------------------------------------ per event

    /// <returns>true if the event was handled (cursor placed by us) and must be swallowed.</returns>
    private bool OnMove(int x, int y)
    {
        var cfg = _config;
        if (!cfg.Enabled)
        {
            _lockActive = false;
            return false;
        }

        var topo = _topology;
        // Axis lock: its switch must be on, its hold key (if set) must allow it, and no exception may apply.
        bool lockWanted = cfg.AxisLock && EngineConfig.HoldAllows(cfg.AxisLockHoldKey, cfg.AxisLockHoldMode) &&
                          !IsPausedHere(cfg, out _);
        if (lockWanted) return OnMoveLocked(x, y, cfg, topo);
        _lockActive = false;

        // Fast path: the target is on a monitor, nothing to do. This is ~every event.
        if (topo.Contains(x, y)) return false;

        POINT cur;
        if (Win32.GetCursorPos(&cur) == 0) return false;
        if (cur.X == x && cur.Y == y) return false;
        if (!topo.Contains(cur.X, cur.Y))
        {
            TraceLog.Write($"cursor ({cur.X},{cur.Y}) is on no known monitor, refreshing layout");
            RequestTopologyRefresh();
            return false;
        }
        if (IsWrapSuspended(cfg, topo, out var reason))
        {
            TraceLog.Write($"({cur.X},{cur.Y}) -> ({x},{y}) suspended: {reason}");
            return false;
        }

        if (!topo.Resolve(cur.X, cur.Y, x, y, cfg.Wrap, out int nx, out int ny))
        {
            TraceLog.Write($"({cur.X},{cur.Y}) -> ({x},{y}) left to Windows");
            return false;
        }

        TraceLog.Write($"({cur.X},{cur.Y}) -> ({x},{y}) wrapped to ({nx},{ny})");
        MoveCursor(nx, ny, topo);
        return true;
    }

    private bool IsWrapSuspended(EngineConfig cfg, ScreenTopology topo, out string reason)
    {
        reason = "";
        if (!cfg.WrapHorizontal && !cfg.WrapVertical) { reason = "both directions off"; return true; }
        if (!EngineConfig.HoldAllows(cfg.WrapHoldKey, cfg.WrapHoldMode)) { reason = "hold key"; return true; }

        // Dragging = left, right or middle button held. Side buttons are clicked (back/forward), not held to drag,
        // and are commonly used as hold keys, so they don't count.
        if (cfg.PauseWhileDragging &&
            (Win32.IsDown(Win32.VK_LBUTTON) || Win32.IsDown(Win32.VK_RBUTTON) || Win32.IsDown(Win32.VK_MBUTTON)))
        {
            reason = "dragging";
            return true;
        }

        // Windows is moving or resizing a window. Wrapping would break Snap (dragging a window to a side edge) and
        // flip a window being stretched to the edge. (Windows also confines the cursor to the work area meanwhile,
        // so the check below used to catch this by accident: not with an auto-hiding taskbar.)
        GUITHREADINFO gui = default;
        gui.cbSize = (uint)sizeof(GUITHREADINFO);
        if (Win32.GetGUIThreadInfo(0, &gui) != 0 && (gui.flags & Win32.GUI_INMOVESIZE) != 0)
        {
            reason = "moving or resizing a window";
            return true;
        }

        // Some app confined the cursor (games, drag operations...). Respect it.
        RECT clip;
        if (Win32.GetClipCursor(&clip) != 0)
        {
            var v = topo.Virtual;
            if (clip.Left > v.Left || clip.Top > v.Top || clip.Right < v.Right || clip.Bottom < v.Bottom)
            {
                reason = "cursor confined by an app";
                return true;
            }
        }

        return IsPausedHere(cfg, out reason);
    }

    /// <summary>The exceptions, which pause both wrapping and axis lock: hidden cursor, fullscreen app, excluded app.</summary>
    private bool IsPausedHere(EngineConfig cfg, out string reason)
    {
        reason = "";
        if (cfg.PauseWhenCursorHidden)
        {
            CURSORINFO ci = default;
            ci.cbSize = (uint)sizeof(CURSORINFO);
            if (Win32.GetCursorInfo(&ci) != 0 && (ci.flags & Win32.CURSOR_SHOWING) == 0) { reason = "cursor hidden"; return true; }
        }
        if (cfg.PauseInFullscreen && _foreground.IsFullscreen()) { reason = "fullscreen app"; return true; }
        if (_foreground.IsExcluded(cfg.ExcludedApps)) { reason = "excluded app"; return true; }
        return false;
    }
    private void RequestTopologyRefresh()
    {
        long now = Environment.TickCount64;
        if (now - _lastRefreshRequest < 500) return;
        _lastRefreshRequest = now;
        TopologySuspect?.Invoke();
    }

    /// <summary>
    /// Moves the cursor by injecting an absolute mouse move, tagged so our hook ignores it. Falls back to
    /// SetCursorPos if Windows refuses the injection (e.g. a secure desktop is active).
    /// </summary>
    private static void MoveCursor(int x, int y, ScreenTopology topo)
    {
        var v = topo.Virtual;
        INPUT input = default;
        input.type = Win32.INPUT_MOUSE;
        input.mi.dx = ToAbsolute(x - v.Left, v.Width);
        input.mi.dy = ToAbsolute(y - v.Top, v.Height);
        input.mi.dwFlags = Win32.MOUSEEVENTF_MOVE | Win32.MOUSEEVENTF_ABSOLUTE | Win32.MOUSEEVENTF_VIRTUALDESK;
        input.mi.dwExtraInfo = InjectedTag;
        if (Win32.SendInput(1, &input, sizeof(INPUT)) != 1) Win32.SetCursorPos(x, y);
    }

    /// <summary>
    /// Absolute input uses 0..65535 across the desktop. This picks the value that lands exactly on the pixel
    /// (the smallest one mapping to it, plus one step of margin); exact for desktops up to 32768 pixels.
    /// </summary>
    private static int ToAbsolute(int offset, int size) => (int)((offset * 65536L + size - 1) / size) + 1;

    // ------------------------------------------------------------------ axis lock

    private bool OnMoveLocked(int x, int y, EngineConfig cfg, ScreenTopology topo)
    {
        POINT cur;
        if (Win32.GetCursorPos(&cur) == 0) return false;
        int dx = x - cur.X, dy = y - cur.Y;
        if (dx == 0 && dy == 0) return false;

        long now = Environment.TickCount64;
        bool repick = now - _lastLockMove > cfg.AxisLockRepickMs;
        if (!_lockActive || repick) StartLock(cur);
        _lockActive = true;
        _lastLockMove = now;

        if (!_lockDecided)
        {
            _accX += dx;
            _accY += dy;
            if ((long)_accX * _accX + (long)_accY * _accY < (long)cfg.AxisLockThreshold * cfg.AxisLockThreshold)
                return true; // hold still until we know which way the user is going
            DecideDirection(cfg.AxisLockDiagonals);
            dx = _accX;
            dy = _accY;
        }

        // Advance along the locked direction. For diagonals one unit of t = one pixel on both axes.
        _t += _dirX != 0 && _dirY != 0 ? (dx * _dirX + dy * _dirY) / 2.0 : dx * _dirX + dy * _dirY;
        int tx = (int)Math.Round(_anchorX + _dirX * _t);
        int ty = (int)Math.Round(_anchorY + _dirY * _t);

        if (!topo.Contains(tx, ty))
        {
            if (topo.Contains(cur.X, cur.Y) && !IsWrapSuspended(cfg, topo, out _) &&
                topo.Resolve(cur.X, cur.Y, tx, ty, cfg.Wrap, out int nx, out int ny))
            {
                // keep the line going on the other side
                _anchorX += nx - tx;
                _anchorY += ny - ty;
                tx = nx;
                ty = ny;
            }
            else
            {
                topo.ClampToUnion(ref tx, ref ty);
                _anchorX = tx;
                _anchorY = ty;
                _t = 0;
            }
        }

        TraceLog.Write($"lock: cur ({cur.X},{cur.Y}) event ({x},{y}) dir ({_dirX},{_dirY}) anchor ({_anchorX},{_anchorY}) t {_t:F1} -> ({tx},{ty})");
        if (tx != cur.X || ty != cur.Y) MoveCursor(tx, ty, topo);
        return true;
    }

    private void StartLock(POINT at)
    {
        _lockDecided = false;
        _anchorX = at.X;
        _anchorY = at.Y;
        _t = 0;
        _accX = _accY = 0;
    }

    private void DecideDirection(bool diagonals)
    {
        int ax = Math.Abs(_accX), ay = Math.Abs(_accY);
        // Within ±22.5° of a diagonal → diagonal (tan 22.5° ≈ 0.414)
        if (diagonals && Math.Min(ax, ay) > 0.414 * Math.Max(ax, ay))
        {
            _dirX = 1;
            _dirY = Math.Sign(_accX) == Math.Sign(_accY) ? 1 : -1;
        }
        else if (ax >= ay)
        {
            _dirX = 1;
            _dirY = 0;
        }
        else
        {
            _dirX = 0;
            _dirY = 1;
        }
        _lockDecided = true;
    }
}
