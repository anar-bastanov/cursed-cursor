using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace CursedCursor.UI.Pages;

public sealed partial class ExceptionsPage : Page
{
    private bool _loading = true; // controls raise change events during InitializeComponent

    public ExceptionsPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Required; // keep the page (and its state) when switching away
        Loaded += (_, _) => { App.Current.StateChanged += Load; Load(); };
        Unloaded += (_, _) => App.Current.StateChanged -= Load;
    }

    private void Load()
    {
        _loading = true;
        try
        {
            var s = App.Current.Settings;
            FullscreenToggle.IsOn = s.PauseInFullscreen;
            HiddenToggle.IsOn = s.PauseWhenCursorHidden;
            ExcludedList.Children.Clear();
            foreach (var exe in s.ExcludedApps) ExcludedList.Children.Add(MakeExcludedRow(exe));
            NoExcludedText.Visibility = s.ExcludedApps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        finally
        {
            _loading = false;
        }
    }

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = App.Current.Settings;
        s.PauseInFullscreen = FullscreenToggle.IsOn;
        s.PauseWhenCursorHidden = HiddenToggle.IsOn;
        App.Current.ApplySettings();
    }

    // ------------------------------------------------------------------ excluded apps

    private SettingCard MakeExcludedRow(string exe)
    {
        var remove = new Button
        {
            Style = Theme.Style("SubtleIconButtonStyle"),
            Content = new FontIcon { Glyph = "\uE74D", FontSize = 14 }, // delete
        };
        ToolTipService.SetToolTip(remove, "Remove");
        AutomationProperties.SetName(remove, $"Remove {exe}");
        remove.Click += (_, _) =>
        {
            var how = remove.FocusState;
            var list = App.Current.Settings.ExcludedApps;
            int index = list.FindIndex(a => string.Equals(a, exe, StringComparison.OrdinalIgnoreCase));
            list.RemoveAll(a => string.Equals(a, exe, StringComparison.OrdinalIgnoreCase));
            App.Current.ApplySettings(); // rebuilds the list

            // Keep the keyboard where it was: on the next app's Remove button (the previous one at the end of the
            // list), or on "Add app" once the list is empty.
            var rows = ExcludedList.Children;
            Control next = rows.Count > 0 ? (Control)((SettingCard)rows[Math.Clamp(index, 0, rows.Count - 1)]).Content : AddAppButton;
            FocusWhenLoaded(next, how == FocusState.Unfocused ? FocusState.Programmatic : how);
            ScreenReader.Announce(ExcludedList, $"{exe} removed");
        };
        return new SettingCard
        {
            Header = exe,
            Glyph = "\uECAA", // app
            MinHeight = 52,
            Padding = new Thickness(16, 6, 8, 6),
            Content = remove,
        };
    }

    /// <summary>A freshly built control can't take focus until it's in the window.</summary>
    private static void FocusWhenLoaded(Control control, FocusState how)
    {
        if (control.IsLoaded)
        {
            control.Focus(how);
            return;
        }
        void OnLoaded(object sender, RoutedEventArgs e)
        {
            control.Loaded -= OnLoaded;
            control.Focus(how);
        }
        control.Loaded += OnLoaded;
    }

    private async void OnAddApp(object sender, RoutedEventArgs e)
    {
        var exe = await AppPickerDialog.ShowAsync(XamlRoot);
        if (exe == null) return;
        var list = App.Current.Settings.ExcludedApps;
        if (!list.Contains(exe, StringComparer.OrdinalIgnoreCase)) list.Add(exe);
        App.Current.ApplySettings();
        ScreenReader.Announce(ExcludedList, $"{exe} added");
    }
}
