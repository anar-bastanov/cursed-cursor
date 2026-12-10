using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace CursedCursor.UI;

/// <summary>
/// Shown at the top of feature pages while the master switch is off. The page's controls stay usable: changes
/// are saved and take effect once Cursed Cursor is turned back on.
/// </summary>
public sealed partial class PausedNotice : UserControl
{
    public PausedNotice()
    {
        const string title = "Cursed Cursor is off";
        var turnOn = new Button { Content = "Turn on", Style = Theme.Style("NoticeActionStyle") };
        turnOn.Click += (_, _) =>
        {
            App.Current.Settings.Enabled = true;
            App.Current.ApplySettings();
        };

        // In Content rather than Title, Message and ActionButton: see NoticeBodyStyle in App.xaml.
        var bar = new InfoBar
        {
            Severity = InfoBarSeverity.Informational,
            IsClosable = false,
            IsOpen = true,
            Content = new StackPanel
            {
                Style = Theme.Style("NoticeBodyStyle"),
                Children =
                {
                    new TextBlock { Style = Theme.Style("NoticeTitleStyle"), Text = title },
                    new TextBlock
                    {
                        Style = Theme.Style("NoticeMessageStyle"),
                        Text = "You can still change these settings. They take effect when you turn it back on.",
                    },
                    turnOn,
                },
            },
        };
        AutomationProperties.SetName(bar, title);
        // The gap above it is part of it, so it opens and closes together with the notice.
        Content = new Grid { Padding = new Thickness(0, 16, 0, 0), Children = { bar } };
        Visibility = Visibility.Collapsed;

        Loaded += (_, _) => { App.Current.StateChanged += OnStateChanged; Update(animate: false); };
        Unloaded += (_, _) => App.Current.StateChanged -= OnStateChanged;
    }

    private void OnStateChanged() => Update(animate: true);

    private void Update(bool animate) => Motion.Reveal(this, !App.Current.Settings.Enabled, animate);
}
