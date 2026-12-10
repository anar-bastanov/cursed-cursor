using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CursedCursor.Core;

/// <summary>A published release.</summary>
/// <param name="Version">Its version.</param>
/// <param name="Tag">Its tag on GitHub, e.g. "v1.3.0".</param>
public sealed partial record Release(Version Version, string Tag)
{
    /// <summary>Newer than this copy in any way, small fixes included.</summary>
    public bool IsNewer => Version > AppInfo.ParsedVersion;

    /// <summary>A new major or minor version (new features), not only small fixes.</summary>
    public bool IsFeatureUpdate => (Version.Major, Version.Minor).CompareTo((AppInfo.ParsedVersion.Major, AppInfo.ParsedVersion.Minor)) > 0;

    public string Display => Version.ToString(3);

    /// <summary>Its page on GitHub, with the downloads and what changed. Built here, so it's always on the project page.</summary>
    public string PageUrl => $"{AppInfo.RepositoryUrl}/releases/tag/{Uri.EscapeDataString(Tag)}";

    // Release tags are "v" and the version, as the release workflow checks.
    [GeneratedRegex(@"^v?(\d+)\.(\d+)\.(\d+)$")]
    private static partial Regex TagPattern();

    /// <summary>The release with this tag, or null if it isn't a version number like "v1.3.0".</summary>
    public static Release? FromTag(string? tag)
    {
        if (tag == null || TagPattern().Match(tag) is not { Success: true } m) return null;
        if (!int.TryParse(m.Groups[1].Value, out int major) || !int.TryParse(m.Groups[2].Value, out int minor)
            || !int.TryParse(m.Groups[3].Value, out int patch))
            return null; // a number too large to be a version
        return new Release(new Version(major, minor, patch), tag);
    }

    public static string TagFor(Version version) => $"v{version.ToString(3)}";
}

/// <summary>The outcome of a check: the latest release, or why it couldn't be found.</summary>
public sealed record UpdateCheckResult(Release? Latest, string? Error);

/// <summary>
/// Asks GitHub for the project's latest release, with one request to its public API (no account, no cookies). The
/// request carries nothing about the user beyond what any web request does; the app's name and version go in the
/// User-Agent, which GitHub requires. The latest release is never a draft or a pre-release.
/// </summary>
internal static class UpdateChecker
{
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("CursedCursor", AppInfo.Version));
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        http.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
        return http;
    }

    public static async Task<UpdateCheckResult> CheckAsync()
    {
        // "https://github.com/owner/name" → "https://api.github.com/repos/owner/name/releases/latest"
        var repo = new Uri(AppInfo.RepositoryUrl).AbsolutePath.Trim('/');
        var url = $"https://api.github.com/repos/{repo}/releases/latest";
        try
        {
            using var response = await Http.GetAsync(url).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return Failed(Describe(response));

            await using var body = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            using var json = await JsonDocument.ParseAsync(body).ConfigureAwait(false);
            string? tag = json.RootElement.TryGetProperty("tag_name", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null;
            return Release.FromTag(tag) is { } release
                ? new UpdateCheckResult(release, null)
                : Failed("The latest release on GitHub doesn't have a version number Cursed Cursor understands.");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
        {
            // No connection, no DNS, a proxy in the way, no answer in time, or the connection dropped mid-answer.
            return Failed("Couldn't reach GitHub. Check your internet connection and try again.");
        }
        catch (JsonException ex)
        {
            App.ReportError(ex);
            return Failed("GitHub's answer couldn't be read. Try again later.");
        }
    }

    private static string Describe(HttpResponseMessage response)
    {
        bool limited = response.StatusCode == HttpStatusCode.TooManyRequests
            || (response.StatusCode == HttpStatusCode.Forbidden
                && response.Headers.TryGetValues("x-ratelimit-remaining", out var left) && left.FirstOrDefault() == "0");
        return response.StatusCode switch
        {
            _ when limited => "GitHub is limiting how often this can be checked from your network. Try again in an hour.",
            HttpStatusCode.NotFound => "GitHub has no releases of Cursed Cursor to check against.",
            _ => $"GitHub couldn't answer right now (error {(int)response.StatusCode}). Try again later.",
        };
    }

    private static UpdateCheckResult Failed(string error) => new(null, error);
}
