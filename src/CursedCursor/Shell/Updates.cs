using System.Globalization;
using System.Text.Json;
using CursedCursor.Core;
using CursedCursor.UI;

namespace CursedCursor.Shell;

/// <summary>
/// Whether there's a newer version, from checks the user starts (About page) and, if they're on, automatic ones,
/// at most once a day. Nothing is downloaded or installed; the About page says how to update. Changes are announced
/// through <see cref="App.StateChanged"/>.
/// <para>
/// What the last check found is kept in updates.json in the settings folder, so across restarts the About page still
/// shows a newer version (until this copy is that version), the daily schedule carries on, and each new version gets
/// one notification, not one per start. It's only a record of past checks: if it's missing or damaged, the next
/// check simply starts over.
/// </para>
/// </summary>
public sealed class Updates
{
    private static readonly TimeSpan FirstCheckDelay = TimeSpan.FromMinutes(1); // the network may still be starting
    private static readonly TimeSpan CheckInterval = TimeSpan.FromDays(1);
    // How often it looks whether a daily check is due. Not one long wait, which a sleeping PC would stretch out.
    private static readonly TimeSpan Tick = TimeSpan.FromHours(1);

    private static readonly string FilePath = Path.Combine(SettingsStore.Folder, "updates.json");

    private readonly App _app;
    private DateTime? _lastCheckUtc;
    private Version? _announced; // the newest version a notification was shown for

    public Updates(App app)
    {
        _app = app;
        Load();
    }

    public bool IsChecking { get; private set; }

    /// <summary>The latest release, from the last check that worked; null before then.</summary>
    public Release? Latest { get; private set; }

    /// <summary>When the last check that worked was done (local time).</summary>
    public DateTime? LastChecked => _lastCheckUtc?.ToLocalTime();

    /// <summary>Why the last check the user asked for failed; null once one works.</summary>
    public string? Error { get; private set; }

    // A clock set back would otherwise put the last check in the future, and stop checks until it's caught up.
    private bool IsDue => _lastCheckUtc is not { } last || DateTime.UtcNow - last >= CheckInterval || last > DateTime.UtcNow;

    public void Start() => _ = RunAsync();

    /// <summary>Right after automatic checks are turned on: checks now, unless one was done in the last day.</summary>
    public void CheckIfDue()
    {
        if (IsDue) _ = CheckAsync(automatic: true);
    }

    private async Task RunAsync()
    {
        await Task.Delay(FirstCheckDelay);
        using var timer = new PeriodicTimer(Tick);
        var today = DateTime.Today;
        do
        {
            // Nothing that goes wrong once may end the schedule: nobody would notice it had stopped.
            try
            {
                if (_app.Settings.CheckForUpdates && IsDue) await CheckAsync(automatic: true);
                // "Checked today at …" becomes yesterday's at midnight, even with nothing else changing.
                if (DateTime.Today != today)
                {
                    today = DateTime.Today;
                    _app.NotifyStateChanged();
                }
            }
            catch (Exception ex)
            {
                App.ReportError(ex);
            }
        }
        while (await timer.WaitForNextTickAsync());
    }

    // The check under way, so a second request (the user pressing "Check now" during an automatic check) waits for
    // it and gets its result, instead of starting another or returning before there is one.
    private Task<UpdateCheckResult>? _running;
    private bool _userAsked; // someone asked for the check under way, so it's shown rather than announced

    /// <summary>
    /// Checks now, or waits for the check already under way. An automatic check stays quiet if it fails (it's tried
    /// again within the hour) and announces only new major or minor versions; a check the user asked for shows its
    /// result, small fixes included.
    /// </summary>
    public async Task CheckAsync(bool automatic)
    {
        if (!automatic)
        {
            Error = null;
            _userAsked = true;
        }
        bool started = _running == null;
        var check = _running ??= RunCheckAsync();
        IsChecking = true;
        _app.NotifyStateChanged();

        var result = await check;
        if (started)
        {
            _running = null;
            IsChecking = false;
            Record(result, announce: !_userAsked);
            _userAsked = false;
        }
        // Whoever asked sees why it failed; one only the app started stays quiet.
        if (!automatic && result.Latest == null) Error = result.Error;
        _app.NotifyStateChanged();
    }

    private static async Task<UpdateCheckResult> RunCheckAsync()
    {
        try
        {
            return await UpdateChecker.CheckAsync();
        }
        catch (Exception ex)
        {
            // UpdateChecker turns every expected failure into a message; anything else is a bug, so it's logged.
            // Caught here all the same, so a check can't end without a result and leave "Checking…" up for good.
            App.ReportError(ex);
            return new UpdateCheckResult(null, "Something went wrong while checking. Try again later.");
        }
    }

    private void Record(UpdateCheckResult result, bool announce)
    {
        if (result.Latest is not { } latest) return;
        Latest = latest;
        Error = null;
        _lastCheckUtc = DateTime.UtcNow;
        if (latest.IsFeatureUpdate && (_announced == null || latest.Version > _announced))
        {
            // Someone who checked by hand is already looking at it, so it only counts as announced. A notification
            // that couldn't be shown (no tray icon just then) doesn't, so the next check tries again.
            if (!announce || ShowNotification(latest)) _announced = latest.Version;
        }
        Save();
    }

    private bool ShowNotification(Release release) => _app.Tray.ShowNotification(
        $"Cursed Cursor {release.Display} is available",
        "Select to see how to update.",
        () => _app.ShowSettings(SettingsPage.About));

    // ------------------------------------------------------------------ updates.json

    private void Load()
    {
        try
        {
            var file = new FileInfo(FilePath);
            if (!file.Exists || file.Length > 64 * 1024) return; // it's a few lines; anything that big isn't ours
            using var json = JsonDocument.Parse(File.ReadAllBytes(FilePath));
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;
            // The time only counts with what that check found: without it, the About page would have nothing to
            // show for a day, until the next check.
            Latest = Release.FromTag(Text(root, "LatestRelease"));
            if (Latest != null && Text(root, "LastChecked") is { } at
                && DateTime.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var utc))
                _lastCheckUtc = utc;
            if (Release.FromTag(Text(root, "Announced")) is { } announced) _announced = announced.Version;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            App.ReportError(ex); // start over; the next check fills it in again
        }
    }

    private static string? Text(JsonElement root, string name)
        => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private void Save()
    {
        var tmp = FilePath + ".tmp";
        try
        {
            using var buffer = new MemoryStream();
            using (var w = new Utf8JsonWriter(buffer, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                if (_lastCheckUtc is { } at) w.WriteString("LastChecked", at.ToString("o", CultureInfo.InvariantCulture));
                if (Latest is { } latest) w.WriteString("LatestRelease", latest.Tag);
                if (_announced is { } announced) w.WriteString("Announced", Release.TagFor(announced));
                w.WriteEndObject();
            }
            Directory.CreateDirectory(SettingsStore.Folder);
            File.WriteAllBytes(tmp, buffer.ToArray());
            File.Move(tmp, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            App.ReportError(ex); // the app keeps it in memory; the next check tries again
            try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
