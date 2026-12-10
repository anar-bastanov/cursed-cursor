using System.Reflection;

namespace CursedCursor.Core;

/// <summary>Facts about this build, from the project file, so each is written in one place.</summary>
internal static class AppInfo
{
    private static readonly Assembly Assembly = typeof(AppInfo).Assembly;

    /// <summary>The &lt;Version&gt; from the project file, e.g. "1.2.0".</summary>
    public static string Version { get; } = ReadVersion();

    /// <summary><see cref="Version"/> as numbers, for comparing with releases.</summary>
    public static Version ParsedVersion { get; } = ParseVersion();

    // A test build like "1.3.0-beta" counts as 1.3.0, not as no version (which every release would be newer than).
    private static Version ParseVersion()
    {
        int dash = Version.IndexOf('-');
        return System.Version.TryParse(dash > 0 ? Version[..dash] : Version, out var v) ? v : new Version(0, 0, 0);
    }

    /// <summary>The project page (RepositoryUrl), e.g. "https://github.com/owner/name".</summary>
    public static string RepositoryUrl { get; } = Metadata("RepositoryUrl");

    /// <summary>The license (PackageLicenseExpression), e.g. "MIT".</summary>
    public static string License { get; } = Metadata("License");

    /// <summary>The page of the newest release, where the app is downloaded.</summary>
    public static string LatestReleaseUrl => $"{RepositoryUrl}/releases/latest";

    private static string Metadata(string key)
        => Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == key)?.Value ?? "";

    // Without the source revision the SDK appends after '+'.
    private static string ReadVersion()
    {
        var info = Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrEmpty(info)) return Assembly.GetName().Version?.ToString(3) ?? "";
        int plus = info.IndexOf('+');
        return plus > 0 ? info[..plus] : info;
    }
}
