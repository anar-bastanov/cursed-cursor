using System.Diagnostics;
using CursedCursor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace CursedCursor.UI;

/// <summary>
/// "Exclude an app" dialog: pick one of the open apps, or type a file name. Typing also filters the list.
/// </summary>
internal static class AppPickerDialog
{
    private sealed record OpenApp(string Exe, string Title);

    /// <returns>The app's file name (like "blender.exe"), or null when cancelled.</returns>
    public static async Task<string?> ShowAsync(XamlRoot root)
    {
        var excluded = App.Current.Settings.ExcludedApps;
        bool IsExcluded(string exe) => excluded.Contains(exe, StringComparer.OrdinalIgnoreCase);
        var openApps = OpenApps();
        var available = openApps.Where(a => !IsExcluded(a.Exe)).ToList();

        var name = new TextBox { PlaceholderText = "Search, or type a file name like blender.exe" };
        AutomationProperties.SetName(name, "App name");
        // Always says what "Add" will add: the app picked in the list, otherwise the name typed.
        var status = new TextBlock { Style = Theme.Style("SecondaryCaptionTextStyle"), TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        // Each app is a card, like the excluded apps on the page. Items have their own 4 px margin; pulled out by
        // that much, the cards line up with the search box.
        var list = new ListView
        {
            SelectionMode = ListViewSelectionMode.Single,
            ItemContainerStyle = Theme.Style("CardListViewItemStyle"),
            Margin = new Thickness(-4, 0, -4, 0),
        };
        var empty = new TextBlock
        {
            Style = Theme.Style("HintTextStyle"),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(16, 12, 16, 12),
        };

        // As tall as all the open apps need, but no taller than fits in the window, so nothing else in the dialog
        // gets pushed out of view. Filtering doesn't change it, so the dialog (centered in the window) doesn't
        // jump around under the search box while typing.
        var listArea = new Grid { Height = ListHeight(root, available.Count) };
        listArea.Children.Add(list);
        listArea.Children.Add(empty);
        void OnRootChanged(XamlRoot sender, XamlRootChangedEventArgs e) => listArea.Height = ListHeight(sender, available.Count);
        root.Changed += OnRootChanged;

        var body = DialogLayout.Body(DialogLayout.Field(name, status), listArea);

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = "Exclude an app",
            Content = body,
            PrimaryButtonText = "Add",
            CloseButtonText = "Cancel",
            Style = Theme.Style("DefaultContentDialogStyle"),
        };

        string? chosen = null;

        void Update()
        {
            chosen = (list.SelectedItem as FrameworkElement)?.Tag as string ?? TypedName(name.Text);
            bool already = chosen != null && IsExcluded(chosen);
            string text =
                chosen == null ? (name.Text.Trim().Length == 0 ? "Pick an app, or type its file name." : "Invalid file name.") :
                already ? $"{chosen} is already excluded." :
                $"Adds {chosen}";
            if (status.Text != text)
            {
                status.Text = text;
                ScreenReader.LiveTextChanged(status);
            }
            bool ready = chosen != null && !already;
            dialog.IsPrimaryButtonEnabled = ready;
            // Only a button that can be pressed is the default (accent, Enter). A disabled default button still
            // flashes its accent color whenever Tab passes over it.
            dialog.DefaultButton = ready ? ContentDialogButton.Primary : ContentDialogButton.None;
        }

        void Filter()
        {
            string query = name.Text.Trim();
            var matches = available
                .Where(a => a.Exe.Contains(query, StringComparison.OrdinalIgnoreCase)
                         || a.Title.Contains(query, StringComparison.OrdinalIgnoreCase))
                .ToList();

            list.Items.Clear();
            foreach (var app in matches) list.Items.Add(MakeRow(app));

            empty.Text =
                openApps.Count == 0 ? "No other apps are open. Type the app's file name above." :
                available.Count == 0 ? "Every open app is already excluded. Type another app's file name above." :
                matches.Count == 0 ? "No open app matches. You can still add it by its file name." :
                "";
            empty.Visibility = matches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        name.TextChanged += (_, _) =>
        {
            Filter(); // also clears the selection: what was typed is now the choice
            Update();
        };
        list.SelectionChanged += (_, _) => Update();
        // Double-clicking an app, or pressing Enter on it, adds it right away. Hide() reports "None", so remember it
        // was a choice. The list item handles Enter itself, so the dialog's default button never sees it.
        bool picked = false;
        void Pick()
        {
            if (list.SelectedItem == null || !dialog.IsPrimaryButtonEnabled) return;
            picked = true;
            dialog.Hide();
        }
        list.DoubleTapped += (_, _) => Pick();
        list.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (e.Key != VirtualKey.Enter) return;
            e.Handled = true;
            Pick();
        }), handledEventsToo: true);

        Filter();
        Update();
        ContentDialogResult result;
        try
        {
            result = await dialog.ShowAsync();
        }
        finally
        {
            root.Changed -= OnRootChanged;
        }
        return result == ContentDialogResult.Primary || picked ? chosen : null;
    }

    /// <summary>
    /// Enough for every app (each row is a two-line card and a gap), or for the "nothing here" message when there
    /// are none. At most the window's height minus everything else in the dialog (its title, the search box and
    /// status, the buttons and the margins around them), and never more than about five rows.
    /// </summary>
    private static double ListHeight(XamlRoot root, int apps)
    {
        double wanted = apps == 0 ? EmptyHeight : apps * RowHeight - RowGap;
        double room = Math.Max(root.Size.Height - DialogChrome, EmptyHeight);
        return Math.Min(Math.Max(wanted, EmptyHeight), Math.Min(room, MaxListHeight));
    }
    private const double RowHeight = 56, RowGap = 4, EmptyHeight = 72, MaxListHeight = 280, DialogChrome = 240;

    /// <summary>The file name the user typed, or null if it can't be one. A pasted path is fine.</summary>
    private static string? TypedName(string text)
    {
        string trimmed = text.Trim().Trim('"').Trim();
        if (trimmed.Length == 0) return null;
        string fileName = Path.GetFileName(trimmed);
        return AppSettings.IsAppName(fileName) ? AppSettings.ToExeName(fileName) : null;
    }

    private static FrameworkElement MakeRow(OpenApp app)
    {
        var row = new StackPanel { Padding = new Thickness(0, 8, 0, 8), Tag = app.Exe };
        AutomationProperties.SetName(row, $"{app.Exe}, {app.Title}"); // read for the list item
        row.Children.Add(new TextBlock { Text = app.Exe, Style = Theme.Style("BodyStrongTextBlockStyle") });
        row.Children.Add(new TextBlock
        {
            Style = Theme.Style("SecondaryCaptionTextStyle"),
            Text = app.Title,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        return row;
    }

    /// <summary>Apps with a window, which is what the user can recognize, sorted by file name.</summary>
    private static List<OpenApp> OpenApps()
    {
        var apps = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.Id == Environment.ProcessId || p.MainWindowHandle == 0) continue;
                    string exe = p.ProcessName + ".exe";
                    apps.TryAdd(exe, string.IsNullOrWhiteSpace(p.MainWindowTitle) ? exe : p.MainWindowTitle);
                }
                catch (InvalidOperationException)
                {
                    // exited while we looked at it
                }
            }
        }
        return apps.Select(a => new OpenApp(a.Key, a.Value)).ToList();
    }
}
