using System.Runtime.CompilerServices;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.UI.ViewManagement;

namespace CursedCursor.UI;

/// <summary>
/// Our own animations. WinUI's built-in ones (page transitions, controls) already follow Windows' "Animation effects"
/// setting; animations an app runs itself don't, so each of them asks <see cref="Enabled"/> first.
/// </summary>
internal static class Motion
{
    private static readonly UISettings SystemSettings = new();

    /// <summary>Off when the user turned off Settings > Accessibility > Visual effects > Animation effects.</summary>
    public static bool Enabled => SystemSettings.AnimationsEnabled;

    // Windows' motion guidance (learn.microsoft.com/windows/apps/design/motion/timing-and-easing and
    // .../signature-experiences/motion): standard durations, and one easing curve per kind of movement.
    public static readonly TimeSpan ShowDuration = TimeSpan.FromMilliseconds(250);
    public static readonly TimeSpan HideDuration = TimeSpan.FromMilliseconds(167);

    /// <summary>
    /// The logo and the tray icon switching between on and off, the same both ways and in both places, since they
    /// change together and side by side.
    /// </summary>
    public static readonly TimeSpan FadeDuration = ShowDuration;

    /// <summary>A cubic Bézier easing curve from (0,0) to (1,1), as in CSS's cubic-bezier().</summary>
    public readonly record struct Curve(double X1, double Y1, double X2, double Y2)
    {
        /// <summary>Progress (0 to 1) at time <paramref name="t"/> (0 to 1).</summary>
        public double Ease(double t)
        {
            if (t <= 0) return 0;
            if (t >= 1) return 1;
            // Find the curve parameter whose x is t (x always grows with it), then return its y.
            double lo = 0, hi = 1, s = t;
            for (int i = 0; i < 30; i++)
            {
                s = (lo + hi) / 2;
                if (Bezier(s, X1, X2) < t) lo = s; else hi = s;
            }
            return Bezier(s, Y1, Y2);
        }

        public KeySpline ToKeySpline() => new() { ControlPoint1 = new(X1, Y1), ControlPoint2 = new(X2, Y2) };

        private static double Bezier(double s, double p1, double p2)
            => 3 * (1 - s) * (1 - s) * s * p1 + 3 * (1 - s) * s * s * p2 + s * s * s;
    }

    /// <summary>"Fast out, slow in": for something appearing.</summary>
    public static readonly Curve Enter = new(0, 0, 0, 1);

    /// <summary>"Slow out, fast in": for something leaving.</summary>
    public static readonly Curve Exit = new(1, 0, 1, 1);

    /// <summary>"Point to point": for something already on screen moving or resizing.</summary>
    public static readonly Curve PointToPoint = new(0.55, 0.55, 0, 1);

    private sealed class State
    {
        public required bool Shown;
        public Storyboard? Storyboard;
    }

    private static readonly ConditionalWeakTable<FrameworkElement, State> States = new();

    /// <summary>
    /// Shows or hides a card in a page. It grows or shrinks into place while fading, so whatever is below it slides
    /// instead of jumping. Asking again midway turns it around from where it is. Only the element's own height is
    /// animated, so a gap that should come and go with it belongs inside it, as padding.
    /// </summary>
    /// <param name="animate">False to change it at once, e.g. while the page is being set up.</param>
    public static void Reveal(FrameworkElement element, bool shown, bool animate = true)
    {
        var state = States.GetValue(element, e => new State { Shown = e.Visibility == Visibility.Visible });
        if (state.Shown == shown) return; // already there, or on its way
        state.Shown = shown;

        // Where it is now, read before the running animation (if any) lets go of it.
        bool visible = element.Visibility == Visibility.Visible;
        double fromHeight = visible ? element.ActualHeight : 0;
        double fromOpacity = visible ? element.Opacity : 0;
        state.Storyboard?.Stop();
        state.Storyboard = null;

        if (!animate || !Enabled || element.XamlRoot == null)
        {
            element.ClearValue(FrameworkElement.MaxHeightProperty);
            element.ClearValue(UIElement.OpacityProperty);
            element.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        double toHeight = 0;
        if (shown)
        {
            element.Visibility = Visibility.Visible;
            double width = element.Parent is FrameworkElement parent ? parent.ActualWidth : element.ActualWidth;
            element.ClearValue(FrameworkElement.MaxHeightProperty);
            element.Measure(new Windows.Foundation.Size(width, double.PositiveInfinity));
            toHeight = element.DesiredSize.Height;
        }
        // Held where it is until the animation starts (see below).
        element.MaxHeight = fromHeight;
        element.Opacity = fromOpacity;

        // The card's height moves what's below it (point to point); the card itself fades in or out.
        var duration = shown ? ShowDuration : HideDuration;
        var storyboard = new Storyboard();
        storyboard.Children.Add(Animation(element, "MaxHeight", fromHeight, toHeight, duration, PointToPoint, dependent: true));
        storyboard.Children.Add(Animation(element, "Opacity", fromOpacity, shown ? 1 : 0, duration, shown ? Enter : Exit, dependent: false));
        storyboard.Completed += (_, _) =>
        {
            if (state.Storyboard != storyboard) return; // turned around meanwhile
            if (!shown) element.Visibility = Visibility.Collapsed;
            // Back to no height limit, so it follows its content again (text rewrapping, etc.).
            storyboard.Stop();
            element.ClearValue(FrameworkElement.MaxHeightProperty);
            element.ClearValue(UIElement.OpacityProperty);
            state.Storyboard = null;
        };
        state.Storyboard = storyboard;

        // A card shown for the first time is laid out and drawn in the next frame, which can take long enough to
        // swallow half the animation in one step. So the animation starts once that frame is done.
        int ticks = 0;
        void Start(object? sender, object e)
        {
            if (++ticks < 2) return;
            CompositionTarget.Rendering -= Start;
            if (state.Storyboard == storyboard) storyboard.Begin();
        }
        CompositionTarget.Rendering += Start;
    }

    private static DoubleAnimationUsingKeyFrames Animation(
        DependencyObject target, string property, double from, double to, TimeSpan duration, Curve curve, bool dependent)
    {
        var animation = new DoubleAnimationUsingKeyFrames { EnableDependentAnimation = dependent };
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = from });
        animation.KeyFrames.Add(new SplineDoubleKeyFrame
        {
            KeyTime = duration,
            Value = to,
            KeySpline = curve.ToKeySpline(),
        });
        Storyboard.SetTarget(animation, target);
        Storyboard.SetTargetProperty(animation, property);
        return animation;
    }
}
