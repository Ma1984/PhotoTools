using System.Globalization;
using System.Text.Json;
using PhotoTools.Core.Gps;

namespace PhotoTools.Core.Address;

/// <summary>A place found by the search.</summary>
public sealed record PlaceResult(string Name, GeoPoint Point, double? South = null, double? West = null, double? North = null, double? East = null);

/// <summary>
/// OpenStreetMap Nominatim (reverse geocoding and place search). Follows the usage policy: at most one request per
/// second (all calls of the process share the limit), an identifying User-Agent, results cached by the callers.
/// </summary>
public sealed class NominatimClient
{
    public const string DefaultBaseUrl = "https://nominatim.openstreetmap.org";

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static DateTimeOffset _lastRequest = DateTimeOffset.MinValue;

    private readonly HttpClient _http;
    private readonly string _baseUrl;
    private readonly TimeSpan _minInterval;

    /// <param name="http">Client to use (tests pass one with a fake handler).</param>
    /// <param name="baseUrl">Nominatim server; default the public OpenStreetMap one.</param>
    /// <param name="minInterval">Pause between requests; default one second (the public server's limit).</param>
    public NominatimClient(HttpClient? http = null, string? baseUrl = null, TimeSpan? minInterval = null)
    {
        _http = http ?? SharedClient.Value;
        _baseUrl = string.IsNullOrWhiteSpace(baseUrl) ? DefaultBaseUrl : baseUrl.TrimEnd('/');
        _minInterval = minInterval ?? TimeSpan.FromSeconds(1);
    }

    private static Lazy<HttpClient> SharedClient { get; } = new(() =>
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        var version = typeof(NominatimClient).Assembly.GetName().Version?.ToString(3) ?? "0";
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"PhotoTools/{version} (desktop photo metadata tool)");
        return client;
    });

    /// <summary>The address at a position, names in <paramref name="language"/> ("cs", "en").</summary>
    public async Task<AddressInfo> ReverseAsync(GeoPoint point, string language, CancellationToken cancellationToken = default)
    {
        var url = string.Create(CultureInfo.InvariantCulture,
            $"{_baseUrl}/reverse?format=jsonv2&addressdetails=1&zoom=18&lat={point.LatitudeText}&lon={point.LongitudeText}&accept-language={Uri.EscapeDataString(language)}");
        using var document = await GetAsync(url, cancellationToken).ConfigureAwait(false);
        return ParseReverse(document.RootElement);
    }

    /// <summary>Places matching the text (at most 8).</summary>
    public async Task<IReadOnlyList<PlaceResult>> SearchAsync(string query, string language, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var url = $"{_baseUrl}/search?format=jsonv2&limit=8&q={Uri.EscapeDataString(query.Trim())}&accept-language={Uri.EscapeDataString(language)}";
        using var document = await GetAsync(url, cancellationToken).ConfigureAwait(false);
        return ParseSearch(document.RootElement);
    }

    public static AddressInfo ParseReverse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("address", out var address))
        {
            return AddressInfo.Empty;
        }

        string? Get(params string[] names)
        {
            foreach (var name in names)
            {
                if (address.TryGetProperty(name, out var value) && value.GetString() is { Length: > 0 } text)
                {
                    return text;
                }
            }

            return null;
        }

        var city = Get("city", "town", "village", "municipality", "hamlet");
        var name = root.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } poi ? poi : null;
        var location = name is not null && !string.Equals(name, city, StringComparison.OrdinalIgnoreCase)
            ? name
            : Get("suburb", "neighbourhood", "quarter", "city_district", "road");
        return new AddressInfo(
            location,
            city,
            Get("state", "region", "county"),
            Get("country"),
            Get("country_code")?.ToUpperInvariant());
    }

    public static IReadOnlyList<PlaceResult> ParseSearch(JsonElement root)
    {
        var result = new List<PlaceResult>();
        if (root.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var item in root.EnumerateArray())
        {
            if (Number(item, "lat") is not { } lat || Number(item, "lon") is not { } lon)
            {
                continue;
            }

            var name = item.TryGetProperty("display_name", out var d) ? d.GetString() ?? string.Empty : string.Empty;
            double?[] box = [null, null, null, null];
            if (item.TryGetProperty("boundingbox", out var bb) && bb.ValueKind == JsonValueKind.Array && bb.GetArrayLength() == 4)
            {
                box = [.. bb.EnumerateArray().Select(v => double.TryParse(v.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : (double?)null)];
            }

            result.Add(new PlaceResult(name, new GeoPoint(lat, lon), box[0], box[2], box[1], box[3]));
        }

        return result;

        static double? Number(JsonElement item, string name)
        {
            return item.TryGetProperty(name, out var v) && double.TryParse(v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : null;
        }
    }

    private async Task<JsonDocument> GetAsync(string url, CancellationToken cancellationToken)
    {
        await Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var wait = _lastRequest + _minInterval - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, cancellationToken).ConfigureAwait(false);
            }

            try
            {
                using var response = await _http.GetAsync(new Uri(url), cancellationToken).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                return await response.Content.ReadFromJsonAsync<JsonDocument>(cancellationToken).ConfigureAwait(false)
                    ?? throw new InvalidOperationException("Nominatim returned no data.");
            }
            finally
            {
                _lastRequest = DateTimeOffset.UtcNow;
            }
        }
        finally
        {
            Gate.Release();
        }
    }
}
