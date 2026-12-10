using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation.Peers;

namespace CursedCursor.UI;

internal static class ScreenReader
{
    /// <summary>
    /// Has screen readers (Narrator, NVDA...) read the text, for changes that happen without focus moving,
    /// like a popup appearing or a key combination being recorded. A newer announcement replaces a pending one.
    /// </summary>
    public static void Announce(UIElement source, string text)
    {
        var peer = FrameworkElementAutomationPeer.FromElement(source) ?? FrameworkElementAutomationPeer.CreatePeerForElement(source);
        peer?.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.ImportantMostRecent,
            text, "CursedCursor");
    }

    /// <summary>
    /// Tells screen readers that a live region (an element with a LiveSetting) has new text. Setting the text
    /// alone doesn't: XAML leaves raising the event to the app.
    /// </summary>
    public static void LiveTextChanged(UIElement element)
    {
        var peer = FrameworkElementAutomationPeer.FromElement(element) ?? FrameworkElementAutomationPeer.CreatePeerForElement(element);
        peer?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }
}
