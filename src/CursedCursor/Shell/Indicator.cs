using System.Runtime.InteropServices;
using CursedCursor.Native;
using CursedCursor.UI;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.Graphics;

namespace CursedCursor.Shell;

public enum IndicatorTone { On, Off, Warning }

/// <summary>
/// A small notice near the bottom of the screen, like Windows' own volume and brightness flyouts.
/// It never takes focus, so it can't interrupt typing or a game. It sizes itself to its text, can't be moved,
/// stays while the pointer is over it, and goes away when clicked (running its action, if it has one).
/// It rises a little while fading in and sinks while fading out. A new notice while one is showing replaces its
/// content in place (no second animation), and one arriving while the last is fading out turns that fade around,
/// so shortcuts pressed in quick succession never wait for each other.
/// </summary>
public sealed unsafe class Indicator
{
    private const double MinWidthDip = 240, MaxWidthDip = 400;
    private const double BottomMarginDip = 56;
    private const double IconDip = 36, SpacingDip = 14, PaddingLeftDip = 14, PaddingRightDip = 20;
    private static readonly TimeSpan ShortTime = TimeSpan.FromMilliseconds(1600), LongTime = TimeSpan.FromSeconds(6);
    private const double RiseDip = 12;

    private Window? _window;
    private nint _hwnd;
    private Grid _root = null!;
    private Border _iconCircle = null!;
    private FontIcon _icon = null!;
    private TextBlock _title = null!;
    private TextBlock _detail = null!;
    private DispatcherQueueTimer _timer = null!;
    private Action? _onClick;
    private bool _pending; // shown before the content finished loading the first time

    // Fade and rise: _progress is 0 (hidden) to 1 (fully in place), moving toward _target one frame at a time.
    private DispatcherQueueTimer _frames = null!;
    private double _progress, _from;
    private bool _target;
    private long _animationStart;
    private int _x, _y, _rise; // final position, and how far below it the notice starts (physical pixels)

    /// <param name="onClick">What clicking the notice does besides closing it, e.g. opening settings.</param>
    public void Show(string glyph, string title, string detail, IndicatorTone tone, Action? onClick = null)
    {
        try
        {
            EnsureWindow();
            _icon.Glyph = glyph;
            _title.Text = title;
            _detail.Text = detail;
            _detail.Visibility = detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            _iconCircle.Style = Theme.Style(tone == IndicatorTone.On ? "IndicatorIconOnStyle" : "IndicatorIconOffStyle");
            _icon.Style = Theme.Style(tone switch
            {
                IndicatorTone.On => "IndicatorGlyphOnStyle",
                IndicatorTone.Warning => "IndicatorGlyphWarningStyle",
                _ => "IndicatorGlyphOffStyle",
            });
            _onClick = onClick;
            _timer.Interval = tone == IndicatorTone.Warning || onClick != null ? LongTime : ShortTime;

            if (_root.IsLoaded) Present();
            else _pending = true; // Present() runs once the content has loaded
        }
        catch (Exception ex)
        {
            App.ReportError(ex); // purely cosmetic, never worth crashing over
        }
    }

    public void Hide()
    {
        _timer?.Stop();
        _onClick = null;
        if (_hwnd != 0) AnimateTo(false);
    }

    private void AnimateTo(bool shown)
    {
        _target = shown;
        if (!Motion.Enabled)
        {
            _frames.Stop();
            SetProgress(shown ? 1 : 0);
            return;
        }
        _from = _progress; // from wherever it is now, so turning around midway is smooth
        _animationStart = Environment.TickCount64;
        if (!_frames.IsRunning) _frames.Start();
        OnFrame();
    }

    private void OnFrame()
    {
        var duration = _target ? Motion.ShowDuration : Motion.HideDuration;
        // A turnaround covers only part of the way, so it takes that part of the time.
        double span = Math.Max(Math.Abs((_target ? 1 : 0) - _from), 0.001);
        double t = Math.Clamp((Environment.TickCount64 - _animationStart) / (duration.TotalMilliseconds * span), 0, 1);
        double eased = (_target ? Motion.Enter : Motion.Exit).Ease(t);
        SetProgress(_target ? _from + (1 - _from) * eased : _from * (1 - eased));
        if (t >= 1) _frames.Stop();
    }

    private void SetProgress(double progress)
    {
        _progress = progress;
        if (progress <= 0)
        {
            Win32.ShowWindow(_hwnd, Win32.SW_HIDE);
            return;
        }
        Win32.SetLayeredWindowAttributes(_hwnd, 0, (byte)Math.Round(progress * 255), Win32.LWA_ALPHA);
        Win32.SetWindowPos(_hwnd, Win32.HWND_TOPMOST, _x, _y + (int)Math.Round((1 - progress) * _rise), 0, 0,
            Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);
    }

    /// <summary>Fits the window to the text and shows it centered above the taskbar of the display with the cursor.</summary>
    private void Present()
    {
        var work = WorkAreaAtCursor(out double scale);
        bool wasShowing = _target && _progress > 0;
        _root.Measure(new Size(MaxWidthDip, double.PositiveInfinity));
        var size = _root.DesiredSize;
        int w = (int)Math.Ceiling(Math.Clamp(size.Width, MinWidthDip, MaxWidthDip) * scale);
        int h = (int)Math.Ceiling(size.Height * scale);
        w += (work.Width - w) & 1; // an even margin on both sides, so it's centered exactly, not half a pixel off
        int x = work.X + (work.Width - w) / 2;
        int y = work.Y + work.Height - h - (int)(BottomMarginDip * scale);

        _x = x;
        _y = y;
        _rise = (int)Math.Round(RiseDip * scale);

        // Moving onto a display with another scale makes Windows resize the window to match, so set the size again.
        // A notice that's already up is updated where it is; otherwise it starts out below its place.
        int startY = wasShowing ? y + (int)Math.Round((1 - _progress) * _rise) : y + _rise;
        var rect = new RectInt32(x, startY, w, h);
        var appWindow = _window!.AppWindow;
        appWindow.MoveAndResize(rect);
        if (appWindow.Size.Width != w || appWindow.Size.Height != h) appWindow.MoveAndResize(rect);
        AnimateTo(true);

        _timer.Stop();
        _timer.Start();
        ScreenReader.Announce(_root, _detail.Text.Length > 0 ? $"{_title.Text}. {_detail.Text}" : _title.Text);
    }

    [UnmanagedCallersOnly]
    private static nint NoFrameProc(nint hwnd, uint msg, nint wParam, nint lParam, nuint id, nuint refData)
        => msg == Win32.WM_NCCALCSIZE && wParam != 0 ? 0 : Win32.DefSubclassProc(hwnd, msg, wParam, lParam);

    private static RectInt32 WorkAreaAtCursor(out double scale)
    {
        POINT pt;
        Win32.GetCursorPos(&pt);
        uint dpi = 96, dx, dy;
        if (Win32.GetDpiForMonitor(Win32.MonitorFromPoint(pt, Win32.MONITOR_DEFAULTTONEAREST), Win32.MDT_EFFECTIVE_DPI, &dx, &dy) == 0)
            dpi = dx;
        scale = dpi / 96.0;
        return DisplayArea.GetFromPoint(new PointInt32(pt.X, pt.Y), DisplayAreaFallback.Nearest).WorkArea;
    }

    private void EnsureWindow()
    {
        if (_window != null) return;

        _icon = new FontIcon { FontSize = 16 };
        _iconCircle = new Border
        {
            Width = IconDip,
            Height = IconDip,
            CornerRadius = new CornerRadius(IconDip / 2),
            VerticalAlignment = VerticalAlignment.Center,
            Child = _icon,
        };
        _title = new TextBlock
        {
            Style = Theme.Style("BodyStrongTextBlockStyle"),
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        _detail = new TextBlock { Style = Theme.Style("SecondaryTextStyle"), MaxLines = 3, TextTrimming = TextTrimming.CharacterEllipsis };

        // A width limit on the text itself, so it wraps while being measured instead of growing without end.
        var text = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Spacing = 1,
            MaxWidth = MaxWidthDip - IconDip - SpacingDip - PaddingLeftDip - PaddingRightDip,
        };
        text.Children.Add(_title);
        text.Children.Add(_detail);
        Grid.SetColumn(text, 1);

        _root = new Grid
        {
            MinWidth = MinWidthDip,
            MaxWidth = MaxWidthDip,
            Padding = new Thickness(PaddingLeftDip, 12, PaddingRightDip, 12),
            ColumnSpacing = SpacingDip,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), // hit-testable, so clicks and hover register
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
        };
        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _root.Children.Add(_iconCircle);
        _root.Children.Add(text);

        // Stays while the pointer is over it (time to read it), and goes away when clicked.
        _root.PointerEntered += (_, _) => _timer.Stop();
        _root.PointerExited += (_, _) => _timer.Start();
        _root.PointerReleased += (_, _) =>
        {
            var action = _onClick;
            Hide();
            action?.Invoke();
        };
        _root.Loaded += (_, _) =>
        {
            if (!_pending) return;
            _pending = false;
            Present();
        };

        _window = new Window { Content = _root, SystemBackdrop = new AlwaysActiveAcrylic(), Title = "Cursed Cursor" };
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_window);

        var appWindow = _window.AppWindow;
        appWindow.IsShownInSwitchers = false;
        // No title bar and no border: nothing to drag or resize. Windows still rounds it and draws its outline.
        // (A presenter made here rather than "Presenter is OverlappedPresenter": that type check fails under Native AOT.)
        var presenter = OverlappedPresenter.Create();
        appWindow.SetPresenter(presenter);
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        presenter.SetBorderAndTitleBar(false, false);

        // Layered, for fading the whole window, its acrylic included. Fully transparent until first shown.
        nint ex = Win32.GetWindowLongPtrW(_hwnd, Win32.GWL_EXSTYLE);
        Win32.SetWindowLongPtrW(_hwnd, Win32.GWL_EXSTYLE,
            ex | (nint)(Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_TOPMOST | Win32.WS_EX_LAYERED));
        Win32.SetLayeredWindowAttributes(_hwnd, 0, 0, Win32.LWA_ALPHA);

        // Even without a border and title bar, WinUI keeps a thin dialog frame on the window (and puts it back if
        // the style is changed). It shrank the content, clipping it, and drew faded corners. Answering
        // WM_NCCALCSIZE with "no frame" makes the content fill the whole window.
        Win32.SetWindowSubclass(_hwnd, &NoFrameProc, 1, 0);
        Win32.SetWindowPos(_hwnd, 0, 0, 0, 0, 0,
            Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_FRAMECHANGED);

        int corner = Win32.DWMWCP_ROUND;
        Win32.DwmSetWindowAttribute(_hwnd, Win32.DWMWA_WINDOW_CORNER_PREFERENCE, &corner, sizeof(int));

        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.IsRepeating = false;
        _timer.Tick += (_, _) => Hide();
        _frames = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _frames.Interval = TimeSpan.FromMilliseconds(8); // as often as it can; each frame works out where it should be
        _frames.IsRepeating = true;
        _frames.Tick += (_, _) => OnFrame();

        // The content loads only once the window is shown, so show it once (as a single, still transparent pixel)
        // where it will appear (same display, so same scale); Loaded then presents it.
        var work = WorkAreaAtCursor(out _);
        appWindow.MoveAndResize(new RectInt32(work.X + work.Width / 2, work.Y + work.Height - 1, 1, 1));
        Win32.ShowWindow(_hwnd, Win32.SW_SHOWNOACTIVATE);
    }
}

/// <summary>
/// Acrylic that looks the same whether or not the window is active. The built-in backdrop switches to a flat
/// color for inactive windows, and this window is never active.
/// </summary>
internal sealed partial class AlwaysActiveAcrylic : SystemBackdrop
{
    private DesktopAcrylicController? _controller;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot xamlRoot)
    {
        base.OnTargetConnected(target, xamlRoot);
        var config = GetDefaultSystemBackdropConfiguration(target, xamlRoot);
        config.IsInputActive = true;
        _controller = new DesktopAcrylicController();
        _controller.SetSystemBackdropConfiguration(config);
        _controller.AddSystemBackdropTarget(target);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        base.OnTargetDisconnected(target);
        _controller?.RemoveSystemBackdropTarget(target);
        _controller?.Dispose();
        _controller = null;
    }
}
