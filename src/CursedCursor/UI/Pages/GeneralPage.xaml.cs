using CursedCursor.Core;
using CursedCursor.Shell;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace CursedCursor.UI.Pages;

public sealed partial class GeneralPage : Page
{
    private bool _loading = true; // controls raise change events during InitializeComponent

    public GeneralPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Required; // keep the page (and its state) when switching away
        bool elevated = StartupManager.IsElevated;
        AdminCard.Description = elevated
            ? "Running as administrator, so wrapping also works over windows that run as administrator"
            : "Needed to wrap over windows that run as administrator, such as Task Manager";
        AdminButton.Visibility = elevated ? Visibility.Collapsed : Visibility.Visible;
        ShowLoadIssues();
        LogoOff.Source = AppAssets.LogoOff;
        foreach (var color in Enum.GetValues<IconColor>()) IconColorBox.Items.Add(IconColorItem(color));
        Loaded += (_, _) => { App.Current.StateChanged += Load; Load(); };
        Unloaded += (_, _) => App.Current.StateChanged -= Load;
    }

    /// <summary>A color to choose, shown with its own icon so the choice is what you get.</summary>
    private static ComboBoxItem IconColorItem(IconColor color)
    {
        var icon = new Image { Source = AppAssets.Logo(color), Width = 20, Height = 20 };
        AutomationProperties.SetAccessibilityView(icon, AccessibilityView.Raw);
        var item = new ComboBoxItem
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                Children = { icon, new TextBlock { Text = color.ToString(), VerticalAlignment = VerticalAlignment.Center } },
            },
        };
        AutomationProperties.SetName(item, color.ToString());
        return item;
    }

    private bool? _logoOn;

    /// <summary>Cross-fades between the colored and the gray logo, like the tray icon does, unless it's the first show.</summary>
    private void ShowLogo(bool on)
    {
        if (on == _logoOn) return;
        bool animate = _logoOn != null && Motion.Enabled;
        _logoOn = on;
        LogoOff.OpacityTransition = animate ? new ScalarTransition { Duration = Motion.FadeDuration } : null;
        LogoOff.Opacity = on ? 0 : 1;
    }

    private void Load()
    {
        _loading = true;
        try
        {
            var app = App.Current;
            var s = app.Settings;
            EnabledToggle.IsOn = s.Enabled;
            Logo.Source = AppAssets.Logo(s.IconColor);
            ShowLogo(s.Enabled);
            StartupBox.SelectedIndex = (int)app.Startup;
            StartupCard.Description = StartupDescription(app.StartupState);
            IndicatorToggle.IsOn = s.ShowIndicator;
            TrayClickBox.SelectedIndex = (int)s.TrayClick;
            IconColorBox.SelectedIndex = (int)s.IconColor;

            StatusText.Text = Status(s);
            AutomationProperties.SetHelpText(EnabledToggle, StatusText.Text); // what the switch currently means
        }
        finally
        {
            _loading = false;
        }
    }

    /// <summary>
    /// One line per active feature, e.g. "On. Wraps around every screen edge, except while you hold Shift.
    /// Axis lock works while you hold Ctrl."
    /// </summary>
    private static string Status(AppSettings s)
    {
        if (!s.Enabled) return "Off. Everything is paused.";

        string? wrap = (s.WrapHorizontal, s.WrapVertical) switch
        {
            (true, true) => "Wraps around every screen edge",
            (true, false) => "Wraps around the left and right edges",
            (false, true) => "Wraps around the top and bottom edges",
            _ => null,
        };
        string? axisLock = s.AxisLock ? "Axis lock is on" : null;
        if (wrap == null && axisLock == null) return "On, but wrapping and axis lock are both turned off.";

        var parts = new List<string>(2);
        if (wrap != null) parts.Add(wrap + HoldSuffix(s.Shortcuts.HoldWrap, s.WrapHoldMode) + ".");
        if (axisLock != null) parts.Add(axisLock + HoldSuffix(s.Shortcuts.HoldAxisLock, s.AxisLockHoldMode) + ".");
        return "On. " + string.Join(" ", parts);
    }

    /// <summary>Settings are shared by every copy of the app, but "Start with Windows" starts only one of them.</summary>
    private static string StartupDescription(StartupState state)
    {
        if (state.OtherCopy is not { } exe) return "Start in the background when you sign in";
        if (!state.OtherCopyElevated) return $"Another copy of Cursed Cursor starts when you sign in: {exe}. Pick On to start this copy instead";

        // Replacing or removing the administrator task needs administrator rights, so say so before the prompt appears.
        string permission = StartupManager.IsElevated ? "" : ", which asks for administrator permission";
        return state.OtherCopyMissing
            ? $"Set to start {exe} as administrator, but it no longer exists. Pick On to start this copy instead{permission}"
            : $"Another copy of Cursed Cursor starts as administrator when you sign in: {exe}. Pick On to start this copy instead{permission}";
    }

    private static string HoldSuffix(Shortcut key, HoldMode mode) => key.IsEmpty
        ? ""
        : mode == HoldMode.OnlyWhileHeld ? $", only while you hold {key.Display}" : $", except while you hold {key.Display}";

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = App.Current.Settings;
        s.Enabled = EnabledToggle.IsOn;
        s.ShowIndicator = IndicatorToggle.IsOn;
        s.TrayClick = (TrayClickAction)Math.Max(0, TrayClickBox.SelectedIndex);
        s.IconColor = (IconColor)Math.Max(0, IconColorBox.SelectedIndex);
        App.Current.ApplySettings();
    }

    private async void OnStartupChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || StartupBox.SelectedIndex < 0) return;
        var mode = (StartupMode)StartupBox.SelectedIndex;
        if (mode == App.Current.Startup) return;

        StartupBox.IsEnabled = false;
        var error = await App.Current.SetStartupAsync(mode);
        StartupBox.IsEnabled = true;

        if (error != null) StartupError.Message = error;
        Motion.Reveal(StartupError, error != null);
        Load(); // show what actually happened (e.g. UAC declined)
    }

    /// <summary>What was wrong with the settings file at startup, until the user closes it.</summary>
    private void ShowLoadIssues()
    {
        if (App.Current.Store.LoadIssues is not { } issues) return;
        var store = App.Current.Store;
        LoadIssuesTitle.Text = issues.WholeFile ? "Your settings file couldn't be read" : "Some settings weren't valid";
        AutomationProperties.SetName(LoadIssuesInfo, LoadIssuesTitle.Text);
        LoadIssuesMessage.Text = (issues.WholeFile
            ? "Every setting is back to its default."
            : "They were corrected, and everything else in the file was kept.")
            + (store.ReadOnly
                ? " To keep your file safe, Cursed Cursor won't change it, so changes you make now last only until it exits."
                : " Your original file was saved as settings.json.bak in the settings folder.");

        const int MaxShown = 8;
        foreach (var problem in issues.Problems.Take(MaxShown))
            LoadIssuesList.Children.Add(new TextBlock { Text = "• " + problem, TextWrapping = TextWrapping.Wrap });
        if (issues.Problems.Count > MaxShown)
        {
            LoadIssuesList.Children.Add(new TextBlock
            {
                Style = Theme.Style("SecondaryTextStyle"),
                Text = $"And {issues.Problems.Count - MaxShown} more, listed in errors.log in the settings folder.",
            });
        }
        Motion.Reveal(LoadIssuesArea, true, animate: false); // part of the page as it opens
    }

    // The close buttons slide the cards away instead of letting InfoBar drop them at once.
    private void OnLoadIssuesClosing(InfoBar sender, InfoBarClosingEventArgs args)
    {
        args.Cancel = true;
        Motion.Reveal(LoadIssuesArea, false);
        App.Current.Store.DismissLoadIssues();
    }

    private void OnStartupErrorClosing(InfoBar sender, InfoBarClosingEventArgs args)
    {
        args.Cancel = true;
        Motion.Reveal(StartupError, false);
    }

    private void OnRestartElevated(object sender, RoutedEventArgs e) => App.Current.RestartElevated();

    private void OnOpenSettingsFolder(object sender, RoutedEventArgs e) => AboutPage.OpenSettingsFolder();
}
