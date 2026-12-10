using CursedCursor.Core;

namespace CursedCursor.Engine;

/// <summary>Immutable snapshot of everything the hook thread needs. Swapped atomically on every settings change.</summary>
public sealed class EngineConfig
{
    public bool Enabled { get; init; }

    public bool WrapHorizontal { get; init; }
    public bool WrapVertical { get; init; }
    public Shortcut WrapHoldKey { get; init; }
    public HoldMode WrapHoldMode { get; init; }
    public bool PauseWhileDragging { get; init; }

    /// <summary>Which directions wrap, and whether to step into a neighboring display at dead zones.</summary>
    public WrapOptions Wrap { get; init; }

    public bool AxisLock { get; init; }
    public Shortcut AxisLockHoldKey { get; init; }
    public HoldMode AxisLockHoldMode { get; init; }
    public bool AxisLockDiagonals { get; init; }
    public int AxisLockThreshold { get; init; } = 6;
    public int AxisLockRepickMs { get; init; } = 300;

    public bool PauseInFullscreen { get; init; }
    public bool PauseWhenCursorHidden { get; init; }
    public string[] ExcludedApps { get; init; } = [];

    /// <param name="crossDeadZones">The "Between displays" setting, resolved against Windows' own setting.</param>
    public static EngineConfig From(AppSettings s, bool crossDeadZones) => new()
    {
        Enabled = s.Enabled,
        WrapHorizontal = s.WrapHorizontal,
        WrapVertical = s.WrapVertical,
        WrapHoldKey = s.Shortcuts.HoldWrap,
        WrapHoldMode = s.WrapHoldMode,
        PauseWhileDragging = s.WhileDragging == DragBehavior.PauseWrapping,
        Wrap = new WrapOptions(s.WrapHorizontal, s.WrapVertical, crossDeadZones),
        AxisLock = s.AxisLock,
        AxisLockHoldKey = s.Shortcuts.HoldAxisLock,
        AxisLockHoldMode = s.AxisLockHoldMode,
        AxisLockDiagonals = s.AxisLockDiagonals,
        AxisLockThreshold = s.AxisLockThreshold,
        AxisLockRepickMs = s.AxisLockRepickMs,
        PauseInFullscreen = s.PauseInFullscreen,
        PauseWhenCursorHidden = s.PauseWhenCursorHidden,
        ExcludedApps = s.ExcludedApps.ToArray(),
    };

    /// <summary>
    /// Whether a feature's hold key currently lets it work: always with no key set; otherwise only while held or
    /// only while not held, depending on the mode.
    /// </summary>
    public static bool HoldAllows(Shortcut key, HoldMode mode)
    {
        if (key.IsEmpty) return true;
        bool held = key.IsHeld();
        return mode == HoldMode.OnlyWhileHeld ? held : !held;
    }
}
