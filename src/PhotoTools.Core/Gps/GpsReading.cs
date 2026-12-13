using System.Text.Json;
using PhotoTools.Core.Files;

namespace PhotoTools.Core.Gps;

/// <summary>Where a file's current position was read from.</summary>
public enum GpsSource
{
    None,
    File,
    Sidecar,
}

/// <summary>The position of one media file, or null when it has none.</summary>
public sealed record GpsReading(string FullPath, GeoPoint? Point, GpsSource Source, string? Error = null)
{
    public bool HasPosition => Point is not null;
}

/// <summary>Parses the GPS read command output (-json -n).</summary>
public static class GpsJsonParser
{
    /// <summary>SourceFile → position. Files without both coordinates map to null.</summary>
    public static IReadOnlyDictionary<string, (GeoPoint? Point, string? Error)> Parse(string json)
    {
        var result = new Dictionary<string, (GeoPoint?, string?)>(PathUtil.Comparer);
        if (string.IsNullOrWhiteSpace(json))
        {
            return result;
        }

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new FormatException("ExifTool JSON output is not an array.");
        }

        foreach (var element in document.RootElement.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object
                || !element.TryGetProperty("SourceFile", out var source)
                || source.GetString() is not { } sourceFile)
            {
                continue;
            }

            var error = element.TryGetProperty("Error", out var e) ? e.ToString() : null;
            GeoPoint? point = null;
            if (TryNumber(element, "GPSLatitude", out var lat) && TryNumber(element, "GPSLongitude", out var lon)
                && lat is >= -90 and <= 90 && double.IsFinite(lon))
            {
                point = new GeoPoint(lat, lon);
            }

            result[PathUtil.MatchKey(sourceFile)] = (point, error);
        }

        return result;
    }

    private static bool TryNumber(JsonElement element, string key, out double value)
    {
        value = 0;
        if (!element.TryGetProperty(key, out var property))
        {
            return false;
        }

        return property.ValueKind switch
        {
            JsonValueKind.Number => property.TryGetDouble(out value),
            JsonValueKind.String => double.TryParse(property.GetString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out value),
            _ => false,
        };
    }
}
