using CursedCursor.Core;
using CursedCursor.Native;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Windows.Foundation;
using Windows.Graphics;

namespace CursedCursor.Shell;

/// <summary>
/// The tray icon's right-click menu, as a WinUI MenuFlyout so it matches the settings window (Fluent style,
/// light/dark, accent color). A flyout needs a XAML window to belong to, so it's hosted by an invisible,
/// topmost window at the cursor. The menu's popups are owned by that window, so Windows keeps them above it,
/// which also puts them above the taskbar's hidden-icons panel.
/// The items are rebuilt every time it opens, and kept in sync while it's open (e.g. when a shortcut toggles something).
/// </summary>
public sealed class TrayMenu
{
    private readonly App _app;
    private Window? _host;
    private nint _hwnd;
    private MenuFlyout? _flyout;

    // Items of the open menu and how to refresh each one, so the menu follows changes made while it's open.
    private readonly List<Action> _syncers = [];

    public TrayMenu(App app) => _app = app;

    public void Show(int x, int y)
    {
        EnsureHost();
        _flyout?.Hide();

        // The host must be the active window so the menu gets keyboard focus and closes when you click elsewhere.
        _host!.AppWindow.Move(new PointInt32(x, y));
        _host.Activate();
        Win32.SetWindowPos(_hwnd, Win32.HWND_TOPMOST, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE);
        Win32.SetForegroundWindow(_hwnd);

        var flyout = _flyout = Build();
        _app.StateChanged += Sync;
        flyout.Closed += (_, _) =>
        {
            _app.StateChanged -= Sync;
            // A menu replaced by a newer one may report closing after that one opened: leave the host to it.
            if (_flyout == flyout) Win32.ShowWindow(_hwnd, Win32.SW_HIDE);
        };

        // The very first time, the host's content isn't loaded yet and a flyout can't open without a XamlRoot.
        var root = (FrameworkElement)_host.Content;
        if (root.IsLoaded) Open();
        else root.Loaded += OnLoaded;

        void OnLoaded(object sender, RoutedEventArgs e)
        {
            root.Loaded -= OnLoaded;
            if (_flyout == flyout) Open();
        }

        void Open() => flyout.ShowAt(root, new FlyoutShowOptions
        {
            Position = new Point(0, 0),
            ShowMode = FlyoutShowMode.Standard,
        });
    }

    // Every item has an icon: WinUI puts icons in their own column next to the checkmarks, so an item without
    // one would leave a gap and misalign the labels.
    private MenuFlyout Build()
    {
        _syncers.Clear();
        var flyout = new MenuFlyout { ShouldConstrainToRootBounds = false };
        var items = flyout.Items;

        items.Add(Item("Settings", HotkeyAction.OpenSettings.Glyph(), _app.ShowSettings, HotkeyAction.OpenSettings));
        items.Add(new MenuFlyoutSeparator());

        items.Add(Toggle("Enabled", () => _app.Settings.Enabled, HotkeyAction.ToggleEnabled));
        items.Add(new MenuFlyoutSeparator());
        items.Add(Toggle("Horizontal wrap", () => _app.Settings.WrapHorizontal, HotkeyAction.ToggleHorizontal));
        items.Add(Toggle("Vertical wrap", () => _app.Settings.WrapVertical, HotkeyAction.ToggleVertical));
        items.Add(Toggle("Axis lock", () => _app.Settings.AxisLock, HotkeyAction.ToggleAxisLock));
        items.Add(new MenuFlyoutSeparator());

        items.Add(StartupSubmenu());
        if (!StartupManager.IsElevated)
            items.Add(Item("Restart as administrator", "\uE7EF", _app.RestartElevated)); // admin shield
        items.Add(new MenuFlyoutSeparator());

        // Last and on its own, away from everything else, so it isn't clicked by accident.
        items.Add(Item("Exit", "\uF3B1", _app.Shutdown)); // sign out (door)

        UseMousePadding(items);
        return flyout;
    }

    /// <summary>
    /// WinUI spaces items out for touch until it has seen the mouse in this window, so a freshly opened tray menu
    /// came out taller than later ones. Mouse spacing, set on each item, makes every opening the same.
    /// </summary>
    private static void UseMousePadding(IList<MenuFlyoutItemBase> items)
    {
        foreach (var item in items)
        {
            if (item is MenuFlyoutItem or MenuFlyoutSubItem) ((Control)item).Padding = MousePadding;
            if (item is MenuFlyoutSubItem sub) UseMousePadding(sub.Items);
        }
    }

    /// <summary>WinUI's MenuFlyoutItemThemePaddingNarrow: the spacing it uses after mouse or keyboard input.</summary>
    private static readonly Thickness MousePadding = new(11, 4, 11, 7);

    private MenuFlyoutSubItem StartupSubmenu()
    {
        var sub = new MenuFlyoutSubItem { Text = "Start with Windows", Icon = new FontIcon { Glyph = "\uE7B5" } };
        foreach (var (mode, text) in new[]
                 {
                     (StartupMode.Off, "Off"),
                     (StartupMode.Normal, "On"),
                     (StartupMode.Elevated, "On, as administrator"),
                 })
        {
            var item = new RadioMenuFlyoutItem { Text = text, GroupName = "startup", IsChecked = _app.Startup == mode };
            _syncers.Add(() => item.IsChecked = _app.Startup == mode);
            item.Click += async (_, _) =>
            {
                if (mode == _app.Startup) return;
                // Like the other items, success shows only as the new checkmark. A failure (e.g. the administrator
                // prompt was declined) would otherwise go unnoticed now that the menu is closed.
                if (await _app.SetStartupAsync(mode) is { } error)
                    _app.Indicator.Show("\uE7BA", "Start with Windows wasn't changed", error, IndicatorTone.Warning);
            };
            sub.Items.Add(item);
        }
        return sub;
    }

    private MenuFlyoutItem Item(string text, string glyph, Action click, HotkeyAction? shortcut = null)
    {
        var item = new MenuFlyoutItem
        {
            Text = text,
            Icon = new FontIcon { Glyph = glyph },
            KeyboardAcceleratorTextOverride = shortcut is { } a ? ShortcutText(a) : "",
        };
        if (shortcut is { } action) _syncers.Add(() => item.KeyboardAcceleratorTextOverride = ShortcutText(action));
        item.Click += (_, _) => click();
        return item;
    }

    private ToggleMenuFlyoutItem Toggle(string text, Func<bool> isChecked, HotkeyAction action)
    {
        var item = new ToggleMenuFlyoutItem
        {
            Text = text,
            Icon = new FontIcon { Glyph = action.Glyph() },
            IsChecked = isChecked(),
            KeyboardAcceleratorTextOverride = ShortcutText(action),
        };
        _syncers.Add(() =>
        {
            item.IsChecked = isChecked();
            item.KeyboardAcceleratorTextOverride = ShortcutText(action);
        });
        item.Click += (_, _) => _app.Toggle(action, fromHotkey: false);
        return item;
    }

    /// <summary>Something changed while the menu is open: refresh checkmarks, the startup choice and shortcut texts.</summary>
    private void Sync()
    {
        foreach (var sync in _syncers) sync();
    }

    /// <summary>The shortcut shown next to an item, or nothing if it's unset or currently doesn't work.</summary>
    private string ShortcutText(HotkeyAction action)
    {
        var sc = _app.Settings.Shortcuts.Get(action);
        return sc.IsEmpty || _app.Tray.UnavailableHotkeys.Contains(action) ? "" : sc.Compact;
    }

    private void EnsureHost()
    {
        if (_host != null) return;

        _host = new Window { Content = new Grid(), Title = "Cursed Cursor menu" };
        _hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_host);

        var appWindow = _host.AppWindow;
        appWindow.IsShownInSwitchers = false;
        // Made here rather than "Presenter is OverlappedPresenter": that type check fails under Native AOT.
        var presenter = OverlappedPresenter.Create();
        appWindow.SetPresenter(presenter);
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsResizable = false;
        presenter.IsMaximizable = false;
        presenter.IsMinimizable = false;
        appWindow.Resize(new SizeInt32(1, 1));

        // Windows enforces a minimum window size, so the host can't be truly 1×1. Make it fully transparent instead.
        nint ex = Win32.GetWindowLongPtrW(_hwnd, Win32.GWL_EXSTYLE);
        Win32.SetWindowLongPtrW(_hwnd, Win32.GWL_EXSTYLE, ex | (nint)(Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_LAYERED));
        Win32.SetLayeredWindowAttributes(_hwnd, 0, 0, Win32.LWA_ALPHA);

        // Clicking anywhere outside closes the menu.
        _host.Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated) _flyout?.Hide();
        };
    }
}
