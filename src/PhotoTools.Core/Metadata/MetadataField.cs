using System.Globalization;

namespace PhotoTools.Core.Metadata;

/// <summary>A simple per-file value edited by the rating tool.</summary>
public enum MetadataField
{
    /// <summary>Star rating 1–5 (XMP-xmp:Rating); empty = no rating. -1 (rejected, written by Bridge) is kept as read.</summary>
    Rating,

    /// <summary>Color label (XMP-xmp:Label), Lightroom's names: Red, Yellow, Green, Blue, Purple.</summary>
    Label,
}

/// <summary>A Lightroom color label.</summary>
public enum ColorLabel
{
    None,
    Red,
    Yellow,
    Green,
    Blue,
    Purple,
}

/// <summary>Normalizing and naming of field values.</summary>
public static class MetadataValues
{
    /// <summary>The XMP tag a field is written to.</summary>
    public static string XmpTag(MetadataField field)
    {
        return field switch
        {
            MetadataField.Rating => "XMP-xmp:Rating",
            _ => "XMP-xmp:Label",
        };
    }

    /// <summary>"0".."5" or "-1" for a rating ("0" and anything unknown become empty); trimmed text otherwise.</summary>
    public static string Normalize(MetadataField field, string? value)
    {
        var text = (value ?? string.Empty).Trim();
        if (field != MetadataField.Rating)
        {
            return text;
        }

        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
            && Math.Round(number) is var rounded && rounded is >= -1 and <= 5 && rounded != 0
            ? ((int)rounded).ToString(CultureInfo.InvariantCulture)
            : string.Empty;
    }

    /// <summary>Stars for a rating value: "★★★", "✕" for rejected, empty for none.</summary>
    public static string Stars(string rating)
    {
        return rating switch
        {
            "-1" => "✕",
            "1" or "2" or "3" or "4" or "5" => new string('★', rating[0] - '0'),
            _ => string.Empty,
        };
    }

    /// <summary>The value Lightroom writes for a label (its default English label set).</summary>
    public static string LabelValue(ColorLabel label)
    {
        return label == ColorLabel.None ? string.Empty : label.ToString();
    }

    /// <summary>
    /// The color of a label text. Lightroom writes the label set's names in the UI language, so the Czech names are known
    /// too. Unknown texts (a custom label set) give <see cref="ColorLabel.None"/>; they are still shown and kept.
    /// </summary>
    public static ColorLabel ColorOf(string? label)
    {
        return (label ?? string.Empty).Trim().ToUpperInvariant() switch
        {
            "RED" or "ČERVENÁ" or "CERVENA" => ColorLabel.Red,
            "YELLOW" or "ŽLUTÁ" or "ZLUTA" => ColorLabel.Yellow,
            "GREEN" or "ZELENÁ" or "ZELENA" => ColorLabel.Green,
            "BLUE" or "MODRÁ" or "MODRA" => ColorLabel.Blue,
            "PURPLE" or "FIALOVÁ" or "FIALOVA" => ColorLabel.Purple,
            _ => ColorLabel.None,
        };
    }
}
