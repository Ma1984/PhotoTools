using System.Globalization;
using System.Text.RegularExpressions;
using NodaTime;

namespace PhotoTools.Core.TimeShift;

/// <summary>
/// A date/time as ExifTool prints it: "2024:07:15 12:00:00", optionally with sub-seconds and a zone suffix
/// ("2024:07:15 12:00:00.25+02:00", XMP style). Shifting keeps the sub-seconds and the suffix as they are.
/// </summary>
public readonly partial record struct ExifDate(LocalDateTime Local, string Fraction, string Suffix)
{
    /// <summary>Parses an ExifTool date. Date-only values, "0000:00:00 00:00:00" and other text return false.</summary>
    public static bool TryParse(string? text, out ExifDate date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var match = Pattern().Match(text.Trim());
        if (!match.Success)
        {
            return false;
        }

        int Part(int group)
        {
            return match.Groups[group].Success ? int.Parse(match.Groups[group].Value, CultureInfo.InvariantCulture) : 0;
        }

        try
        {
            var local = new LocalDateTime(Part(1), Part(2), Part(3), Part(4), Part(5), Part(6));
            date = new ExifDate(local, match.Groups[7].Value, match.Groups[8].Value);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    /// <summary>Same value moved by <paramref name="seconds"/> (local time arithmetic, the suffix is kept).</summary>
    public ExifDate Plus(long seconds)
    {
        return this with { Local = Local.PlusSeconds(seconds) };
    }

    /// <summary>The value to write, in ExifTool's input format.</summary>
    public override string ToString()
    {
        return Local.ToString("uuuu':'MM':'dd HH':'mm':'ss", CultureInfo.InvariantCulture) + Fraction + Suffix;
    }

    /// <summary>For the UI: "2024-07-15 12:00:00".</summary>
    public string Display => Local.ToString("uuuu'-'MM'-'dd HH':'mm':'ss", CultureInfo.InvariantCulture);

    [GeneratedRegex(@"^(\d{4}):(\d{2}):(\d{2})[ T](\d{2}):(\d{2})(?::(\d{2}))?(\.\d+)?(Z|[+-]\d{2}:\d{2})?$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
