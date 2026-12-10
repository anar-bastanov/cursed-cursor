using System.Text;
using System.Text.Json;

namespace CursedCursor.Core;

/// <summary>What was wrong with the settings file at startup.</summary>
/// <param name="WholeFile">The file couldn't be used at all, so every setting is at its default.</param>
/// <param name="Problems">One line per problem, for the user.</param>
public sealed record SettingsIssues(bool WholeFile, IReadOnlyList<string> Problems);

/// <summary>Loads and saves %APPDATA%\CursedCursor\settings.json.</summary>
public sealed class SettingsStore
{
    public static string Folder { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CursedCursor");

    public string FilePath { get; } = Path.Combine(Folder, "settings.json");
    public AppSettings Settings { get; private set; } = new();

    /// <summary>True if there was no settings file before this run (used to greet new users).</summary>
    public bool IsFirstRun { get; private set; }

    /// <summary>Problems found while loading, until the user dismisses them; null if the file was fine.</summary>
    public SettingsIssues? LoadIssues { get; private set; }

    /// <summary>A copy of the file as it was, kept whenever loading had to change something.</summary>
    public string BackupFilePath => FilePath + ".bak";

    /// <summary>
    /// The file couldn't be read, or couldn't be backed up before correcting it, so it's never written: changes
    /// last until the app exits, and whatever is in the file stays safe.
    /// </summary>
    public bool ReadOnly { get; private set; }

    public void Load()
    {
        if (!File.Exists(FilePath))
        {
            IsFirstRun = true;
            Settings = new AppSettings();
            return;
        }

        var problems = new List<string>();
        bool wholeFile;
        string? json = null;
        try
        {
            var info = new FileInfo(FilePath);
            if (info.Length > SettingsReader.MaxFileBytes)
            {
                problems.Add($"The file is far too large to be a settings file ({info.Length / 1024} KB).");
                (Settings, wholeFile) = (new AppSettings(), true);
            }
            else
            {
                // Strict UTF-8: a file saved in another encoding is reported instead of read as garbled text.
                json = Retry(() => File.ReadAllText(FilePath, new UTF8Encoding(false, throwOnInvalidBytes: true)));
                (Settings, wholeFile) = SettingsReader.Read(json, problems);
            }
        }
        catch (DecoderFallbackException ex)
        {
            App.ReportError(ex);
            problems.Add("The file isn't saved as UTF-8 text.");
            (Settings, wholeFile) = (new AppSettings(), true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Probably locked or not ours to read. Don't touch it: a later save would replace the user's settings.
            App.ReportError(ex);
            // (Exception messages are only resource names in this build, so they're no use to the user.)
            problems.Add(ex is UnauthorizedAccessException
                ? "The file couldn't be opened: Windows denied access to it."
                : "The file couldn't be opened. Another program may be using it.");
            (Settings, wholeFile) = (new AppSettings(), true);
            ReadOnly = true;
        }

        if (problems.Count == 0)
        {
            // Fill in settings the file doesn't have yet (it's from an older version, or was edited by hand), so
            // every setting can be found in it. Nothing was wrong, so there's nothing to report or back up.
            if (json != SettingsJson()) Save();
            return;
        }

        // Keep the original (the user may want their hand edits back), then write the corrected settings so the
        // same problems aren't reported again next time.
        LoadIssues = new SettingsIssues(wholeFile, problems);
        App.ReportError(new InvalidDataException("Settings file problems:\n" + string.Join("\n", problems)));
        if (ReadOnly) return;
        try
        {
            Retry(() => File.Copy(FilePath, BackupFilePath, overwrite: true));
            Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            App.ReportError(ex);
            ReadOnly = true; // no copy, so the original must stay as it is
        }
    }

    /// <summary>The user has seen the problems; stop showing them.</summary>
    public void DismissLoadIssues() => LoadIssues = null;

    public void Save()
    {
        if (ReadOnly) return;
        var tmp = FilePath + ".tmp";
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(tmp, SettingsJson(), new UTF8Encoding(false));
            Retry(() => File.Move(tmp, FilePath, overwrite: true));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            App.ReportError(ex); // keep running with the settings in memory; the next change tries again
            try { File.Delete(tmp); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    private string SettingsJson() => JsonSerializer.Serialize(Settings, SettingsJsonContext.File.AppSettings);

    /// <summary>
    /// Another program (an editor, antivirus, a sync app) may have the file open for a moment, so a failed read or
    /// write is tried a few more times before giving up.
    /// </summary>
    private static void Retry(Action action) => Retry(() => { action(); return 0; });

    private static T Retry<T>(Func<T> action)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return action();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       && ex is not (FileNotFoundException or DirectoryNotFoundException)
                                       && attempt < 5)
            {
                Thread.Sleep(100);
            }
        }
    }

    /// <summary>Back to defaults. Also lets a file that couldn't be read be written again, now on purpose.</summary>
    public void Reset()
    {
        ReadOnly = false;
        Settings = new AppSettings();
        Save();
    }
}
