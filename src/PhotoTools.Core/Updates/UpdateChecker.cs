using System.Net.Http.Headers;
using System.Text.Json;

namespace PhotoTools.Core.Updates;

/// <summary>A newer release on GitHub.</summary>
/// <param name="Version">Its version.</param>
/// <param name="Tag">The release tag ("v0.3.0" or "0.3.0").</param>
/// <param name="PageUrl">The release page (opened in the browser).</param>
/// <param name="DownloadUrl">The package for this platform, when the release has one.</param>
public sealed record UpdateInfo(Version Version, string Tag, string PageUrl, string? DownloadUrl);

/// <summary>
/// Asks GitHub for the latest release of PhotoTools (no account, no data about the user is sent beyond a generic
/// User-Agent). Drafts and pre-releases are never offered: GitHub's "latest" endpoint skips them.
/// </summary>
public sealed class UpdateChecker
{
    public const string DefaultApiUrl = "https://api.github.com/repos/Ma1984/phototools/releases/latest";

    private readonly HttpClient _client;
    private readonly string _apiUrl;

    public UpdateChecker(HttpClient client, string apiUrl = DefaultApiUrl)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;
        _apiUrl = apiUrl;
    }

    /// <summary>The running version (three parts).</summary>
    public static Version CurrentVersion { get; } = Normalize(typeof(UpdateChecker).Assembly.GetName().Version ?? new Version(0, 0, 0));

    /// <summary>A client with the generic User-Agent GitHub requires.</summary>
    public static HttpClient CreateClient(HttpMessageHandler? handler = null)
    {
        var client = handler is null ? new HttpClient() : new HttpClient(handler);
        client.Timeout = TimeSpan.FromSeconds(15);
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("PhotoTools", CurrentVersion.ToString(3)));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }

    /// <summary>"v1.2.3", "1.2.3" or "1.2" → version; anything else → null.</summary>
    public static Version? ParseTag(string? tag)
    {
        var text = (tag ?? string.Empty).Trim().TrimStart('v', 'V');
        return Version.TryParse(text, out var version) && text.Count(c => c == '.') is 1 or 2 ? Normalize(version) : null;
    }

    /// <summary>The latest release when it is newer than <paramref name="current"/>; null when up to date.</summary>
    public async Task<UpdateInfo?> CheckAsync(Version current, string? rid = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(current);
        using var response = await _client.GetAsync(new Uri(_apiUrl), cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            // No release published yet.
            return null;
        }

        response.EnsureSuccessStatusCode();
        var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var latest = Parse(json, rid ?? CurrentRid());
        return latest is not null && latest.Version > Normalize(current) ? latest : null;
    }

    /// <summary>Parses GitHub's release JSON; picks the asset whose name contains the runtime id (win-x64, linux-x64).</summary>
    public static UpdateInfo? Parse(string json, string rid)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True
            || root.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True)
        {
            return null;
        }

        var tag = root.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
        if (ParseTag(tag) is not { } version)
        {
            return null;
        }

        var page = root.TryGetProperty("html_url", out var h) ? h.GetString() ?? string.Empty : string.Empty;
        string? download = null;
        if (root.TryGetProperty("assets", out var assets) && assets.ValueKind == JsonValueKind.Array)
        {
            download = assets.EnumerateArray()
                .Where(a => a.TryGetProperty("name", out var n) && n.GetString() is { } name && name.Contains(rid, StringComparison.OrdinalIgnoreCase))
                .Select(a => a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null)
                .FirstOrDefault(u => u is not null);
        }

        return new UpdateInfo(version, tag!, page, download);
    }

    /// <summary>True when the last check is at least a day ago (or never happened).</summary>
    public static bool IsDue(DateTime? lastCheckUtc, DateTime nowUtc)
    {
        return lastCheckUtc is not { } last || nowUtc - last >= TimeSpan.FromDays(1) || last > nowUtc;
    }

    public static string CurrentRid()
    {
        return OperatingSystem.IsWindows() ? "win-x64" : OperatingSystem.IsMacOS() ? "osx" : "linux-x64";
    }

    private static Version Normalize(Version version)
    {
        return new Version(version.Major, Math.Max(0, version.Minor), Math.Max(0, version.Build));
    }

    /// <summary>For messages: "0.3.0".</summary>
    public static string Display(Version version)
    {
        ArgumentNullException.ThrowIfNull(version);
        return version.ToString(3);
    }
}
