using CursedCursor.Core;
using CursedCursor.Native;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace CursedCursor.UI;

/// <summary>
/// "Press a shortcut" dialog. It records every key, including Tab, so its buttons can't be reached with the
/// keyboard; instead Enter, Esc and Delete on their own (no modifiers) save, cancel and remove, and the dialog
/// says so. Focus starts on the keys box, where the keys go. Our own global shortcuts are paused while it's open,
/// so pressing an existing one records it instead of triggering it.
/// </summary>
internal static class ShortcutDialog
{
    /// <returns>The new shortcut (<see cref="Shortcut.None"/> when cleared), or null when cancelled.</returns>
    public static async Task<Shortcut?> ShowAsync(XamlRoot root, HotkeyAction action)
    {
        var app = App.Current;
        bool hold = action.IsHold();
        var current = app.Settings.Shortcuts.Get(action);
        var pending = Shortcut.None;

        var preview = new Border
        {
            Style = Theme.Style("KeyCapAreaStyle"),
            MinHeight = 76,
            Padding = new Thickness(16),
            CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(1),
        };
        // Read out together with the keys, in Render.
        var status = new InfoBar { IsClosable = false, IsOpen = true, Visibility = Visibility.Collapsed };
        var hint = new TextBlock
        {
            Style = Theme.Style("SecondaryTextStyle"),
            Text = hold
                ? "Press the keys to hold, like Right Ctrl or Alt+Q. Keys used for typing need Ctrl, Alt or Win. Left and right modifiers count as different keys."
                : "Press the new shortcut, like Ctrl+Alt+H. Keys used for typing need Ctrl, Alt or Win.",
        };
        const string commands = "Enter saves, Esc cancels, Delete removes the shortcut.";
        // Shown in the empty box, where it applies, rather than making the hint above even longer.
        const string mouseTip = "Or click here with the middle or a side mouse button.";
        var commandsText = new TextBlock { Style = Theme.Style("SecondaryCaptionTextStyle"), Text = commands, TextWrapping = TextWrapping.Wrap };

        // Focusable, so the keyboard focus (and its outline) is on the box the keys go to, not on a button.
        var keysBox = new ContentControl
        {
            Content = preview,
            IsTabStop = true,
            UseSystemFocusVisuals = true,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            CornerRadius = new CornerRadius(8),
        };
        AutomationProperties.SetHelpText(keysBox, hint.Text + " " + (hold ? mouseTip + " " : "") + commands);

        var body = DialogLayout.Body(hint, keysBox, status, commandsText);

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = action.Title(),
            Content = body,
            PrimaryButtonText = "Save",
            SecondaryButtonText = current.IsEmpty ? "" : "Remove",
            CloseButtonText = "Cancel",
            DefaultButton = ContentDialogButton.None,
            Style = Theme.Style("DefaultContentDialogStyle"),
        };

        UIElement Waiting()
        {
            var panel = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            panel.Children.Add(new TextBlock
            {
                Style = Theme.Style("TertiaryTextStyle"),
                Text = "Waiting for keys…",
                FontSize = 16,
                HorizontalAlignment = HorizontalAlignment.Center,
            });
            if (hold)
            {
                panel.Children.Add(new TextBlock
                {
                    Style = Theme.Style("HintTextStyle"),
                    Text = mouseTip,
                    Margin = new Thickness(0),
                    TextAlignment = TextAlignment.Center,
                });
            }
            return panel;
        }

        void Render()
        {
            preview.Child = pending.IsEmpty ? Waiting() : KeyCaps.Build(pending.Parts(), large: true, accent: true);

            var (severity, message) = Validate(action, pending);
            if (message != null)
            {
                status.Severity = severity;
                status.Message = message;
            }
            Motion.Reveal(status, message != null); // keeps the last message while it fades away
            dialog.IsPrimaryButtonEnabled = severity == InfoBarSeverity.Success;
            AutomationProperties.SetName(keysBox, pending.IsEmpty ? "Keys: none yet" : $"Keys: {pending.Display}");
            // In a small window the dialog scrolls; make sure the verdict isn't left below the visible part.
            if (message != null) status.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = false });
            if (!pending.IsEmpty) ScreenReader.Announce(preview, message != null ? $"{pending.Display}. {message}" : pending.Display);
        }

        // Chosen with Enter or Delete; Hide() reports "None", so remember which.
        bool saved = false, removed = false;
        dialog.Opened += (_, _) => keysBox.Focus(FocusState.Programmatic);

        dialog.PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            int vk = (int)e.Key;
            if (vk is 0xE7 or 0xFF) return; // VK_PACKET / unknown
            if (vk is Win32.VK_RETURN or Win32.VK_ESCAPE or Win32.VK_DELETE && CurrentMods(sides: false) == Mods.None)
            {
                // Delete with nothing set has nothing to remove, so it just closes, like Esc.
                saved = vk == Win32.VK_RETURN && dialog.IsPrimaryButtonEnabled;
                removed = vk == Win32.VK_DELETE && !current.IsEmpty;
                if (vk != Win32.VK_RETURN || saved) dialog.Hide();
                return;
            }
            pending = new Shortcut(CurrentMods(sides: hold), KeyNames.IsModifierKey(vk) ? 0 : vk);
            Render();
        };

        if (hold)
        {
            preview.PointerPressed += (_, e) =>
            {
                var props = e.GetCurrentPoint(preview).Properties;
                int vk = props.IsXButton1Pressed ? Win32.VK_XBUTTON1
                    : props.IsXButton2Pressed ? Win32.VK_XBUTTON2
                    : props.IsMiddleButtonPressed ? Win32.VK_MBUTTON
                    : 0;
                if (vk == 0) return;
                e.Handled = true;
                pending = new Shortcut(CurrentMods(sides: true), vk);
                Render();
            };
        }

        app.SuspendHotkeys();
        try
        {
            Render();
            var result = await dialog.ShowAsync();
            if (saved) return pending;
            if (removed) return Shortcut.None;
            return result switch
            {
                ContentDialogResult.Primary => pending,
                ContentDialogResult.Secondary => Shortcut.None,
                _ => null,
            };
        }
        finally
        {
            app.ResumeHotkeys();
        }
    }

    /// <summary>
    /// Modifiers held right now. Hold shortcuts record the exact side (Right Shift); press shortcuts can't use
    /// sides (RegisterHotKey treats both the same), so they record plain Shift.
    /// </summary>
    private static Mods CurrentMods(bool sides)
    {
        static bool Down(int vk) => Win32.GetKeyState(vk) < 0;
        Mods m = Mods.None;
        if (Down(Win32.VK_LWIN) || Down(Win32.VK_RWIN)) m |= Mods.Win;
        if (sides)
        {
            if (Down(Win32.VK_LCONTROL)) m |= Mods.LeftCtrl;
            if (Down(Win32.VK_RCONTROL)) m |= Mods.RightCtrl;
            if (Down(Win32.VK_LMENU)) m |= Mods.LeftAlt;
            if (Down(Win32.VK_RMENU)) m |= Mods.RightAlt;
            if (Down(Win32.VK_LSHIFT)) m |= Mods.LeftShift;
            if (Down(Win32.VK_RSHIFT)) m |= Mods.RightShift;
        }
        else
        {
            if (Down(Win32.VK_CONTROL)) m |= Mods.Ctrl;
            if (Down(Win32.VK_MENU)) m |= Mods.Alt;
            if (Down(Win32.VK_SHIFT)) m |= Mods.Shift;
        }
        return m;
    }

    /// <summary>
    /// Short on purpose: the hint above the keys already gives the rules. Only a clash says more, since the
    /// rules can't tell the user what else uses the keys.
    /// </summary>
    private static (InfoBarSeverity, string?) Validate(HotkeyAction action, Shortcut sc)
    {
        if (sc.IsEmpty) return (InfoBarSeverity.Informational, null);
        var app = App.Current;
        bool hold = action.IsHold();

        if (sc.Problem(hold) != null)
            return (InfoBarSeverity.Error, hold ? "Invalid hold key." : "Invalid shortcut.");

        foreach (var other in HotkeyActions.All)
        {
            if (other != action && app.Settings.Shortcuts.Get(other).Overlaps(sc) && !ShortcutSettings.CanShare(action, other))
                return (InfoBarSeverity.Error, $"Already used for “{other.Title()}”.");
        }

        if (!hold && !app.Tray.IsHotkeyAvailable(sc))
            return (InfoBarSeverity.Error, "Already used by another app.");

        return (InfoBarSeverity.Success, "Ready to save.");
    }
}
