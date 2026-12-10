using System.Text.Json;

namespace CursedCursor.Core;

/// <summary>
/// Reads settings.json without trusting any of it. Each setting is checked on its own: a valid value is kept, and
/// anything else (wrong type, misspelled value or name, out of range, unknown key, duplicate) is replaced by a safe
/// value and reported. One mistake never throws away the rest of the file, and never goes unnoticed either.
/// Settings missing from the file simply get their defaults; that's normal for a file from an older version.
/// </summary>
internal sealed class SettingsReader
{
    /// <summary>Real settings files are around 1 KB; anything this big isn't one.</summary>
    public const int MaxFileBytes = 256 * 1024;

    private const int MaxExcludedApps = 500;

    private readonly List<string> _problems;

    private SettingsReader(List<string> problems) => _problems = problems;

    /// <returns>The settings, and whether the file as a whole was unusable (not JSON, or not an object).</returns>
    public static (AppSettings Settings, bool WholeFile) Read(string json, List<string> problems)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
                MaxDepth = 8,
            });
        }
        catch (JsonException ex)
        {
            problems.Add(ex.LineNumber is { } line
                ? $"The file isn't valid JSON (line {line + 1}, position {ex.BytePositionInLine + 1})."
                : "The file isn't valid JSON.");
            return (new AppSettings(), true);
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                problems.Add("The file should contain a JSON object: { ... }.");
                return (new AppSettings(), true);
            }
            var settings = new SettingsReader(problems).ReadSettings(doc.RootElement);
            settings.Normalize(problems); // shortcut clashes between otherwise valid entries
            return (settings, false);
        }
    }

    private AppSettings ReadSettings(JsonElement root)
    {
        var s = new AppSettings();
        foreach (var p in Properties(root, ""))
        {
            switch (p.Name.ToLowerInvariant())
            {
                case "schemaversion": Int(p, 1, int.MaxValue, s.SchemaVersion); break; // informational only
                case "enabled": s.Enabled = Bool(p, s.Enabled); break;
                case "wraphorizontal": s.WrapHorizontal = Bool(p, s.WrapHorizontal); break;
                case "wrapvertical": s.WrapVertical = Bool(p, s.WrapVertical); break;
                case "wrapholdmode": s.WrapHoldMode = Enum(p, s.WrapHoldMode); break;
                case "whiledragging": s.WhileDragging = Enum(p, s.WhileDragging); break;
                case "deadzones": s.DeadZones = Enum(p, s.DeadZones); break;
                case "axislock": s.AxisLock = Bool(p, s.AxisLock); break;
                case "axislockholdmode": s.AxisLockHoldMode = Enum(p, s.AxisLockHoldMode); break;
                case "axislockdiagonals": s.AxisLockDiagonals = Bool(p, s.AxisLockDiagonals); break;
                case "axislockthreshold":
                    s.AxisLockThreshold = Int(p, AppSettings.MinAxisLockThreshold, AppSettings.MaxAxisLockThreshold, s.AxisLockThreshold);
                    break;
                case "axislockrepickms": s.AxisLockRepickMs = Choice(p, AppSettings.AxisLockRepickChoices, s.AxisLockRepickMs); break;
                case "pauseinfullscreen": s.PauseInFullscreen = Bool(p, s.PauseInFullscreen); break;
                case "pausewhencursorhidden": s.PauseWhenCursorHidden = Bool(p, s.PauseWhenCursorHidden); break;
                case "excludedapps": s.ExcludedApps = Apps(p); break;
                case "showindicator": s.ShowIndicator = Bool(p, s.ShowIndicator); break;
                case "trayclick": s.TrayClick = Enum(p, s.TrayClick); break;
                case "iconcolor": s.IconColor = Enum(p, s.IconColor); break;
                case "checkforupdates": s.CheckForUpdates = Bool(p, s.CheckForUpdates); break;
                case "shortcuts": ReadShortcuts(p, s.Shortcuts); break;
                default: _problems.Add($"\"{p.Name}\" isn't a setting, so it was ignored."); break;
            }
        }
        return s;
    }

    private void ReadShortcuts(JsonProperty shortcuts, ShortcutSettings target)
    {
        if (shortcuts.Value.ValueKind != JsonValueKind.Object)
        {
            Problem(shortcuts, "should be a group of shortcuts { ... }", "the default shortcuts");
            return;
        }
        foreach (var p in Properties(shortcuts.Value, "Shortcuts."))
        {
            if (!TryName<HotkeyAction>(p.Name, out var action))
            {
                _problems.Add($"\"Shortcuts.{p.Name}\" isn't a shortcut, so it was ignored.");
                continue;
            }
            var fallback = target.Get(action);
            if (p.Value.ValueKind != JsonValueKind.String)
            {
                Problem(p, "should be text like \"Ctrl+Alt+H\", or \"\" for none", Shown(fallback), "Shortcuts.");
                continue;
            }
            string text = p.Value.GetString()!;
            if (string.IsNullOrWhiteSpace(text))
            {
                target.Set(action, Shortcut.None);
                continue;
            }
            var sc = Shortcut.Parse(text);
            string? issue = sc.IsEmpty ? "isn't a key combination Cursed Cursor knows" : sc.Problem(action.IsHold());
            if (issue != null) Problem(p, issue, Shown(fallback), "Shortcuts.");
            else target.Set(action, sc);
        }
    }

    private List<string> Apps(JsonProperty p)
    {
        var apps = new List<string>();
        if (p.Value.ValueKind != JsonValueKind.Array)
        {
            Problem(p, "should be a list of app names like [\"game.exe\"]", "an empty list");
            return apps;
        }
        int dropped = 0;
        foreach (var item in p.Value.EnumerateArray())
        {
            string? name = item.ValueKind == JsonValueKind.String ? item.GetString()?.Trim() : null;
            if (!AppSettings.IsAppName(name)) _problems.Add($"\"{p.Name}\": {Shown(item)} isn't an app file name, so it was removed.");
            else if (apps.Contains(name!, StringComparer.OrdinalIgnoreCase)) _problems.Add($"\"{p.Name}\": \"{name}\" was listed twice.");
            else if (apps.Count >= MaxExcludedApps) dropped++;
            else apps.Add(name!);
        }
        if (dropped > 0) _problems.Add($"\"{p.Name}\": only the first {MaxExcludedApps} apps were kept.");
        return apps;
    }

    // ------------------------------------------------------------------ values

    private bool Bool(JsonProperty p, bool fallback)
    {
        if (p.Value.ValueKind is JsonValueKind.True or JsonValueKind.False) return p.Value.GetBoolean();
        Problem(p, "should be true or false", fallback ? "true" : "false");
        return fallback;
    }

    private T Enum<T>(JsonProperty p, T fallback) where T : struct, Enum
    {
        if (p.Value.ValueKind == JsonValueKind.String && TryName(p.Value.GetString(), out T value)) return value;
        Problem(p, $"should be one of: {string.Join(", ", System.Enum.GetNames<T>())}", fallback.ToString());
        return fallback;
    }

    private int Int(JsonProperty p, int min, int max, int fallback)
    {
        if (p.Value.ValueKind != JsonValueKind.Number || !p.Value.TryGetInt32(out int value))
        {
            Problem(p, $"should be a whole number from {min} to {max}", fallback.ToString());
            return fallback;
        }
        if (value >= min && value <= max) return value;
        int clamped = Math.Clamp(value, min, max);
        Problem(p, $"should be from {min} to {max}", clamped.ToString());
        return clamped;
    }

    private int Choice(JsonProperty p, int[] choices, int fallback)
    {
        if (p.Value.ValueKind == JsonValueKind.Number && p.Value.TryGetInt32(out int value))
        {
            if (choices.Contains(value)) return value;
            int nearest = choices.MinBy(c => Math.Abs((long)c - value));
            Problem(p, $"should be one of: {string.Join(", ", choices)}", nearest.ToString());
            return nearest;
        }
        Problem(p, $"should be one of: {string.Join(", ", choices)}", fallback.ToString());
        return fallback;
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// An object's properties, with names matched ignoring case. A repeated name keeps its last value, as in
    /// JavaScript, so a value added at the end of the file wins.
    /// </summary>
    private List<JsonProperty> Properties(JsonElement obj, string prefix)
    {
        var list = new List<JsonProperty>();
        foreach (var p in obj.EnumerateObject())
        {
            int i = list.FindIndex(q => string.Equals(q.Name, p.Name, StringComparison.OrdinalIgnoreCase));
            if (i < 0)
            {
                list.Add(p);
                continue;
            }
            _problems.Add($"\"{prefix}{p.Name}\" appears more than once; the last one was used.");
            list[i] = p;
        }
        return list;
    }

    /// <summary>Exact names only (ignoring case): no numbers, no "A, B" combinations that Enum.TryParse accepts.</summary>
    private static bool TryName<T>(string? text, out T value) where T : struct, Enum
    {
        foreach (var v in System.Enum.GetValues<T>())
        {
            if (string.Equals(v.ToString(), text, StringComparison.OrdinalIgnoreCase))
            {
                value = v;
                return true;
            }
        }
        value = default;
        return false;
    }

    private void Problem(JsonProperty p, string issue, string used, string prefix = "")
        => _problems.Add($"\"{prefix}{p.Name}\": {Shown(p.Value)} {issue}. Using {used}.");

    private static string Shown(Shortcut sc) => sc.IsEmpty ? "no shortcut" : sc.Display;

    /// <summary>The value as written in the file, shortened so a huge value can't flood the message.</summary>
    private static string Shown(JsonElement value)
    {
        string raw = value.GetRawText().ReplaceLineEndings(" ");
        return raw.Length <= 40 ? raw : raw[..37] + "...";
    }
}
