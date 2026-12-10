using System.Runtime.InteropServices;
using CursedCursor.Core;
using CursedCursor.Native;
using CursedCursor.Shell;
using CursedCursor.UI.Pages;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using Windows.Graphics;

namespace CursedCursor.UI;

public sealed partial class SettingsWindow : Window
{
    // Sizes in device-independent pixels (scaled by the monitor's DPI).
    private const int DefaultWidth = 1000, DefaultHeight = 720;
    private const int MinWidth = 480, MinHeight = 420;
    private const double MaxContentWidth = 1000;

    private bool _expanded = true;

    private readonly nint _hwnd;

    public SettingsWindow()
    {
        InitializeComponent();
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);

        // The app's identity: always the colored icon (only the tray and the General page show the on/off state).
        ShowIcon();
        App.Current.StateChanged += ShowIcon;
        Closed += (_, _) => App.Current.StateChanged -= ShowIcon;
        if (StartupManager.IsElevated) AppTitleBar.Subtitle = "Administrator";

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;

        MinimumSize.Attach(_hwnd, MinWidth, MinHeight);
        SizeAndCenter();
        AppWindow.Closing += OnClosing;

        Activated += (_, e) =>
        {
            if (e.WindowActivationState != WindowActivationState.Deactivated) App.Current.OnSettingsWindowActivated();
        };

        Nav.SelectedItem = Nav.MenuItems[0];
    }

    /// <summary>Switches to a page, as if its item in the list was picked.</summary>
    public void ShowPage(SettingsPage page)
    {
        string tag = page.ToString().ToLowerInvariant();
        Nav.SelectedItem = Nav.MenuItems.OfType<NavigationViewItem>().First(i => (string)i.Tag == tag);
    }

    private IconColor? _iconColor;

    /// <summary>The icon in the chosen color, in the title bar and for the taskbar and Alt+Tab.</summary>
    private void ShowIcon()
    {
        var color = App.Current.Settings.IconColor;
        if (color == _iconColor) return;
        _iconColor = color;
        AppWindow.SetIcon(AppAssets.WindowIcon(color));
        AppTitleBar.IconSource = new ImageIconSource { ImageSource = AppAssets.Logo(color) };
    }

    private bool _closing;

    /// <summary>
    /// Closing tears the content down before the window goes, which would show black for a moment. Hide the window
    /// first, which Windows animates out with its content intact, then close it.
    /// </summary>
    private void OnClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_closing) return;
        _closing = true;
        args.Cancel = true;
        AppWindow.Hide();
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, Close);
    }

    private bool _shown;

    public void BringToFront()
    {
        // WinUI shows a new window before drawing anything in it, so Windows' open animation would fade in a black
        // rectangle (microsoft-ui-xaml#10259). Showing it the first time at low priority, after WinUI's first layout
        // and render pass, is the workaround from microsoft-ui-xaml#7892: the window opens with its content.
        if (!_shown)
        {
            _shown = true;
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, BringToFront);
            return;
        }
        // Win32 rather than "Presenter is OverlappedPresenter", a type check that fails under Native AOT.
        if (Win32.IsIconic(_hwnd)) Win32.ShowWindow(_hwnd, Win32.SW_RESTORE);
        Activate();
        Win32.SetForegroundWindow(_hwnd);
    }

    private unsafe void SizeAndCenter()
    {
        // Open on the monitor the cursor is on, at that monitor's scaling.
        POINT pt;
        Win32.GetCursorPos(&pt);
        var area = DisplayArea.GetFromPoint(new PointInt32(pt.X, pt.Y), DisplayAreaFallback.Primary).WorkArea;
        uint dpiX = 96, dpiY;
        Win32.GetDpiForMonitor(Win32.MonitorFromPoint(pt, Win32.MONITOR_DEFAULTTONEAREST), Win32.MDT_EFFECTIVE_DPI, &dpiX, &dpiY);
        double scale = dpiX / 96.0;

        int w = Math.Min((int)(DefaultWidth * scale), area.Width - 32);
        int h = Math.Min((int)(DefaultHeight * scale), area.Height - 32);

        // Left on "Auto", NavigationView starts out narrow and then animates its menu open as the window appears.
        // Start in the layout this size calls for, and let it switch by itself from then on.
        bool wide = w / scale >= Nav.ExpandedModeThresholdWidth;
        Nav.PaneDisplayMode = wide ? NavigationViewPaneDisplayMode.Left : NavigationViewPaneDisplayMode.LeftMinimal;
        Nav.Loaded += (_, _) => Nav.PaneDisplayMode = NavigationViewPaneDisplayMode.Auto;
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h));
    }

    /// <summary>
    /// Wide: pane always open, no hamburger, roomy margins. Narrow: hamburger in the title bar opens the pane
    /// over the page, tighter margins. Same as the Settings app.
    /// </summary>
    private void OnNavDisplayModeChanged(NavigationView sender, NavigationViewDisplayModeChangedEventArgs args)
    {
        _expanded = args.DisplayMode == NavigationViewDisplayMode.Expanded;
        AppTitleBar.IsPaneToggleButtonVisible = !_expanded;
        Nav.IsPaneOpen = _expanded; // don't carry an open overlay pane over into the other layout
        ApplyMargins();
    }

    /// <summary>
    /// When the window widens while the narrow-layout menu is open, NavigationView closes the pane after switching
    /// to the wide layout. Reopen it there; reopening (instead of cancelling the close) also drops the overlay look.
    /// </summary>
    private void OnNavPaneClosed(NavigationView sender, object args)
    {
        if (_expanded) DispatcherQueue.TryEnqueue(() => Nav.IsPaneOpen = true);
    }

    private void OnContentSizeChanged(object sender, SizeChangedEventArgs e) => ApplyMargins();

    /// <summary>
    /// Side margins for both the page title and the page: the minimum for the current layout, growing so the
    /// content never gets wider than <see cref="MaxContentWidth"/> (it stays centered on very wide windows).
    /// </summary>
    private void ApplyMargins()
    {
        double min = _expanded ? 40 : 24;
        double side = Math.Max(min, (ContentRoot.ActualWidth - MaxContentWidth) / 2);
        PageTitle.Margin = new Thickness(side, _expanded ? 20 : 12, side, 16);
        if (PageScroller(PageHost.Content) is { } scroller) scroller.Padding = new Thickness(side, 0, side, 0);
    }

    /// <summary>
    /// Puts each page in a scroller of its own the first time it's shown (pages are kept, so once), and starts it at
    /// the top. With one scroller around the frame, going back to the top would also move the page that is still
    /// fading out, which then jumps to its top just before the new page slides in.
    /// </summary>
    private void OnPageNavigated(object sender, NavigationEventArgs e)
    {
        if (e.Content is not Page page) return;
        if (page.Content is not ScrollViewer scroller)
        {
            var body = page.Content;
            page.Content = null;
            scroller = new ScrollViewer
            {
                HorizontalScrollMode = ScrollMode.Disabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = body,
            };
            page.Content = scroller;
        }
        scroller.ChangeView(null, 0, null, disableAnimation: true);
        ApplyMargins();
    }

    // The side margins go inside the scroller, so its scroll bar stays at the window's edge.
    private static ScrollViewer? PageScroller(object? content) => (content as Page)?.Content as ScrollViewer;

    private void OnPaneToggleRequested(TitleBar sender, object args) => Nav.IsPaneOpen = !Nav.IsPaneOpen;

    private void OnNavSelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (args.SelectedItem is not NavigationViewItem item) return;
        var page = (string)item.Tag switch
        {
            "general" => typeof(GeneralPage),
            "wrapping" => typeof(WrappingPage),
            "axislock" => typeof(AxisLockPage),
            "exceptions" => typeof(ExceptionsPage),
            "displays" => typeof(DisplaysPage),
            _ => typeof(AboutPage),
        };
        PageTitle.Text = (string)item.Content;
        // The page the window opens on (also one picked before it's shown, like About from a notification) is simply
        // there; later ones slide in.
        PageHost.Navigate(page, null, _shown ? new EntranceNavigationTransitionInfo() : new SuppressNavigationTransitionInfo());
        if (Nav.DisplayMode != NavigationViewDisplayMode.Expanded) Nav.IsPaneOpen = false; // picked a page: close the overlay
    }

    /// <summary>
    /// Enforces a minimum window size via WM_GETMINMAXINFO, scaled to the window's current DPI so it stays
    /// right when the window moves between monitors with different scaling.
    /// </summary>
    private static unsafe class MinimumSize
    {
        private static readonly Dictionary<nint, (int W, int H)> s_sizes = [];

        public static void Attach(nint hwnd, int minWidthDip, int minHeightDip)
        {
            s_sizes[hwnd] = (minWidthDip, minHeightDip);
            Win32.SetWindowSubclass(hwnd, &SubclassProc, 1, 0);
        }

        [UnmanagedCallersOnly]
        private static nint SubclassProc(nint hwnd, uint msg, nint wParam, nint lParam, nuint id, nuint refData)
        {
            if (msg == Win32.WM_GETMINMAXINFO && s_sizes.TryGetValue(hwnd, out var min))
            {
                double scale = Win32.GetDpiForWindow(hwnd) / 96.0;
                var info = (MINMAXINFO*)lParam;
                info->ptMinTrackSize.X = (int)(min.W * scale);
                info->ptMinTrackSize.Y = (int)(min.H * scale);
            }
            else if (msg == Win32.WM_DESTROY)
            {
                s_sizes.Remove(hwnd);
            }
            return Win32.DefSubclassProc(hwnd, msg, wParam, lParam);
        }
    }
}
