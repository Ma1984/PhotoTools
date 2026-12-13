using System.Globalization;

namespace PhotoTools.Core.Gps;

/// <summary>A WGS 84 position in decimal degrees. North and east are positive.</summary>
public readonly record struct GeoPoint
{
    /// <summary>Decimal places written to files: 7 places is about 1 cm, more than any phone or camera GPS resolves.</summary>
    public const int Decimals = 7;

    public GeoPoint(double latitude, double longitude)
    {
        if (double.IsNaN(latitude) || latitude is < -90 or > 90)
        {
            throw new ArgumentOutOfRangeException(nameof(latitude), latitude, "Latitude must be between -90 and 90.");
        }

        if (double.IsNaN(longitude) || double.IsInfinity(longitude))
        {
            throw new ArgumentOutOfRangeException(nameof(longitude), longitude, "Longitude must be a finite number.");
        }

        Latitude = Math.Round(latitude, Decimals);
        Longitude = Math.Round(NormalizeLongitude(longitude), Decimals);
    }

    public double Latitude { get; }

    public double Longitude { get; }

    /// <summary>"N" or "S" (EXIF GPSLatitudeRef).</summary>
    public string LatitudeRef => Latitude < 0 ? "S" : "N";

    /// <summary>"E" or "W" (EXIF GPSLongitudeRef).</summary>
    public string LongitudeRef => Longitude < 0 ? "W" : "E";

    /// <summary>Absolute latitude, invariant culture, for EXIF GPSLatitude (the sign goes into the Ref tag).</summary>
    public string AbsLatitudeText => Format(Math.Abs(Latitude));

    public string AbsLongitudeText => Format(Math.Abs(Longitude));

    /// <summary>Signed latitude, invariant culture.</summary>
    public string LatitudeText => Format(Latitude);

    public string LongitudeText => Format(Longitude);

    /// <summary>"50.087465, 14.421253" – the form ExifTool accepts for QuickTime GPSCoordinates and the UI shows.</summary>
    public override string ToString()
    {
        return $"{LatitudeText}, {LongitudeText}";
    }

    /// <summary>
    /// Parses "lat, lon" or "lat lon" in decimal degrees with a dot as decimal separator (as copied from a map site).
    /// Returns null when the text is not a valid position.
    /// </summary>
    public static GeoPoint? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var parts = text.Split([',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2
            || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
            || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var lon)
            || lat is < -90 or > 90
            || lon is < -180 or > 180)
        {
            return null;
        }

        return new GeoPoint(lat, lon);
    }

    /// <summary>Wraps a longitude into [-180, 180) – the map can be panned around the globe more than once.</summary>
    public static double NormalizeLongitude(double longitude)
    {
        if (longitude is >= -180 and <= 180)
        {
            return longitude;
        }

        var wrapped = ((longitude + 180) % 360 + 360) % 360 - 180;
        return wrapped;
    }

    private static string Format(double value)
    {
        return value.ToString("0.0######", CultureInfo.InvariantCulture);
    }
}
