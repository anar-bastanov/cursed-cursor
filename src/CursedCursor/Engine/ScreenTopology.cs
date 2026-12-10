using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CursedCursor.Native;

namespace CursedCursor.Engine;

public readonly record struct RectI(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;
}

public sealed record MonitorInfo(int Index, RectI Bounds, RectI WorkArea, int Dpi, bool IsPrimary)
{
    public int ScalePercent => (int)Math.Round(Dpi * 100.0 / 96.0);
}

/// <summary>Half-open interval [Start, End). Mutable: merging extends End in place.</summary>
public struct Span1D(int start, int end)
{
    public int Start = start, End = end;
}

/// <param name="CrossDeadZones">At a dead zone between displays of different sizes, step into the neighbor.</param>
public readonly record struct WrapOptions(bool Horizontal, bool Vertical, bool CrossDeadZones);

/// <summary>
/// Immutable snapshot of the monitor layout in physical pixels (the process is Per-Monitor-V2 DPI aware, so
/// monitor rects, hook coordinates and SetCursorPos all share this space regardless of scaling).
///
/// Wrap model: every row of pixels is a cyclic list of "segments" (runs of touching monitors). Leaving a
/// segment through its right edge enters the next segment on its left edge, and the last one loops back to
/// the first. Columns work the same way vertically. This handles offset / floating / stacked / L-shaped / U-shaped
/// layouts and keeps motion in a straight line.
///
/// All hot-path methods are allocation-free (they run inside the low-level mouse hook).
/// </summary>
public sealed class ScreenTopology
{
    public const int MaxMonitors = 32;

    private readonly RectI[] _rects;

    public IReadOnlyList<MonitorInfo> Monitors { get; }
    public RectI Virtual { get; }

    public ScreenTopology(IReadOnlyList<MonitorInfo> monitors)
    {
        Monitors = monitors;
        _rects = monitors.Select(m => m.Bounds).Take(MaxMonitors).ToArray();
        if (_rects.Length == 0)
        {
            Virtual = default;
            return;
        }
        Virtual = new RectI(_rects.Min(r => r.Left), _rects.Min(r => r.Top), _rects.Max(r => r.Right), _rects.Max(r => r.Bottom));
    }

    // ------------------------------------------------------------------ capture

    public static unsafe ScreenTopology Capture()
    {
#if DEBUG
        if (Fake() is { } fake) return fake;
#endif
        var list = new List<MonitorInfo>();
        var handle = GCHandle.Alloc(list);
        try
        {
            Win32.EnumDisplayMonitors(0, null, &EnumProc, GCHandle.ToIntPtr(handle));
        }
        finally
        {
            handle.Free();
        }

        // Stable order: primary first, then left-to-right, top-to-bottom (matches how people think about them).
        var ordered = list
            .OrderByDescending(m => m.IsPrimary)
            .ThenBy(m => m.Bounds.Left)
            .ThenBy(m => m.Bounds.Top)
            .Select((m, i) => m with { Index = i + 1 })
            .ToList();
        return new ScreenTopology(ordered);
    }

#if DEBUG
    /// <summary>
    /// Debug builds only: pretend to have the displays listed in the CURSEDCURSOR_FAKE_DISPLAYS environment variable,
    /// to try layouts you don't own. Each display is "left,top,width,height,scale%", separated by ";". The first one
    /// is the main display. Example: "0,0,1920,1080,100;-1920,-300,1920,1080,125;1920,-300,1920,1080,150".
    /// The cursor can't actually reach displays that don't exist, so this is for looking at the settings pages.
    /// </summary>
    private static ScreenTopology? Fake()
    {
        var spec = Environment.GetEnvironmentVariable("CURSEDCURSOR_FAKE_DISPLAYS");
        if (string.IsNullOrWhiteSpace(spec)) return null;
        var list = spec.Split(';', StringSplitOptions.RemoveEmptyEntries).Select((d, i) =>
        {
            var v = d.Split(',').Select(int.Parse).ToArray();
            var r = new RectI(v[0], v[1], v[0] + v[2], v[1] + v[3]);
            return new MonitorInfo(i + 1, r, r, v.Length > 4 ? v[4] * 96 / 100 : 96, i == 0);
        }).ToList();
        return new ScreenTopology(list);
    }
#endif

    [UnmanagedCallersOnly]
    private static unsafe int EnumProc(nint hMonitor, nint hdc, RECT* rect, nint data)
    {
        var list = (List<MonitorInfo>)GCHandle.FromIntPtr(data).Target!;
        MONITORINFOEXW mi = default;
        mi.cbSize = (uint)sizeof(MONITORINFOEXW);
        if (Win32.GetMonitorInfoW(hMonitor, &mi) == 0) return 1;

        uint dpiX = 96, dpiY = 96;
        if (Win32.GetDpiForMonitor(hMonitor, Win32.MDT_EFFECTIVE_DPI, &dpiX, &dpiY) != 0) dpiX = 96;

        var b = mi.rcMonitor;
        var w = mi.rcWork;
        if (b.Right <= b.Left || b.Bottom <= b.Top) return 1;

        list.Add(new MonitorInfo(
            0,
            new RectI(b.Left, b.Top, b.Right, b.Bottom),
            new RectI(w.Left, w.Top, w.Right, w.Bottom),
            (int)dpiX,
            (mi.dwFlags & Win32.MONITORINFOF_PRIMARY) != 0));
        return 1;
    }

    public bool SameLayoutAs(ScreenTopology other)
    {
        if (other.Monitors.Count != Monitors.Count) return false;
        for (int i = 0; i < Monitors.Count; i++)
        {
            var a = Monitors[i];
            var b = other.Monitors[i];
            if (a.Bounds != b.Bounds || a.WorkArea != b.WorkArea || a.Dpi != b.Dpi || a.IsPrimary != b.IsPrimary) return false;
        }
        return true;
    }

    // ------------------------------------------------------------------ queries

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public bool Contains(int x, int y)
    {
        var rects = _rects;
        for (int i = 0; i < rects.Length; i++)
            if (rects[i].Contains(x, y)) return true;
        return false;
    }

    public int MonitorAt(int x, int y)
    {
        var rects = _rects;
        for (int i = 0; i < rects.Length; i++)
            if (rects[i].Contains(x, y)) return i;
        return -1;
    }

    /// <summary>Merged horizontal runs of monitors at row <paramref name="y"/>, sorted left to right.</summary>
    public int RowSegments(int y, Span<Span1D> dest)
    {
        int n = 0;
        foreach (var r in _rects)
            if (y >= r.Top && y < r.Bottom) dest[n++] = new Span1D(r.Left, r.Right);
        return SortAndMerge(dest, n);
    }

    /// <summary>Merged vertical runs of monitors at column <paramref name="x"/>, sorted top to bottom.</summary>
    public int ColumnSegments(int x, Span<Span1D> dest)
    {
        int n = 0;
        foreach (var r in _rects)
            if (x >= r.Left && x < r.Right) dest[n++] = new Span1D(r.Top, r.Bottom);
        return SortAndMerge(dest, n);
    }

    private static int SortAndMerge(Span<Span1D> s, int n)
    {
        // insertion sort: n is tiny
        for (int i = 1; i < n; i++)
        {
            var v = s[i];
            int j = i - 1;
            while (j >= 0 && s[j].Start > v.Start) { s[j + 1] = s[j]; j--; }
            s[j + 1] = v;
        }
        if (n == 0) return 0;
        int m = 0;
        for (int i = 1; i < n; i++)
        {
            if (s[i].Start <= s[m].End) s[m].End = Math.Max(s[m].End, s[i].End); // touching or overlapping
            else s[++m] = s[i];
        }
        return m + 1;
    }

    private static int IndexOf(ReadOnlySpan<Span1D> s, int n, int v)
    {
        for (int i = 0; i < n; i++)
            if (v >= s[i].Start && v < s[i].End) return i;
        return -1;
    }

    /// <summary>Nearest point that lies on some monitor.</summary>
    public void ClampToUnion(ref int x, ref int y)
    {
        long best = long.MaxValue;
        int bx = x, by = y;
        foreach (var r in _rects)
        {
            int cx = Math.Clamp(x, r.Left, r.Right - 1);
            int cy = Math.Clamp(y, r.Top, r.Bottom - 1);
            long dx = cx - x, dy = cy - y;
            long d = dx * dx + dy * dy;
            if (d < best) { best = d; bx = cx; by = cy; }
        }
        x = bx;
        y = by;
    }

    // ------------------------------------------------------------------ the wrap

    /// <summary>
    /// The cursor is at (<paramref name="x0"/>, <paramref name="y0"/>) and Windows wants to move it to
    /// (<paramref name="x1"/>, <paramref name="y1"/>), which is off every monitor (it would be clipped).
    /// Computes where it should go instead. Returns false when we don't need to intervene and Windows' own
    /// behavior (clip at the edge / cross into a neighbor) is what should happen.
    /// </summary>
    public bool Resolve(int x0, int y0, int x1, int y1, in WrapOptions o, out int rx, out int ry)
    {
        rx = x1;
        ry = y1;
        if (_rects.Length == 0 || Contains(x1, y1) || MonitorAt(x0, y0) < 0) return false;

        Span<Span1D> segs = stackalloc Span1D[MaxMonitors];
        bool acted = false;
        int nx = x1, ny = y1;

        // ---- horizontal: travel along row y0 ----
        int n = RowSegments(y0, segs);
        int si = IndexOf(segs, n, x0);
        if (si >= 0)
        {
            var s = segs[si];
            int dir = x1 >= s.End ? 1 : x1 < s.Start ? -1 : 0;
            if (dir != 0)
            {
                int over = dir > 0 ? x1 - (s.End - 1) : s.Start - x1; // pixels past the last valid one (>= 1)
                int edgeX = dir > 0 ? s.End - 1 : s.Start;
                if (o.CrossDeadZones && TryNeighborH(MonitorAt(edgeX, y0), dir, y0, out var nb))
                {
                    nx = dir > 0 ? Math.Min(nb.Left + over - 1, nb.Right - 1) : Math.Max(nb.Right - over, nb.Left);
                    ny = Math.Clamp(ny, nb.Top, nb.Bottom - 1);
                    acted |= o.Horizontal;
                }
                else if (o.Horizontal)
                {
                    var t = segs[(si + dir + n) % n];
                    nx = dir > 0 ? Math.Min(t.Start + over - 1, t.End - 1) : Math.Max(t.End - over, t.Start);
                    acted = true;
                }
                else
                {
                    nx = edgeX; // behave like Windows: stop at the edge
                }
            }
        }

        // ---- vertical: travel along column x0 ----
        n = ColumnSegments(x0, segs);
        si = IndexOf(segs, n, y0);
        if (si >= 0)
        {
            var s = segs[si];
            int dir = y1 >= s.End ? 1 : y1 < s.Start ? -1 : 0;
            if (dir != 0)
            {
                int over = dir > 0 ? y1 - (s.End - 1) : s.Start - y1;
                int edgeY = dir > 0 ? s.End - 1 : s.Start;
                if (o.CrossDeadZones && TryNeighborV(MonitorAt(x0, edgeY), dir, x0, out var nb))
                {
                    ny = dir > 0 ? Math.Min(nb.Top + over - 1, nb.Bottom - 1) : Math.Max(nb.Bottom - over, nb.Top);
                    nx = Math.Clamp(nx, nb.Left, nb.Right - 1);
                    acted |= o.Vertical;
                }
                else if (o.Vertical)
                {
                    var t = segs[(si + dir + n) % n];
                    ny = dir > 0 ? Math.Min(t.Start + over - 1, t.End - 1) : Math.Max(t.End - over, t.Start);
                    acted = true;
                }
                else
                {
                    ny = edgeY;
                }
            }
        }

        if (!acted) return false;

        // Diagonal moves near inner corners of irregular layouts can combine into a point that's on no monitor.
        if (!Contains(nx, ny)) ClampToUnion(ref nx, ref ny);
        rx = nx;
        ry = ny;
        return true;
    }

    /// <summary>
    /// What Windows does by itself, with "Ease cursor movement between displays" on, when the cursor is pushed from
    /// edge pixel (<paramref name="x"/>, <paramref name="y"/>) one step along (<paramref name="dx"/>,
    /// <paramref name="dy"/>) into a dead zone: it steps into the display beside this one, at the nearest point.
    /// False when there's no such display (an outer edge, where Windows stops the cursor).
    /// </summary>
    public bool StepIntoNeighbor(int x, int y, int dx, int dy, out int rx, out int ry)
    {
        rx = x;
        ry = y;
        int mi = MonitorAt(x, y);
        if (mi < 0 || Contains(x + dx, y + dy)) return false;
        if (dx != 0)
        {
            if (!TryNeighborH(mi, dx, y, out var nb)) return false;
            rx = dx > 0 ? nb.Left : nb.Right - 1;
            ry = Math.Clamp(y, nb.Top, nb.Bottom - 1);
        }
        else
        {
            if (!TryNeighborV(mi, dy, x, out var nb)) return false;
            ry = dy > 0 ? nb.Top : nb.Bottom - 1;
            rx = Math.Clamp(x, nb.Left, nb.Right - 1);
        }
        return true;
    }

    /// <summary>
    /// A monitor that touches monitor <paramref name="mi"/>'s left/right side (and shares part of that side)
    /// but doesn't cover row <paramref name="y"/> — i.e. we're at a "dead zone" between differently sized displays.
    /// </summary>
    private bool TryNeighborH(int mi, int dir, int y, out RectI result)
    {
        result = default;
        if (mi < 0) return false;
        var m = _rects[mi];
        long bestDist = long.MaxValue;
        foreach (var r in _rects)
        {
            bool touches = dir > 0 ? r.Left == m.Right : r.Right == m.Left;
            if (!touches || r.Top >= m.Bottom || r.Bottom <= m.Top) continue;
            long dist = y < r.Top ? r.Top - y : y - (r.Bottom - 1);
            if (dist < bestDist) { bestDist = dist; result = r; }
        }
        return bestDist != long.MaxValue;
    }

    private bool TryNeighborV(int mi, int dir, int x, out RectI result)
    {
        result = default;
        if (mi < 0) return false;
        var m = _rects[mi];
        long bestDist = long.MaxValue;
        foreach (var r in _rects)
        {
            bool touches = dir > 0 ? r.Top == m.Bottom : r.Bottom == m.Top;
            if (!touches || r.Left >= m.Right || r.Right <= m.Left) continue;
            long dist = x < r.Left ? r.Left - x : x - (r.Right - 1);
            if (dist < bestDist) { bestDist = dist; result = r; }
        }
        return bestDist != long.MaxValue;
    }
}
