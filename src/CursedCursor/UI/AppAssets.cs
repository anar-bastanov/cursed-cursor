using CursedCursor.Core;
using Microsoft.UI.Xaml.Media.Imaging;

namespace CursedCursor.UI;

/// <summary>
/// The app's logo and icons, made by tools\make-icons.ps1: one folder per <see cref="IconColor"/>, and the gray "off"
/// ones shared by all colors. The gray logo is only used where the state matters (the General page; the tray icon has
/// its own files). The window, taskbar and About page always show the colored one.
/// </summary>
internal static class AppAssets
{
    private static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Assets", "Icons");
    private static readonly Dictionary<IconColor, BitmapImage> s_logos = [];
    private static BitmapImage? s_logoOff;

    private static string ColorFolder(IconColor color) => Path.Combine(Folder, color.ToString());
    private static string LogoPath(IconColor color) => Path.Combine(ColorFolder(color), "Logo.png");
    private static string LogoOffPath => Path.Combine(Folder, "LogoOff.png");

    public static BitmapImage Logo(IconColor color)
    {
        if (!s_logos.TryGetValue(color, out var logo))
            s_logos[color] = logo = new BitmapImage(new Uri(LogoPath(color)));
        return logo;
    }

    public static BitmapImage LogoOff => s_logoOff ??= new BitmapImage(new Uri(LogoOffPath));

    /// <summary>The settings window's icon: its title bar, taskbar button and Alt+Tab.</summary>
    public static string WindowIcon(IconColor color) => Path.Combine(ColorFolder(color), "Window.ico");

    /// <summary>The tray icon from on (first) to off (last), with the steps of its fade in between.</summary>
    public static string[] TrayIcons(IconColor color)
    {
        string dir = ColorFolder(color);
        return
        [
            Path.Combine(dir, "TrayOn.ico"),
            .. Enumerable.Range(1, TrayFadeSteps).Select(i => Path.Combine(dir, $"TrayFade{i}.ico")),
            Path.Combine(Folder, "TrayOff.ico"),
        ];
    }

    private const int TrayFadeSteps = 5; // $fadeSteps in make-icons.ps1

    /// <summary>
    /// Every file above that isn't there, as paths within the app's folder. Checked before starting, since without
    /// them the tray icon (the way into the app) would be blank or missing.
    /// </summary>
    public static List<string> MissingFiles()
    {
        var files = new List<string> { LogoOffPath };
        foreach (var color in Enum.GetValues<IconColor>())
        {
            files.Add(LogoPath(color));
            files.Add(WindowIcon(color));
            files.AddRange(TrayIcons(color));
        }
        return files.Distinct().Where(f => !File.Exists(f))
            .Select(f => Path.GetRelativePath(AppContext.BaseDirectory, f)).ToList();
    }
}
