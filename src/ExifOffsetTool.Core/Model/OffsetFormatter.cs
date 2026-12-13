using System.Globalization;
using NodaTime;

namespace ExifOffsetTool.Core.Model;

/// <summary>Formats offsets the way EXIF 2.31 OffsetTime* tags expect them: "+02:00", "-04:00", "+05:30".</summary>
public static class OffsetFormatter
{
    public static string Format(Offset offset)
    {
        var totalSeconds = offset.Seconds;
        var sign = totalSeconds < 0 ? '-' : '+';
        var abs = Math.Abs(totalSeconds);
        var hours = abs / 3600;
        var minutes = (abs % 3600) / 60;
        return string.Create(CultureInfo.InvariantCulture, $"{sign}{hours:00}:{minutes:00}");
    }
}
