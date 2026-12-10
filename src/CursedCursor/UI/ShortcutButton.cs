using CursedCursor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace CursedCursor.UI;

/// <summary>Shows the current shortcut for an action as key caps. Click to record a new one.</summary>
public sealed partial class ShortcutButton : Button
{
    public static readonly DependencyProperty ActionProperty =
        DependencyProperty.Register(nameof(Action), typeof(HotkeyAction), typeof(ShortcutButton),
            new PropertyMetadata(HotkeyAction.ToggleEnabled, (d, _) => ((ShortcutButton)d).Refresh()));

    /// <summary>The action whose shortcut this button shows and edits.</summary>
    public HotkeyAction Action
    {
        get => (HotkeyAction)GetValue(ActionProperty);
        set => SetValue(ActionProperty, value);
    }

    public ShortcutButton()
    {
        Padding = new Thickness(10, 6, 8, 6);
        MinHeight = 36;
        Click += OnClick;
        Loaded += (_, _) =>
        {
            App.Current.StateChanged += Refresh;
            Refresh();
        };
        Unloaded += (_, _) => App.Current.StateChanged -= Refresh;
    }

    private void Refresh()
    {
        var app = App.Current;
        var sc = app.Settings.Shortcuts.Get(Action);
        bool unavailable = app.Tray?.UnavailableHotkeys.Contains(Action) == true;

        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (unavailable)
        {
            row.Children.Add(new FontIcon
            {
                Style = Theme.Style("CautionIconStyle"),
                Glyph = "\uE7BA", // warning
                FontSize = 14,
                VerticalAlignment = VerticalAlignment.Center,
            });
        }

        if (sc.IsEmpty)
        {
            row.Children.Add(new TextBlock { Style = Theme.Style("SecondaryTextStyle"), Text = "Not set", VerticalAlignment = VerticalAlignment.Center });
        }
        else
        {
            var caps = KeyCaps.Build(sc.Parts(), large: false, accent: false, HorizontalAlignment.Center);
            caps.MaxWidth = 260; // long combinations wrap onto a second row instead of stretching the card
            row.Children.Add(caps);
        }

        row.Children.Add(new FontIcon { Glyph = "\uE70F", FontSize = 13, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center }); // edit
        Content = row;

        AutomationProperties.SetName(this, $"{Action.Title()}: {(sc.IsEmpty ? "not set" : sc.Display)}"
                                           + (unavailable ? ", used by another app" : ""));
        ToolTipService.SetToolTip(this, unavailable
            ? "Another app is already using this shortcut. Click to choose a different one."
            : "Click to change");
    }

    private async void OnClick(object sender, RoutedEventArgs e)
    {
        var result = await ShortcutDialog.ShowAsync(XamlRoot, Action);
        if (result is { } sc) App.Current.SetShortcut(Action, sc);
    }
}
