using Microsoft.UI.Xaml;

namespace CursedCursor.UI;

/// <summary>
/// Style lookup for UI built in code. Code never resolves brushes directly: a brush looked up once would stay
/// stuck on the theme/accent of that moment. Styles in App.xaml use {ThemeResource} and update live.
/// </summary>
internal static class Theme
{
    public static Style Style(string key) =>
        Find(Application.Current.Resources, key) as Style ?? throw new KeyNotFoundException($"Style '{key}' not found");

    private static object? Find(ResourceDictionary d, string key)
    {
        if (d.ContainsKey(key)) return d[key];
        foreach (var merged in d.MergedDictionaries)
            if (Find(merged, key) is { } found) return found;
        return null;
    }
}
