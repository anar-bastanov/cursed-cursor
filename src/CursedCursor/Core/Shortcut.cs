using System.Text.Json;
using System.Text.Json.Serialization;
using CursedCursor.Native;

namespace CursedCursor.Core;

[Flags]
public enum Mods : uint
{
    None = 0,

    // Either side. Values match RegisterHotKey's MOD_* flags.
    Alt = Win32.MOD_ALT,
    Ctrl = Win32.MOD_CONTROL,
    Shift = Win32.MOD_SHIFT,
    Win = Win32.MOD_WIN,

    // One specific side. Only for hold shortcuts: RegisterHotKey can't tell left from right.
    LeftCtrl = 0x100,
    RightCtrl = 0x200,
    LeftAlt = 0x400,
    RightAlt = 0x800,
    LeftShift = 0x1000,
    RightShift = 0x2000,

    AnySide = Alt | Ctrl | Shift | Win,
}

/// <summary>
/// A key combination. <see cref="Key"/> is a Win32 virtual-key code (0 = modifiers only, which is only valid
/// for "hold" shortcuts). Stored in JSON as a readable string like "Ctrl+Alt+Shift+H" or "RShift+W".
/// </summary>
[JsonConverter(typeof(ShortcutJsonConverter))]
public readonly record struct Shortcut(Mods Modifiers, int Key)
{
    public static readonly Shortcut None = default;

    /// <summary>Every modifier, in display order: token for the settings file, short and full names, keys to check.</summary>
    private static readonly (Mods Flag, string Token, string Short, string Full, int Vk, int OtherVk)[] ModifierTable =
    [
        (Mods.Win, "Win", "Win", "Win", Win32.VK_LWIN, Win32.VK_RWIN),
        (Mods.Ctrl, "Ctrl", "Ctrl", "Ctrl", Win32.VK_CONTROL, 0),
        (Mods.LeftCtrl, "LCtrl", "L Ctrl", "Left Ctrl", Win32.VK_LCONTROL, 0),
        (Mods.RightCtrl, "RCtrl", "R Ctrl", "Right Ctrl", Win32.VK_RCONTROL, 0),
        (Mods.Alt, "Alt", "Alt", "Alt", Win32.VK_MENU, 0),
        (Mods.LeftAlt, "LAlt", "L Alt", "Left Alt", Win32.VK_LMENU, 0),
        (Mods.RightAlt, "RAlt", "R Alt", "Right Alt", Win32.VK_RMENU, 0),
        (Mods.Shift, "Shift", "Shift", "Shift", Win32.VK_SHIFT, 0),
        (Mods.LeftShift, "LShift", "L Shift", "Left Shift", Win32.VK_LSHIFT, 0),
        (Mods.RightShift, "RShift", "R Shift", "Right Shift", Win32.VK_RSHIFT, 0),
    ];

    public bool IsEmpty => Modifiers == Mods.None && Key == 0;

    /// <summary>Hotkey-style shortcut (RegisterHotKey) needs a real, non-modifier key and side-less modifiers.</summary>
    public bool IsValidPress => Key != 0 && !KeyNames.IsModifierKey(Key) && (Modifiers & ~Mods.AnySide) == 0;

    public bool IsValidHold => !IsEmpty && (Key == 0 || !KeyNames.IsModifierKey(Key));

    /// <summary>
    /// Why this can't be the shortcut of a press or hold action, as a clause ("needs a key besides..."), or null
    /// if it can. The one set of rules for the shortcut dialog, the settings file and <see cref="AppSettings.Normalize"/>.
    /// </summary>
    public string? Problem(bool hold)
    {
        if (IsEmpty) return null;
        if (hold)
        {
            if (Key is Win32.VK_LBUTTON or Win32.VK_RBUTTON) return "can't use the left or right mouse button";
            if (!IsValidHold) return "can't end with a modifier key";
        }
        else
        {
            // Windows can't register a global shortcut made of modifiers only, or with a mouse button.
            if (Key == 0 || KeyNames.IsModifierKey(Key)) return "needs a key besides Ctrl, Alt, Shift and Win";
            if (KeyNames.IsMouseButton(Key)) return "can't use a mouse button (only hold keys can)";
            if (!IsValidPress) return "can't use left or right modifiers (only hold keys can)";
        }
        // A press shortcut takes the key away from every app, so it could no longer be typed. A held one still
        // reaches the app, so it would type (or move the caret) the whole time it's held. Shift alone doesn't help
        // either way. This also keeps Enter, Esc and Delete free for the shortcut dialog's own commands.
        if (KeyNames.IsTypingKey(Key) && (Modifiers & NotShift) == 0)
            return "needs Ctrl, Alt or Win with a key used for typing";
        return null;
    }

    private const Mods NotShift = Mods.Ctrl | Mods.Alt | Mods.Win | Mods.LeftCtrl | Mods.RightCtrl | Mods.LeftAlt | Mods.RightAlt;

    /// <summary>
    /// Pressing one also presses the other: the same key with the same modifiers, whichever side. A press shortcut
    /// takes Ctrl from either side, so it goes off every time a hold key of Left Ctrl+H is held, as well as Ctrl+H.
    /// </summary>
    public bool Overlaps(Shortcut other) => Key == other.Key && AnySide(Modifiers) == AnySide(other.Modifiers);

    private static Mods AnySide(Mods m)
    {
        if ((m & (Mods.LeftCtrl | Mods.RightCtrl)) != 0) m |= Mods.Ctrl;
        if ((m & (Mods.LeftAlt | Mods.RightAlt)) != 0) m |= Mods.Alt;
        if ((m & (Mods.LeftShift | Mods.RightShift)) != 0) m |= Mods.Shift;
        return m & Mods.AnySide;
    }

    /// <summary>True if every part of the combination is physically held right now (desktop-wide).</summary>
    public bool IsHeld()
    {
        if (IsEmpty) return false;
        foreach (var m in ModifierTable)
        {
            if ((Modifiers & m.Flag) != 0 && !Win32.IsDown(m.Vk) && !(m.OtherVk != 0 && Win32.IsDown(m.OtherVk)))
                return false;
        }
        return Key == 0 || Win32.IsDown(Key);
    }

    /// <summary>Individual parts for key caps, e.g. ["Ctrl", "Alt", "H"] or ["R Shift", "W"].</summary>
    public IReadOnlyList<string> Parts(bool fullNames = false)
    {
        var parts = new List<string>(5);
        foreach (var m in ModifierTable)
            if ((Modifiers & m.Flag) != 0) parts.Add(fullNames ? m.Full : m.Short);
        if (Key != 0) parts.Add(KeyNames.Display(Key));
        return parts;
    }

    /// <summary>Spelled out, for screen readers and tooltips, e.g. "Right Shift + W".</summary>
    public string Display => IsEmpty ? "" : string.Join(" + ", Parts(fullNames: true));

    /// <summary>Compact form used in the tray menu, e.g. "Ctrl+Alt+H".</summary>
    public string Compact => IsEmpty ? "" : string.Join("+", Parts());

    public string Serialize()
    {
        if (IsEmpty) return "";
        var tokens = new List<string>(5);
        foreach (var m in ModifierTable)
            if ((Modifiers & m.Flag) != 0) tokens.Add(m.Token);
        if (Key != 0) tokens.Add(KeyNames.Token(Key));
        return string.Join("+", tokens);
    }

    public static Shortcut Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return None;
        Mods mods = Mods.None;
        int key = 0;
        foreach (var raw in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var token = raw.Equals("Control", StringComparison.OrdinalIgnoreCase) ? "Ctrl" : raw;
            int i = Array.FindIndex(ModifierTable, m => m.Token.Equals(token, StringComparison.OrdinalIgnoreCase));
            if (i >= 0)
            {
                mods |= ModifierTable[i].Flag;
                continue;
            }
            // An unknown name or a second key ("Ctrl+Banana", "A+B") makes the whole shortcut invalid, rather than
            // quietly turning it into something else.
            int k = KeyNames.FromToken(raw);
            if (k == 0 || key != 0) return None;
            key = k;
        }
        return new Shortcut(mods, key);
    }

    public override string ToString() => Serialize();
}
public sealed class ShortcutJsonConverter : JsonConverter<Shortcut>
{
    public override Shortcut Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        => reader.TokenType == JsonTokenType.String ? Shortcut.Parse(reader.GetString()) : Shortcut.None;

    public override void Write(Utf8JsonWriter writer, Shortcut value, JsonSerializerOptions options)
        => writer.WriteStringValue(value.Serialize());
}

/// <summary>Virtual-key naming: stable tokens for the settings file, pretty (layout-aware) names for the UI.</summary>
public static unsafe class KeyNames
{
    private static readonly Dictionary<int, string> Tokens = BuildTokens();
    private static readonly Dictionary<string, int> Reverse =
        Tokens.ToDictionary(kv => kv.Value, kv => kv.Key, StringComparer.OrdinalIgnoreCase);

    private static Dictionary<int, string> BuildTokens()
    {
        var d = new Dictionary<int, string>
        {
            [0x01] = "LeftMouse", [0x02] = "RightMouse", [0x04] = "MiddleMouse", [0x05] = "Mouse4", [0x06] = "Mouse5",
            [0x08] = "Backspace", [0x09] = "Tab", [0x0D] = "Enter", [0x13] = "Pause", [0x14] = "CapsLock",
            [0x1B] = "Esc", [0x20] = "Space", [0x21] = "PageUp", [0x22] = "PageDown", [0x23] = "End", [0x24] = "Home",
            [0x25] = "Left", [0x26] = "Up", [0x27] = "Right", [0x28] = "Down", [0x2C] = "PrintScreen",
            [0x2D] = "Insert", [0x2E] = "Delete", [0x5D] = "Menu",
            [0x6A] = "NumMultiply", [0x6B] = "NumPlus", [0x6D] = "NumMinus", [0x6E] = "NumDecimal", [0x6F] = "NumDivide",
            [0x90] = "NumLock", [0x91] = "ScrollLock",
            [0xA6] = "BrowserBack", [0xA7] = "BrowserForward", [0xAD] = "VolumeMute", [0xAE] = "VolumeDown",
            [0xAF] = "VolumeUp", [0xB0] = "MediaNext", [0xB1] = "MediaPrev", [0xB2] = "MediaStop", [0xB3] = "MediaPlayPause",
            [0xBA] = "OEM1", [0xBB] = "Plus", [0xBC] = "Comma", [0xBD] = "Minus", [0xBE] = "Period", [0xBF] = "OEM2",
            [0xC0] = "OEM3", [0xDB] = "OEM4", [0xDC] = "OEM5", [0xDD] = "OEM6", [0xDE] = "OEM7", [0xE2] = "OEM102",
        };
        for (int c = '0'; c <= '9'; c++) d[c] = ((char)c).ToString();
        for (int c = 'A'; c <= 'Z'; c++) d[c] = ((char)c).ToString();
        for (int i = 0; i < 10; i++) d[0x60 + i] = "Num" + i;
        for (int i = 1; i <= 24; i++) d[0x70 + i - 1] = "F" + i;
        return d;
    }

    public static bool IsModifierKey(int vk) => vk is 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or (>= 0xA0 and <= 0xA5);

    public static bool IsMouseButton(int vk) => vk is 0x01 or 0x02 or (>= 0x04 and <= 0x06);

    /// <summary>
    /// Keys used for typing and editing text: letters, digits, punctuation, numpad, Space, Enter, Tab, Backspace,
    /// Esc, arrows, Home/End/Page Up/Page Down, Insert and Delete. A global shortcut would take them from every app.
    /// </summary>
    public static bool IsTypingKey(int vk) => vk is (>= 'A' and <= 'Z') or (>= '0' and <= '9') or 0x20 or 0x0D or 0x09
        or 0x08 or 0x1B or (>= 0x21 and <= 0x28) or 0x2D or 0x2E or (>= 0x60 and <= 0x6F) or (>= 0xBA and <= 0xE2);

    public static string Token(int vk) => Tokens.TryGetValue(vk, out var t) ? t : $"VK{vk:X2}";

    public static int FromToken(string token)
    {
        if (Reverse.TryGetValue(token, out var vk)) return vk;
        // Virtual-key codes run from 1 to FE; anything else ("VKFFFFFFFF") is no key.
        if (token.StartsWith("VK", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(token.AsSpan(2), System.Globalization.NumberStyles.HexNumber, null, out vk) && vk is >= 1 and <= 0xFE) return vk;
        return 0;
    }

    /// <summary>Human-friendly name. Punctuation keys use the current keyboard layout (e.g. "Ö" on German layouts).</summary>
    public static string Display(int vk)
    {
        switch (vk)
        {
            case 0x01: return "Left click";
            case 0x02: return "Right click";
            case 0x04: return "Middle click";
            case 0x05: return "Mouse back";
            case 0x06: return "Mouse forward";
            case 0x25: return "←";
            case 0x26: return "↑";
            case 0x27: return "→";
            case 0x28: return "↓";
            case 0x20: return "Space";
        }
        if (vk is >= 0xBA and <= 0xE2)
        {
            uint ch = Win32.MapVirtualKeyW((uint)vk, Win32.MAPVK_VK_TO_CHAR) & 0x7FFFFFFF;
            if (ch > 32) return char.ToUpperInvariant((char)ch).ToString();
        }
        if (Tokens.TryGetValue(vk, out var t)) return t switch
        {
            "PageUp" => "Page Up", "PageDown" => "Page Down", "PrintScreen" => "Print Screen",
            "CapsLock" => "Caps Lock", "NumLock" => "Num Lock", "ScrollLock" => "Scroll Lock",
            "NumPlus" => "Num +", "NumMinus" => "Num -", "NumMultiply" => "Num *", "NumDivide" => "Num /",
            "NumDecimal" => "Num .", "MediaPlayPause" => "Play/Pause", "MediaNext" => "Next track",
            "MediaPrev" => "Previous track", "VolumeMute" => "Mute", "VolumeUp" => "Volume up",
            "VolumeDown" => "Volume down",
            _ => t,
        };

        uint sc = Win32.MapVirtualKeyW((uint)vk, Win32.MAPVK_VK_TO_VSC);
        if (sc != 0)
        {
            char* buf = stackalloc char[64];
            int len = Win32.GetKeyNameTextW((int)(sc << 16), buf, 64);
            if (len > 0) return new string(buf, 0, len);
        }
        return $"Key {vk:X2}";
    }
}
