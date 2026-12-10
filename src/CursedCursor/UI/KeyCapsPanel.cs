using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace CursedCursor.UI;

/// <summary>
/// Lays key caps out in rows and wraps onto a new row when they don't fit, so long combinations
/// ("Win + L Ctrl + R Ctrl + L Shift + R Shift + Enter") never run out of their box.
/// </summary>
public sealed partial class KeyCapsPanel : Panel
{
    public double Spacing { get; set; } = 6;
    public double RowSpacing { get; set; } = 6;

    /// <summary>How each row is aligned within the panel (centered in the dialog, right-aligned on cards).</summary>
    public HorizontalAlignment RowAlignment { get; set; } = HorizontalAlignment.Center;

    private double _measuredWidth;

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children) child.Measure(availableSize);
        var rows = BuildRows(availableSize.Width);
        double width = 0, height = 0;
        foreach (var row in rows)
        {
            width = Math.Max(width, row.Width);
            height += row.Height;
        }
        height += Math.Max(0, rows.Count - 1) * RowSpacing;
        _measuredWidth = width;
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // Break rows exactly as measured. Layout rounding can hand us a width a fraction of a pixel smaller than
        // measured; re-breaking with it would push the last key cap onto a row the parent never made room for.
        double y = 0;
        foreach (var row in BuildRows(Math.Max(finalSize.Width, _measuredWidth)))
        {
            double x = RowAlignment switch
            {
                HorizontalAlignment.Center => (finalSize.Width - row.Width) / 2,
                HorizontalAlignment.Right => finalSize.Width - row.Width,
                _ => 0,
            };
            foreach (var child in row.Items)
            {
                var size = child.DesiredSize;
                child.Arrange(new Rect(x, y + (row.Height - size.Height) / 2, size.Width, size.Height));
                x += size.Width + Spacing;
            }
            y += row.Height + RowSpacing;
        }
        return finalSize;
    }

    private sealed class Row
    {
        public readonly List<UIElement> Items = [];
        public double Width, Height;
    }

    private List<Row> BuildRows(double maxWidth)
    {
        var rows = new List<Row>();
        var row = new Row();
        foreach (var child in Children)
        {
            var size = child.DesiredSize;
            double needed = row.Items.Count == 0 ? size.Width : row.Width + Spacing + size.Width;
            if (row.Items.Count > 0 && needed > maxWidth)
            {
                rows.Add(row);
                row = new Row();
                needed = size.Width;
            }
            row.Items.Add(child);
            row.Width = needed;
            row.Height = Math.Max(row.Height, size.Height);
        }
        if (row.Items.Count > 0) rows.Add(row);
        return rows;
    }
}
