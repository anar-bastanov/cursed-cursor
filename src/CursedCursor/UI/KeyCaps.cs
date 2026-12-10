using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CursedCursor.UI;

/// <summary>Renders a shortcut as keyboard key caps: [Ctrl] [Alt] [H]. Wraps onto more rows when space runs out.</summary>
internal static class KeyCaps
{
    public static KeyCapsPanel Build(IReadOnlyList<string> parts, bool large, bool accent,
        HorizontalAlignment alignment = HorizontalAlignment.Center)
    {
        var panel = new KeyCapsPanel
        {
            Spacing = large ? 8 : 4,
            RowSpacing = large ? 8 : 4,
            RowAlignment = alignment,
            VerticalAlignment = VerticalAlignment.Center,
        };
        foreach (var part in parts) panel.Children.Add(Cap(part, large, accent));
        return panel;
    }

    private static Border Cap(string text, bool large, bool accent) => new()
    {
        Style = Theme.Style(accent ? "AccentKeyCapStyle" : "KeyCapStyle"),
        MinWidth = large ? 52 : 26,
        Padding = large ? new Thickness(14, 8, 14, 9) : new Thickness(8, 2, 8, 3),
        CornerRadius = new CornerRadius(large ? 6 : 4),
        BorderThickness = new Thickness(1, 1, 1, large ? 2 : 1.5),
        Child = new TextBlock
        {
            Style = Theme.Style(accent ? "AccentKeyCapTextStyle" : "KeyCapTextStyle"),
            Text = text,
            FontSize = large ? 18 : 12,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
        },
    };
}
