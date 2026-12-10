using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace CursedCursor.UI;

/// <summary>
/// The one layout for our dialogs, so they line up with each other: a fixed width and 12 between parts.
/// </summary>
internal static class DialogLayout
{
    public const double Width = 400;

    /// <summary>
    /// The dialog's content. ContentDialog turns scrolling off for its content, so in a small window anything
    /// that doesn't fit would just be cut off; this scrolls instead (only ever by the little that's missing).
    /// </summary>
    public static ScrollViewer Body(params UIElement[] parts)
    {
        var panel = Stack(12, parts);
        return new ScrollViewer
        {
            Content = panel,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            HorizontalScrollMode = ScrollMode.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            IsTabStop = false,
        };
    }

    /// <summary>An input and the line under it that says what it will do.</summary>
    public static StackPanel Field(UIElement input, UIElement status) => Stack(8, [input, status]);

    private static StackPanel Stack(double spacing, UIElement[] parts)
    {
        var panel = new StackPanel { Spacing = spacing, Width = Width };
        foreach (var part in parts) panel.Children.Add(part);
        return panel;
    }
}
