using System.Globalization;
using PhotoTools.Core.Metadata;

namespace PhotoTools.Core.Library;

/// <summary>
/// What the browser knows about one file for filtering and for the info panel: rating, label, keywords, position, camera,
/// lens and exposure. For a raw file with an XMP sidecar the sidecar's rating, label, keywords and position are used.
/// </summary>
public sealed record PhotoFacts(
    string FullPath,
    int Rating,
    string Label,
    IReadOnlyList<string> Keywords,
    bool HasPosition,
    string Camera,
    string Lens,
    string Exposure,
    string Aperture,
    string Iso,
    string FocalLength,
    string Taken,
    string? Error = null)
{
    /// <summary>Facts for a file ExifTool did not return.</summary>
    public static PhotoFacts Empty(string fullPath, string? error = null)
    {
        return new PhotoFacts(fullPath, 0, string.Empty, [], false, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, error);
    }

    /// <summary>"6000x4000" when known.</summary>
    public string Dimensions { get; init; } = string.Empty;

    public ColorLabel Color => MetadataValues.ColorOf(Label);

    /// <summary>"1/250 s · f/5.6 · ISO 400 · 35 mm", leaving out what is unknown.</summary>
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

    /// <summary>"Canon EOS R6": the model, with the maker's first word in front when the model does not name it.</summary>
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
