using CursedCursor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Navigation;

namespace CursedCursor.UI.Pages;

public sealed partial class AxisLockPage : Page
{
    /// <summary>The "Holding the key" dropdown entries, in order.</summary>
    private static readonly HoldMode[] HoldModes = [HoldMode.OnlyWhileHeld, HoldMode.PauseWhileHeld];

    private bool _loading = true; // controls raise change events during InitializeComponent

    public AxisLockPage()
    {
        InitializeComponent();
        NavigationCacheMode = NavigationCacheMode.Required; // keep the page (and its state) when switching away
        ThresholdSlider.Minimum = AppSettings.MinAxisLockThreshold;
        ThresholdSlider.Maximum = AppSettings.MaxAxisLockThreshold;
        Loaded += (_, _) => { App.Current.StateChanged += Load; Load(); };
        Unloaded += (_, _) => App.Current.StateChanged -= Load;
    }

    private void Load()
    {
        _loading = true;
        try
        {
            var s = App.Current.Settings;
            LockToggle.IsOn = s.AxisLock;
            HoldModeBox.SelectedIndex = Array.IndexOf(HoldModes, s.AxisLockHoldMode);
            DiagonalsToggle.IsOn = s.AxisLockDiagonals;
            ThresholdSlider.Value = s.AxisLockThreshold;
            ThresholdText.Text = $"{s.AxisLockThreshold} px";

            RepickBox.SelectedIndex = Array.IndexOf(AppSettings.AxisLockRepickChoices, s.AxisLockRepickMs); // always one of them (Normalize)
        }
        finally
        {
            _loading = false;
        }
    }

    private void OnSliderChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_loading) return;
        ThresholdText.Text = $"{(int)e.NewValue} px";
        OnChanged(sender, e);
    }

    private void OnChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var s = App.Current.Settings;
        s.AxisLock = LockToggle.IsOn;
        if (HoldModeBox.SelectedIndex >= 0) s.AxisLockHoldMode = HoldModes[HoldModeBox.SelectedIndex];
        s.AxisLockDiagonals = DiagonalsToggle.IsOn;
        s.AxisLockThreshold = (int)ThresholdSlider.Value;
        if (RepickBox.SelectedIndex >= 0) s.AxisLockRepickMs = AppSettings.AxisLockRepickChoices[RepickBox.SelectedIndex];
        App.Current.ApplySettings();
    }
}
