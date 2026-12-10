using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace CursedCursor.UI;

/// <summary>
/// The dropdown used in setting cards: a ComboBox whose list opens lined up with it, and that leaves the mouse wheel
/// to the page.
/// </summary>
public partial class SettingComboBox : ComboBox
{
    public SettingComboBox()
    {
        DefaultStyleKey = typeof(ComboBox);

        // While its list is open, a ComboBox shows no selected item and shrinks to its minimum width. Sitting at the
        // card's right edge, its left edge would then move right, and the list (which opens from the box's left edge)
        // with it. Holding the width keeps the list lined up with the box, as in Windows Settings.
        DropDownOpened += (_, _) => Width = ActualWidth;
        DropDownClosed += (_, _) => Width = double.NaN;
    }

    // A closed ComboBox that has keyboard focus (as it keeps after being used) steps through its options on the mouse
    // wheel and keeps the page from scrolling, so scrolling the page with the pointer over it would change the setting
    // instead. Here a closed box lets the page scroll. The arrow keys still change it, and an open list still scrolls.
    protected override void OnPointerWheelChanged(PointerRoutedEventArgs e)
    {
        if (IsDropDownOpen) base.OnPointerWheelChanged(e);
    }
}
