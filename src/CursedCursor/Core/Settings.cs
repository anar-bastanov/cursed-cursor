using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CursedCursor.Core;

// Enums are stored by name so the settings file stays readable and survives reordering.
// Reading is done by SettingsReader, which checks every value; these converters are only used for writing.

[JsonConverter(typeof(JsonStringEnumConverter<DragBehavior>))]
public enum DragBehavior { KeepWrapping, PauseWrapping }

/// <summary>What happens where two displays of different size meet and part of the edge has no neighbor.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DeadZoneMode>))]
public enum DeadZoneMode { FollowWindows, CrossToNeighbor, Wrap }

[JsonConverter(typeof(JsonStringEnumConverter<TrayClickAction>))]
public enum TrayClickAction { ToggleEnabled, OpenSettings }

/// <summary>The crystal ball's color in the tray icon, the window's icon and the logo. Matches tools\make-icons.ps1.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<IconColor>))]
public enum IconColor { Violet, Blue, Teal, Green, Pink, Red }

/// <summary>What holding a feature's hold key does. With no hold key set, the feature simply works all the time.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<HoldMode>))]
public enum HoldMode
{
    /// <summary>The feature works only while the key is held.</summary>
    OnlyWhileHeld,

    /// <summary>The feature pauses while the key is held.</summary>
    PauseWhileHeld,
}

public enum HotkeyAction
{
    ToggleEnabled,
    ToggleHorizontal,
    ToggleVertical,
    ToggleAxisLock,
    OpenSettings,
    HoldWrap,
    HoldAxisLock,
}

public static class HotkeyActions
{
    public static readonly HotkeyAction[] All = Enum.GetValues<HotkeyAction>();

    public static bool IsHold(this HotkeyAction a) => a is HotkeyAction.HoldWrap or HotkeyAction.HoldAxisLock;

    public static string Title(this HotkeyAction a) => a switch
    {
        HotkeyAction.ToggleEnabled => "Turn Cursed Cursor on or off",
        HotkeyAction.ToggleHorizontal => "Turn horizontal wrap on or off",
        HotkeyAction.ToggleVertical => "Turn vertical wrap on or off",
        HotkeyAction.ToggleAxisLock => "Turn axis lock on or off",
        HotkeyAction.OpenSettings => "Open settings",
        HotkeyAction.HoldWrap => "Wrapping hold key",
        HotkeyAction.HoldAxisLock => "Axis lock hold key",
        _ => a.ToString(),
    };

    public static string Glyph(this HotkeyAction a) => a switch
    {
        HotkeyAction.ToggleEnabled => "\uE7E8",    // power
        HotkeyAction.ToggleHorizontal => "\uE8AB", // switch (left/right arrows)
        HotkeyAction.ToggleVertical => "\uE8CB",   // sort (up/down)
        HotkeyAction.ToggleAxisLock => "\uE72E",   // lock
        HotkeyAction.OpenSettings => "\uE713",     // settings
        HotkeyAction.HoldWrap => "\uE765",         // keyboard
        HotkeyAction.HoldAxisLock => "\uE765",     // keyboard
        _ => "\uE765",
    };
}

public sealed class ShortcutSettings
{
    public Shortcut ToggleEnabled { get; set; } = new(Mods.Ctrl | Mods.Alt | Mods.Shift, 'C');
    public Shortcut ToggleHorizontal { get; set; } = new(Mods.Ctrl | Mods.Alt | Mods.Shift, 'H');
    public Shortcut ToggleVertical { get; set; } = new(Mods.Ctrl | Mods.Alt | Mods.Shift, 'V');
    public Shortcut ToggleAxisLock { get; set; } = new(Mods.Ctrl | Mods.Alt | Mods.Shift, 'L');
    public Shortcut OpenSettings { get; set; } = Shortcut.None;
    public Shortcut HoldWrap { get; set; } = Shortcut.None;
    public Shortcut HoldAxisLock { get; set; } = Shortcut.None;

    public Shortcut Get(HotkeyAction a) => a switch
    {
        HotkeyAction.ToggleEnabled => ToggleEnabled,
        HotkeyAction.ToggleHorizontal => ToggleHorizontal,
        HotkeyAction.ToggleVertical => ToggleVertical,
        HotkeyAction.ToggleAxisLock => ToggleAxisLock,
        HotkeyAction.OpenSettings => OpenSettings,
        HotkeyAction.HoldWrap => HoldWrap,
        HotkeyAction.HoldAxisLock => HoldAxisLock,
        _ => Shortcut.None,
    };

    public void Set(HotkeyAction a, Shortcut s)
    {
        switch (a)
        {
            case HotkeyAction.ToggleEnabled: ToggleEnabled = s; break;
            case HotkeyAction.ToggleHorizontal: ToggleHorizontal = s; break;
            case HotkeyAction.ToggleVertical: ToggleVertical = s; break;
            case HotkeyAction.ToggleAxisLock: ToggleAxisLock = s; break;
            case HotkeyAction.OpenSettings: OpenSettings = s; break;
            case HotkeyAction.HoldWrap: HoldWrap = s; break;
            case HotkeyAction.HoldAxisLock: HoldAxisLock = s; break;
        }
    }

    /// <summary>
    /// Two actions may share a shortcut only if both are hold keys: holding one key can, say, lock the axis and pause
    /// wrapping at once. A press shortcut must be unique (Windows registers it once) and differ from every hold key.
    /// </summary>
    public static bool CanShare(HotkeyAction a, HotkeyAction b) => a.IsHold() && b.IsHold();
}

public sealed class AppSettings
{
    public int SchemaVersion { get; set; } = 1;

    /// <summary>Master switch: while off, nothing works, but every feature keeps its own settings.</summary>
    public bool Enabled { get; set; } = true;

    // --- wrapping ---
    public bool WrapHorizontal { get; set; } = true;
    public bool WrapVertical { get; set; } = true;
    public HoldMode WrapHoldMode { get; set; } = HoldMode.PauseWhileHeld;
    public DragBehavior WhileDragging { get; set; } = DragBehavior.KeepWrapping;
    public DeadZoneMode DeadZones { get; set; } = DeadZoneMode.FollowWindows;

    // --- axis lock ---
    public bool AxisLock { get; set; } = false;
    public HoldMode AxisLockHoldMode { get; set; } = HoldMode.OnlyWhileHeld;
    public bool AxisLockDiagonals { get; set; } = false;
    public int AxisLockThreshold { get; set; } = 6;
    public int AxisLockRepickMs { get; set; } = 300;

    // --- exceptions (pause wrapping and axis lock) ---
    public bool PauseInFullscreen { get; set; } = true;
    public bool PauseWhenCursorHidden { get; set; } = true;
    public List<string> ExcludedApps { get; set; } = [];

    // --- app ---
    public bool ShowIndicator { get; set; } = true;
    public TrayClickAction TrayClick { get; set; } = TrayClickAction.ToggleEnabled;
    public IconColor IconColor { get; set; } = IconColor.Violet;

    /// <summary>Ask GitHub once a day whether there's a newer version (see UpdateChecker).</summary>
    public bool CheckForUpdates { get; set; } = true;

    public ShortcutSettings Shortcuts { get; set; } = new();

    // Ranges and choices the UI offers; values from a hand-edited file are brought into line with them.
    public const int MinAxisLockThreshold = 2, MaxAxisLockThreshold = 40;
    // No "never": with axis lock always on, the cursor could then never leave its first line, not even to turn it off.
    public static readonly int[] AxisLockRepickChoices = [300, 500, 1000, 2000];

    /// <summary>
    /// Keeps settings consistent after any change: numbers within the ranges the UI offers, only usable app names,
    /// and no shortcut that can't work or clashes with another one (the earlier action keeps it), so the UI never
    /// shows a value that silently does nothing. Anything changed is described in <paramref name="problems"/>.
    /// </summary>
    public void Normalize(List<string>? problems = null)
    {
        AxisLockThreshold = Math.Clamp(AxisLockThreshold, MinAxisLockThreshold, MaxAxisLockThreshold);
        AxisLockRepickMs = AxisLockRepickChoices.MinBy(c => Math.Abs((long)c - AxisLockRepickMs));

        ExcludedApps = (ExcludedApps ?? [])
            .Select(s => s?.Trim() ?? "")
            .Where(IsAppName)
            .Select(ToExeName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        Shortcuts ??= new();
        var kept = new List<HotkeyAction>();
        foreach (var action in HotkeyActions.All)
        {
            var sc = Shortcuts.Get(action);
            if (sc.IsEmpty) continue;
            string? problem = sc.Problem(action.IsHold());
            int clash = kept.FindIndex(k => Shortcuts.Get(k).Overlaps(sc) && !ShortcutSettings.CanShare(k, action));
            if (problem == null && clash < 0)
            {
                kept.Add(action);
                continue;
            }
            Shortcuts.Set(action, Shortcut.None);
            problems?.Add(clash >= 0
                ? $"\"Shortcuts.{action}\": {sc.Display} is already used by {kept[clash]}. Using no shortcut."
                : $"\"Shortcuts.{action}\": {sc.Display} {problem}. Using no shortcut.");
        }
    }

    /// <summary>Excluded apps are matched by file name, so "Discord" means "Discord.exe".</summary>
    public static string ToExeName(string name)
        => name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name : name + ".exe";

    /// <summary>A plausible executable file name, as matched against the foreground app.</summary>
    public static bool IsAppName(string? name)
        => !string.IsNullOrWhiteSpace(name) && name.Length <= 255 && name.Trim('.').Length > 0
           && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
}

[JsonSerializable(typeof(AppSettings))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext
{
    /// <summary>Human-friendly file: indented, comments and trailing commas allowed, "+" written as is (not escaped).</summary>
    public static SettingsJsonContext File { get; } = new(new JsonSerializerOptions
    {
        WriteIndented = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    });
}
