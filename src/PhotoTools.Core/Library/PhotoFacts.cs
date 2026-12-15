using System.Globalization;

namespace PhotoTools.Core.Library;

/// <summary>The basic facts of one photo or video, shown in the info panel.</summary>
/// <param name="FullPath">The file.</param>
/// <param name="Error">ExifTool's error for the file, if any.</param>
public sealed record PhotoFacts(string FullPath, string? Error = null)
{
    public static PhotoFacts Empty(string fullPath, string? error = null) => new(fullPath, error);

    /// <summary>Capture time as ExifTool writes it ("2026:09:14 18:42:07"), or empty.</summary>
    public string Taken { get; init; } = string.Empty;

    /// <summary>True for a video whose only time is QuickTime CreateDate (UTC).</summary>
    public bool TakenIsUtc { get; init; }

    /// <summary>Time zone offset ("+02:00"), or null when the file has none.</summary>
    public string? Offset { get; init; }

    public double? Latitude { get; init; }

    public double? Longitude { get; init; }

    /// <summary>Altitude in metres (negative below sea level), when the file has a position.</summary>
    public double? Altitude { get; init; }

    public bool HasPosition => Latitude is not null && Longitude is not null;

    public string Camera { get; init; } = string.Empty;

    public string Lens { get; init; } = string.Empty;

    public string Exposure { get; init; } = string.Empty;

    public string Aperture { get; init; } = string.Empty;

    public string Iso { get; init; } = string.Empty;

    public string FocalLength { get; init; } = string.Empty;

    /// <summary>"6000x4000" as ExifTool reports ImageSize.</summary>
    public string Dimensions { get; init; } = string.Empty;

    /// <summary>A video's length as ExifTool reports it ("0:00:12" or "4.5 s").</summary>
    public string Duration { get; init; } = string.Empty;

    /// <summary>"1/250 s · f/5.6 · ISO 200 · 24.0 mm" from the parts that are known.</summary>
    public string ExposureSummary
    {
        get
        {
            var parts = new List<string>(4);
            if (Exposure.Length > 0)
            {
                parts.Add(Exposure + " s");
            }

            if (Aperture.Length > 0)
            {
                parts.Add("f/" + Aperture);
            }

            if (Iso.Length > 0)
            {
                parts.Add("ISO " + Iso);
            }

            if (FocalLength.Length > 0)
            {
                parts.Add(FocalLength);
            }

            return string.Join(" · ", parts);
        }
    }

    /// <summary>"Canon EOS R6" from make and model without repeating the brand ("Canon" + "Canon EOS R6").</summary>
    public static string CameraName(string? make, string? model)
    {
        make = make?.Trim() ?? string.Empty;
        model = model?.Trim() ?? string.Empty;
        if (model.Length == 0)
        {
            return make;
        }

        var brand = make.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        if (brand.Length == 0 || model.Contains(brand, StringComparison.OrdinalIgnoreCase))
        {
            return model;
        }

        var culture = CultureInfo.InvariantCulture;
        var nice = brand.Length > 1 && brand.All(char.IsUpper) ? brand[0] + brand[1..].ToLower(culture) : brand;
        return nice + " " + model;
    }
}
