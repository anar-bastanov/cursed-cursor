using System.Globalization;
using System.Runtime.InteropServices;
using CursedCursor.Core;
using CursedCursor.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace CursedCursor.UI.Pages;

public sealed partial class AboutPage : Page
{
    public AboutPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Required; // keep the page (and its state) when switching away
        // The app's identity, not its state: always the colored logo.
        Loaded += (_, _) => { App.Current.StateChanged += Load; Load(); };
        Unloaded += (_, _) => App.Current.StateChanged -= Load;
        VersionText.Text = $"Version {AppInfo.Version} ({RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant()})";
        LicenseCard.Description = $"Free and open source, under the {AppInfo.License} License";
        FolderCard.Description = SettingsStore.Folder;
        AppFolderCard.Description = Path.GetDirectoryName(StartupManager.ExePath) ?? "";
    }

    private bool _loading;

    private void Load()
    {
        _loading = true;
        Logo.Source = AppAssets.Logo(App.Current.Settings.IconColor);
        AutoCheckToggle.IsOn = App.Current.Settings.CheckForUpdates;
        ShowUpdates();
        _loading = false;
    }

    private void ShowUpdates()
    {
        var updates = App.Current.Updates;
        var latest = updates.Latest;
        bool newer = latest is { IsNewer: true };
        if (newer)
        {
            UpdateTitle.Text = $"Version {latest!.Display} is available";
            AutomationProperties.SetName(UpdateNotice, UpdateTitle.Text);
        }
        Motion.Reveal(UpdateNotice, newer);

        UpdateCard.Description = updates switch
        {
            { IsChecking: true } => "Checking…",
            { Error: { } error } => error,
            { LastChecked: { } at } => (newer ? "A newer version is available. " : "You have the latest version. ") + $"Checked {When(at)}",
            _ => $"You have version {AppInfo.Version}",
        };
    }

    // The app runs without culture data (InvariantGlobalization), where a short date is month/day/year, which half
    // the world reads the other way round. Written out, it can't be misread.
    private static string When(DateTime at)
    {
        string time = at.ToString("HH:mm", CultureInfo.InvariantCulture);
        var day = at.Date;
        if (day == DateTime.Today) return $"today at {time}";
        if (day == DateTime.Today.AddDays(-1)) return $"yesterday at {time}";
        string date = at.ToString(day.Year == DateTime.Today.Year ? "MMMM d" : "MMMM d, yyyy", CultureInfo.InvariantCulture);
        return $"on {date} at {time}";
    }

    private async void OnCheckForUpdates(object sender, RoutedEventArgs e)
    {
        await App.Current.Updates.CheckAsync(automatic: false);
        // The result replaces "Checking…" in the card's description; screen readers are told it too.
        FrameworkElementAutomationPeer.FromElement(CheckButton)?.RaiseNotificationEvent(
            AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent,
            UpdateCard.Description, "UpdateCheck");
    }

    private void OnAutoCheckToggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        App.Current.Settings.CheckForUpdates = AutoCheckToggle.IsOn;
        App.Current.ApplySettings();
        if (AutoCheckToggle.IsOn) App.Current.Updates.CheckIfDue();
    }

    // Opened with Launch rather than NavigateUri, so the browser comes to the front like for every other link.
    private void OnOpenProjectPage(object sender, RoutedEventArgs e) => Launch.Open(AppInfo.RepositoryUrl);

    private void OnOpenLicense(object sender, RoutedEventArgs e) => Launch.Open($"{AppInfo.RepositoryUrl}/blob/main/LICENSE");

    private void OnOpenRelease(object sender, RoutedEventArgs e)
    {
        if (App.Current.Updates.Latest is { } latest)
            Launch.Open(latest.PageUrl);
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e) => OpenSettingsFolder();

    /// <summary>Also used by the General page, next to problems found in the settings file.</summary>
    public static void OpenSettingsFolder()
    {
        Directory.CreateDirectory(SettingsStore.Folder);
        Launch.Open("explorer.exe", $"\"{SettingsStore.Folder}\"");
    }

    /// <summary>Opens the folder with this copy of the app, with the exe selected.</summary>
    private void OnOpenAppFolder(object sender, RoutedEventArgs e)
        => Launch.Open("explorer.exe", $"/select,\"{StartupManager.ExePath}\"");

    private async void OnResetShortcuts(object sender, RoutedEventArgs e)
    {
        if (!await ConfirmAsync("Reset shortcuts?", "All shortcuts and hold keys will go back to their defaults.")) return;
        App.Current.Settings.Shortcuts = new ShortcutSettings();
        App.Current.ApplySettings(reregisterHotkeys: true);
    }

    private async Task<bool> ConfirmAsync(string title, string message)
    {
        var confirm = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = title,
            Content = message,
            PrimaryButtonText = "Reset",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.Primary,
            Style = Theme.Style("DefaultContentDialogStyle"),
        };
        return await confirm.ShowAsync() == ContentDialogResult.Primary;
    }

    private async void OnReset(object sender, RoutedEventArgs e)
    {
        if (await ConfirmAsync("Reset all settings?",
                "All options and shortcuts will go back to their defaults. “Start with Windows” won't change."))
            App.Current.ResetSettings();
    }

    private void OnExit(object sender, RoutedEventArgs e) => App.Current.Shutdown();
}
