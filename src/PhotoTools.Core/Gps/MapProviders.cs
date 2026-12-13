namespace PhotoTools.Core.Gps;

/// <summary>A tile map provider: URL template with {z}, {x}, {y} (and optionally {s} for subdomains) plus the attribution it requires.</summary>
public sealed record MapProvider(string Id, string Name, string UrlTemplate, string Attribution, IReadOnlyList<string> Subdomains, int MaxZoom = 19);

/// <summary>Built-in providers and validation of a custom one. Only key-free providers are built in.</summary>
public static class MapProviders
{
    public const string OpenStreetMapId = "osm";
    public const string CustomId = "custom";

    /// <summary>OpenStreetMap standard tiles. Their tile usage policy requires the attribution and an identifying User-Agent.</summary>
    public static MapProvider OpenStreetMap { get; } = new(
        OpenStreetMapId,
        "OpenStreetMap",
        "https://tile.openstreetmap.org/{z}/{x}/{y}.png",
        "© OpenStreetMap contributors",
        []);

    /// <summary>OpenTopoMap: topographic, key-free, CC-BY-SA. Max zoom 17.</summary>
    public static MapProvider OpenTopoMap { get; } = new(
        "opentopomap",
        "OpenTopoMap",
        "https://{s}.tile.opentopomap.org/{z}/{x}/{y}.png",
        "© OpenStreetMap contributors, SRTM | © OpenTopoMap (CC-BY-SA)",
        ["a", "b", "c"],
        17);

    public static IReadOnlyList<MapProvider> BuiltIn { get; } = [OpenStreetMap, OpenTopoMap];

    /// <summary>True when the template is an absolute http(s) URL that contains {z}, {x} and {y}.</summary>
    public static bool IsValidTemplate(string? template)
    {
        if (string.IsNullOrWhiteSpace(template)
            || !template.Contains("{z}", StringComparison.Ordinal)
            || !template.Contains("{x}", StringComparison.Ordinal)
            || !template.Contains("{y}", StringComparison.Ordinal))
        {
            return false;
        }

        var probe = template.Replace("{s}", "a", StringComparison.Ordinal)
            .Replace("{z}", "1", StringComparison.Ordinal)
            .Replace("{x}", "1", StringComparison.Ordinal)
            .Replace("{y}", "1", StringComparison.Ordinal);
        return Uri.TryCreate(probe, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
    }

    /// <summary>
    /// The provider to use for the saved settings. A custom provider needs a valid template; otherwise, and for an unknown id,
    /// OpenStreetMap is used so the map always works.
    /// </summary>
    public static MapProvider Resolve(string? id, string? customTemplate, string? customAttribution)
    {
        if (string.Equals(id, CustomId, StringComparison.OrdinalIgnoreCase))
        {
            return IsValidTemplate(customTemplate)
                ? new MapProvider(CustomId, "Custom", customTemplate!.Trim(), customAttribution?.Trim() ?? string.Empty, ["a", "b", "c"])
                : OpenStreetMap;
        }

        return BuiltIn.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) ?? OpenStreetMap;
    }
}
