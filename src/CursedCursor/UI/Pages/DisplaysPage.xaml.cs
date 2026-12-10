using CursedCursor.Engine;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;

namespace CursedCursor.UI.Pages;

public sealed partial class DisplaysPage : Page
{
    private const double Pad = 8;
    private const double TileGap = 2;
    private const double StopBar = 14;
    private const double Badge = 18;
    private const double MinMapHeight = 160, MaxMapHeight = 420;

    private static double TileBorder(MonitorInfo m) => m.IsPrimary ? 2 : 1;

    private ScreenTopology _topo = new([]);
    private double _scale = 1, _ox, _oy;
    private (int X, int Y)? _hover; // point being previewed, in desktop pixels

    private static readonly (string Name, int Dx, int Dy)[] Directions =
    [
        ("right", 1, 0),
        ("left", -1, 0),
        ("down", 0, 1),
        ("up", 0, -1),
    ];

    public DisplaysPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Required; // keep the page (and its state) when switching away
        Loaded += (_, _) =>
        {
            App.Current.TopologyChanged += OnTopologyChanged;
            App.Current.StateChanged += OnStateChanged;
            App.Current.RefreshTopology();
            OnTopologyChanged();
            LoadDeadZones();
        };
        Unloaded += (_, _) =>
        {
            App.Current.TopologyChanged -= OnTopologyChanged;
            App.Current.StateChanged -= OnStateChanged;
        };
    }

    private bool _loading = true; // controls raise change events during InitializeComponent

    private void OnStateChanged()
    {
        LoadDeadZones();
        RedrawPreview();
    }

    private void LoadDeadZones()
    {
        _loading = true;
        try
        {
            // Windows 11 calls its setting "Ease cursor movement between displays".
            DeadZoneCard.Description = App.WindowsEasesDeadZones()
                ? "Parts of an edge with no display next to them. Windows currently steps into the other display"
                : "Parts of an edge with no display next to them. Windows currently stops the cursor there";
            DeadZoneBox.SelectedIndex = (int)App.Current.Settings.DeadZones;
        }
        finally
        {
            _loading = false;
        }
    }

    private void OnDeadZoneChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || DeadZoneBox.SelectedIndex < 0) return;
        App.Current.Settings.DeadZones = (Core.DeadZoneMode)DeadZoneBox.SelectedIndex;
        App.Current.ApplySettings();
    }

    private void OnTopologyChanged()
    {
        _topo = App.Current.Topology;
        _hover = null;
        FitMapHeight();
        DrawMap();
        BuildList();
        RedrawPreview();
    }

    private void OnMapSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (FitMapHeight()) return; // the size changes again, and the map is drawn then
        DrawMap();
        RedrawPreview();
    }

    /// <summary>
    /// Makes the map as tall as the layout's shape needs at the map's width, so it has no empty band above and below
    /// (kept within limits, for very wide or very tall layouts). Returns whether the height changed.
    /// </summary>
    private bool FitMapHeight()
    {
        var v = _topo.Virtual;
        double w = MapHost.ActualWidth;
        if (v.Width <= 0 || w <= 0) return false;
        double h = Math.Round(Math.Clamp((w - 2 * Pad) * v.Height / v.Width + 2 * Pad, MinMapHeight, MaxMapHeight));
        if (Math.Abs(MapHost.Height - h) < 0.5) return false;
        MapHost.Height = h;
        return true;
    }

    // ------------------------------------------------------------------ map

    private double X(int vx) => _ox + vx * _scale;
    private double Y(int vy) => _oy + vy * _scale;

    private void DrawMap()
    {
        Map.Children.Clear();
        var v = _topo.Virtual;
        double w = MapHost.ActualWidth, h = MapHost.ActualHeight;
        if (v.Width <= 0 || w <= 0 || h <= 0) return;

        _scale = Math.Min((w - 2 * Pad) / v.Width, (h - 2 * Pad) / v.Height);
        _ox = (w - v.Width * _scale) / 2 - v.Left * _scale;
        _oy = (h - v.Height * _scale) / 2 - v.Top * _scale;

        foreach (var m in _topo.Monitors)
        {
            var b = m.Bounds;
            var tile = new Border
            {
                Style = Theme.Style(m.IsPrimary ? "PrimaryMonitorTileStyle" : "MonitorTileStyle"),
                Width = Math.Max(1, b.Width * _scale - TileGap * 2),
                Height = Math.Max(1, b.Height * _scale - TileGap * 2),
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(TileBorder(m)),
            };

            var label = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            // The main display's number has a star beside it, as in the list above.
            double numberSize = Math.Clamp(tile.Height * 0.3, 14, 40);
            var number = new StackPanel { Orientation = Orientation.Horizontal, Spacing = numberSize * 0.2, HorizontalAlignment = HorizontalAlignment.Center };
            if (m.IsPrimary)
                number.Children.Add(new FontIcon { Glyph = "\uE735", FontSize = numberSize * 0.5, VerticalAlignment = VerticalAlignment.Center });
            number.Children.Add(new TextBlock
            {
                Text = m.Index.ToString(),
                FontSize = numberSize,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            });
            label.Children.Add(number);
            // The map is read out as a whole (see RedrawPreview), not label by label.
            AutomationProperties.SetAccessibilityView(label, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            if (tile.Height > 70 && tile.Width > 100)
            {
                label.Children.Add(new TextBlock
                {
                    Style = Theme.Style("SecondaryCaptionTextStyle"),
                    Text = $"{b.Width} × {b.Height}",
                    HorizontalAlignment = HorizontalAlignment.Center,
                });
            }
            tile.Child = label;

            Canvas.SetLeft(tile, X(b.Left) + TileGap);
            Canvas.SetTop(tile, Y(b.Top) + TileGap);
            Map.Children.Add(tile);
        }
    }

    // ------------------------------------------------------------------ preview

    private void OnPointerMoved(object sender, PointerRoutedEventArgs e)
    {
        if (_scale <= 0) return;
        var p = e.GetCurrentPoint(MapHost).Position;
        int vx = (int)Math.Floor((p.X - _ox) / _scale);
        int vy = (int)Math.Floor((p.Y - _oy) / _scale);
        _hover = _topo.MonitorAt(vx, vy) >= 0 ? (vx, vy) : null;
        RedrawPreview();
    }

    private void OnPointerExited(object sender, PointerRoutedEventArgs e)
    {
        _hover = null;
        RedrawPreview();
    }

    private string DisplayName(int monitor) =>
        _topo.Monitors.Count > 1 ? $"display {_topo.Monitors[monitor].Index}" : "your display";

    private void RedrawPreview()
    {
        Overlay.Children.Clear();

        // Not pointing at the map: nothing is drawn (the lines would run through the displays' labels), but screen
        // readers still get the answer, for the middle of the main display (listed first).
        bool pointing = _hover is { } h && _topo.MonitorAt(h.X, h.Y) >= 0;
        if (!pointing && _topo.Monitors.Count == 0) return;
        var main = _topo.Monitors.Count > 0 ? _topo.Monitors[0].Bounds : default;
        var (vx, vy) = pointing ? _hover!.Value : (main.Left + main.Width / 2, main.Top + main.Height / 2);

        var app = App.Current;
        var s = app.Settings;
        var opts = new WrapOptions(s.WrapHorizontal, s.WrapVertical, app.CrossesDeadZones);
        bool windowsEases = App.WindowsEasesDeadZones();
        Span<Span1D> segs = stackalloc Span1D[ScreenTopology.MaxMonitors];

        // The row and column the cursor travels along, across every display they cross.
        double cx = X(vx) + 0.5 * _scale, cy = Y(vy) + 0.5 * _scale;
        int n = _topo.RowSegments(vy, segs);
        for (int i = 0; i < n; i++) AddLine(X(segs[i].Start), cy, X(segs[i].End), cy, s.Enabled && s.WrapHorizontal);
        n = _topo.ColumnSegments(vx, segs);
        for (int i = 0; i < n; i++) AddLine(cx, Y(segs[i].Start), cx, Y(segs[i].End), s.Enabled && s.WrapVertical);

        var spoken = new List<string>(Directions.Length);
        foreach (var d in Directions) spoken.Add($"{d.Name}, {Describe(vx, vy, d.Dx, d.Dy, opts, windowsEases)}");
        AddDot(cx, cy, 9, "MapPointerStyle");
        Overlay.Visibility = pointing ? Visibility.Visible : Visibility.Collapsed;

        string from = pointing ? $"From where you're pointing on {DisplayName(_topo.MonitorAt(vx, vy))}" : $"From the middle of {DisplayName(0)}";
        AutomationProperties.SetHelpText(MapFocus, $"{from}, moving {string.Join("; ", spoken)}.");
    }

    /// <summary>
    /// Travel from the point to the edge in one direction, then work out where the cursor goes: the real wrap logic,
    /// or, where Cursed Cursor leaves it to Windows, what Windows does. Marks where the cursor comes back in with a
    /// badge holding the direction's arrow (so each spot says which way leads there), or where it stops with a bar,
    /// and returns the same in words for screen readers.
    /// </summary>
    private string Describe(int vx, int vy, int dx, int dy, WrapOptions opts, bool windowsEases)
    {
        var s = App.Current.Settings;
        Span<Span1D> segs = stackalloc Span1D[ScreenTopology.MaxMonitors];
        int ex = vx, ey = vy;
        int n = dx != 0 ? _topo.RowSegments(vy, segs) : _topo.ColumnSegments(vx, segs);
        int pos = dx != 0 ? vx : vy;
        for (int i = 0; i < n; i++)
        {
            if (pos < segs[i].Start || pos >= segs[i].End) continue;
            int edge = (dx + dy) > 0 ? segs[i].End - 1 : segs[i].Start;
            if (dx != 0) ex = edge; else ey = edge;
        }

        bool axisOn = dx != 0 ? s.WrapHorizontal : s.WrapVertical;
        int rx = 0, ry = 0;
        bool moves = s.Enabled && axisOn && _topo.Resolve(ex, ey, ex + dx, ey + dy, opts, out rx, out ry);
        // Otherwise Windows decides: with "Ease cursor movement between displays" on, it steps into a display
        // beside this one; at an outer edge, it stops.
        if (!moves) moves = windowsEases && _topo.StepIntoNeighbor(ex, ey, dx, dy, out rx, out ry);
        if (!moves)
        {
            AddStop(_topo.MonitorAt(ex, ey), X(ex) + 0.5 * _scale, Y(ey) + 0.5 * _scale, dx, dy);
            return "stops at the edge";
        }

        // Moving right, the cursor always comes in through the left edge of wherever it lands, and so on.
        int to = _topo.MonitorAt(rx, ry);
        string side = dx > 0 ? "left" : dx < 0 ? "right" : dy > 0 ? "top" : "bottom";
        string text = to >= 0 && _topo.Monitors.Count > 1
            ? $"comes in at the {side} edge of display {_topo.Monitors[to].Index}"
            : $"comes in at the {side} edge";

        // Just inside the edge the cursor comes in through.
        var (tx, ty) = InsideTile(to, X(rx) + 0.5 * _scale, Y(ry) + 0.5 * _scale, Badge / 2 + 2);
        AddBadge(dx, dy, tx, ty);
        return text;
    }

    /// <summary>The tile of display <paramref name="monitor"/> on the map, inside its outline.</summary>
    private (double Left, double Top, double Right, double Bottom) TileInside(int monitor)
    {
        var m = _topo.Monitors[monitor];
        double inset = TileGap + TileBorder(m);
        return (X(m.Bounds.Left) + inset, Y(m.Bounds.Top) + inset, X(m.Bounds.Right) - inset, Y(m.Bounds.Bottom) - inset);
    }

    /// <summary>Moves a point that's near a tile's edge (or corner) inside it, so a marker of the given radius fits.</summary>
    private (double X, double Y) InsideTile(int monitor, double x, double y, double radius)
    {
        if (monitor < 0) return (x, y);
        var t = TileInside(monitor);
        return (Clamp(x, t.Left + radius, t.Right - radius), Clamp(y, t.Top + radius, t.Bottom - radius));

        // Like Math.Clamp, but a tile too small for the marker just gets it in its middle.
        static double Clamp(double v, double lo, double hi) => lo <= hi ? Math.Clamp(v, lo, hi) : (lo + hi) / 2;
    }

    private void AddLine(double x1, double y1, double x2, double y2, bool active)
    {
        Overlay.Children.Add(new Line
        {
            Style = Theme.Style("MapLineStyle"),
            X1 = x1, Y1 = y1, X2 = x2, Y2 = y2,
            StrokeThickness = 2,
            Opacity = active ? 0.9 : 0.35,
            StrokeDashArray = active ? null : [3, 3],
        });
    }

    /// <summary>
    /// A short bar just inside the edge the cursor stops at, across its path, like a wall. Kept within the tile's
    /// straight part, so it never runs over a corner.
    /// </summary>
    private void AddStop(int monitor, double x, double y, int dx, int dy)
    {
        if (monitor < 0) return;
        var t = TileInside(monitor);
        const double In = 3, Corner = 6;
        double half = StopBar / 2;
        double x1, y1, x2, y2;
        if (dx != 0)
        {
            x1 = x2 = dx > 0 ? t.Right - In : t.Left + In;
            double c = Math.Clamp(y, Math.Min(t.Top + Corner + half, t.Bottom - Corner - half), Math.Max(t.Top + Corner + half, t.Bottom - Corner - half));
            y1 = Math.Max(c - half, t.Top + Corner);
            y2 = Math.Min(c + half, t.Bottom - Corner);
        }
        else
        {
            y1 = y2 = dy > 0 ? t.Bottom - In : t.Top + In;
            double c = Math.Clamp(x, Math.Min(t.Left + Corner + half, t.Right - Corner - half), Math.Max(t.Left + Corner + half, t.Right - Corner - half));
            x1 = Math.Max(c - half, t.Left + Corner);
            x2 = Math.Min(c + half, t.Right - Corner);
        }
        Overlay.Children.Add(new Line
        {
            Style = Theme.Style("MapStopStyle"),
            X1 = x1, Y1 = y1, X2 = x2, Y2 = y2,
            StrokeThickness = 3,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
        });
    }

    /// <summary>A circle with an arrow pointing the way the cursor was moving (<paramref name="dx"/>, <paramref name="dy"/>).</summary>
    private void AddBadge(int dx, int dy, double cx, double cy)
    {
        var badge = new Grid { Width = Badge, Height = Badge };
        badge.Children.Add(new Ellipse { Style = Theme.Style("MapBadgeStyle"), StrokeThickness = 1.5 });

        // Drawn as strokes rather than an icon-font arrow, which is too thin to read at this size: a shaft and a
        // head, around the badge's middle, along (dx, dy). (px, py) is across it.
        const double Half = 4.5, Head = 3.5;
        double c = Badge / 2, px = -dy, py = dx;
        Windows.Foundation.Point P(double along, double across) => new(c + dx * along + px * across, c + dy * along + py * across);
        var arrow = new PathGeometry();
        var shaft = new PathFigure { StartPoint = P(-Half, 0) };
        shaft.Segments.Add(new LineSegment { Point = P(Half, 0) });
        var head = new PathFigure { StartPoint = P(Half - Head, -Head) };
        head.Segments.Add(new LineSegment { Point = P(Half, 0) });
        head.Segments.Add(new LineSegment { Point = P(Half - Head, Head) });
        arrow.Figures.Add(shaft);
        arrow.Figures.Add(head);
        badge.Children.Add(new Microsoft.UI.Xaml.Shapes.Path
        {
            Style = Theme.Style("MapBadgeArrowStyle"),
            Data = arrow,
            StrokeThickness = 2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        });
        Canvas.SetLeft(badge, cx - Badge / 2);
        Canvas.SetTop(badge, cy - Badge / 2);
        Overlay.Children.Add(badge);
    }

    private void AddDot(double cx, double cy, double size, string style)
    {
        var dot = new Ellipse { Style = Theme.Style(style), Width = size, Height = size, StrokeThickness = 1.5 };
        Canvas.SetLeft(dot, cx - size / 2);
        Canvas.SetTop(dot, cy - size / 2);
        Overlay.Children.Add(dot);
    }

    // ------------------------------------------------------------------ list

    // Spacing as in a setting card: the icon sits 20 in from the card's edge, and the text starts 20 after it.
    private const double CardPadding = 16, IconInset = 20, IconSize = 20, FieldGap = 20;
    private static readonly string[] FieldNames = ["Resolution", "Scale", "Position"];

    private bool? _listStacked; // the fields sit under the name instead of beside it
    private double _listWideWidth; // the width the side-by-side layout needs

    private void OnMonitorTableSizeChanged(object sender, SizeChangedEventArgs e) => LayOutList(e.NewSize.Width);

    private void BuildList()
    {
        // Side by side needs the icon, the widest name, and for each field a separator with a gap on both sides
        // plus its widest value. Measured from the real text, so no value is ever cut off.
        _listWideWidth = 2 * IconInset + IconSize + CardPadding + Widest(NameCell);
        for (int f = 0; f < FieldNames.Length; f++)
        {
            int field = f;
            _listWideWidth += 2 * FieldGap + 1 + Widest(m => FieldCell(m, field));
        }
        _listStacked = null;
        LayOutList(MonitorTable.ActualWidth);

        double Widest(Func<MonitorInfo, FrameworkElement> make)
        {
            double widest = 0;
            foreach (var m in _topo.Monitors)
            {
                var e = make(m);
                e.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
                widest = Math.Max(widest, e.DesiredSize.Width);
            }
            return widest;
        }
    }

    /// <summary>
    /// One card per display, all sharing the grid's columns so the fields line up from card to card.
    /// Side by side: icon, name, then each field after a separator. When that doesn't fit: icon and name on the
    /// first line, and the fields on the second, starting under the name.
    /// </summary>
    private void LayOutList(double width)
    {
        if (width <= 0) return;
        bool stacked = width < _listWideWidth;
        if (stacked == _listStacked) return;
        _listStacked = stacked;

        var t = MonitorTable;
        t.Children.Clear();
        t.RowDefinitions.Clear();
        t.ColumnDefinitions.Clear();

        // Columns: icon, [name], then per field: [separator], value. Stacked has no name column (the name spans the
        // field columns) and no separator before the first field; a star column at the end takes the rest.
        AddColumn(GridLength.Auto);
        if (!stacked) AddColumn(new GridLength(1, GridUnitType.Star));
        for (int f = 0; f < FieldNames.Length; f++)
        {
            if (!stacked || f > 0) AddColumn(GridLength.Auto);
            AddColumn(GridLength.Auto);
        }
        if (stacked) AddColumn(new GridLength(1, GridUnitType.Star));
        int columns = t.ColumnDefinitions.Count;

        foreach (var m in _topo.Monitors)
        {
            int row = t.RowDefinitions.Count;
            int fieldRow = stacked ? row + 1 : row;
            t.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = stacked ? 0 : 64 });
            if (stacked) t.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Place(new Border { Style = Theme.Style("CardRowStyle") }, row, 0, columns, stacked ? 2 : 1, stretch: true);
            var icon = new FontIcon
            {
                Glyph = "\uE7F4", // monitor
                FontSize = IconSize,
                Margin = new Thickness(IconInset, stacked ? 14 : 0, IconInset, 0),
            };
            FrameworkElement iconCell = icon;
            if (m.IsPrimary)
            {
                // A star on the monitor's screen marks the main display, as on the map. Its name says so in words.
                icon.Margin = new Thickness(0);
                var marked = new Grid { Margin = new Thickness(IconInset, stacked ? 14 : 0, IconInset, 0) };
                marked.Children.Add(icon);
                marked.Children.Add(new FontIcon { Glyph = "\uE735", FontSize = 8, Margin = new Thickness(0, 0, 0, 5) }); // filled star
                ToolTipService.SetToolTip(marked, "Main display");
                iconCell = marked;
            }
            AutomationProperties.SetAccessibilityView(iconCell, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
            Place(iconCell, row, 0, 1, 1);
            var name = NameCell(m);
            name.Margin = new Thickness(0, stacked ? 12 : 0, stacked ? CardPadding : 0, 0);
            Place(name, row, 1, stacked ? columns - 1 : 1, 1);

            int col = stacked ? 1 : 2;
            for (int f = 0; f < FieldNames.Length; f++)
            {
                if (!stacked || f > 0)
                {
                    Place(new Rectangle
                    {
                        Style = Theme.Style("CardDividerStyle"),
                        Width = 1,
                        Margin = new Thickness(FieldGap, stacked ? 8 : 14, FieldGap, 14),
                    }, fieldRow, col++, 1, 1, stretch: true);
                }
                var cell = FieldCell(m, f);
                bool last = f == FieldNames.Length - 1;
                cell.Margin = new Thickness(0, stacked ? 6 : 12, last && !stacked ? CardPadding : 0, 12);
                Place(cell, fieldRow, col++, 1, 1);
            }
        }

        void AddColumn(GridLength width) => t.ColumnDefinitions.Add(new ColumnDefinition { Width = width });

        void Place(FrameworkElement e, int row, int col, int colSpan, int rowSpan, bool stretch = false)
        {
            if (!stretch) e.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetRow(e, row);
            Grid.SetColumn(e, col);
            Grid.SetColumnSpan(e, colSpan);
            Grid.SetRowSpan(e, rowSpan);
            t.Children.Add(e);
        }
    }

    private static FrameworkElement NameCell(MonitorInfo m)
    {
        var name = new TextBlock { Text = $"Display {m.Index}", TextTrimming = TextTrimming.CharacterEllipsis };
        if (m.IsPrimary) AutomationProperties.SetName(name, $"Display {m.Index}, main display");
        return name;
    }

    private static FrameworkElement FieldCell(MonitorInfo m, int field)
    {
        var b = m.Bounds;
        (string value, string spoken) = field switch
        {
            0 => ($"{b.Width} × {b.Height}", $"{b.Width} by {b.Height}"),
            1 => ($"{m.ScalePercent}%", $"{m.ScalePercent}%"),
            _ => ($"{b.Left}, {b.Top}", $"{b.Left}, {b.Top}"),
        };
        var cell = new StackPanel { Spacing = 1 };
        var label = new TextBlock { Text = FieldNames[field], Style = Theme.Style("SecondaryCaptionTextStyle") };
        // Read as one item, "Resolution, 2560 by 1600", instead of the label and the value separately.
        AutomationProperties.SetAccessibilityView(label, Microsoft.UI.Xaml.Automation.Peers.AccessibilityView.Raw);
        var text = new TextBlock { Text = value };
        AutomationProperties.SetName(text, $"{FieldNames[field]}, {spoken}");
        cell.Children.Add(label);
        cell.Children.Add(text);
        return cell;
    }
}
