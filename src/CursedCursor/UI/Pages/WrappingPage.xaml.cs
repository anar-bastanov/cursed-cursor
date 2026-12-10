using CursedCursor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;

namespace CursedCursor.UI.Pages;

public sealed partial class WrappingPage : Page
{
    /// <summary>The "Holding the key" dropdown entries, in order.</summary>
    private static readonly HoldMode[] HoldModes = [HoldMode.PauseWhileHeld, HoldMode.OnlyWhileHeld];

    private bool _loading = true; // controls raise change events during InitializeComponent

    public WrappingPage()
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
            HorizontalToggle.IsOn = s.WrapHorizontal;
            VerticalToggle.IsOn = s.WrapVertical;
            HoldModeBox.SelectedIndex = Array.IndexOf(HoldModes, s.WrapHoldMode);
            DragBox.SelectedIndex = (int)s.WhileDragging;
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
        s.WrapHorizontal = HorizontalToggle.IsOn;
        s.WrapVertical = VerticalToggle.IsOn;
        if (HoldModeBox.SelectedIndex >= 0) s.WrapHoldMode = HoldModes[HoldModeBox.SelectedIndex];
        s.WhileDragging = (DragBehavior)Math.Max(0, DragBox.SelectedIndex);
        App.Current.ApplySettings();
    }
}
