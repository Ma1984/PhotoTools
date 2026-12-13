using System.Globalization;
using System.Text.Json;
using ExifOffsetTool.Core.Model;
using NodaTime;
using NodaTime.Text;

namespace ExifOffsetTool.Core.ExifTool;

/// <summary>Parses the output of the scan command (-json -n).</summary>
public static class ScanJsonParser
{
    private static readonly LocalDateTimePattern ExifDatePattern =
        LocalDateTimePattern.Create("uuuu':'MM':'dd HH':'mm':'ss", CultureInfo.InvariantCulture);

    /// <summary>Parses the JSON array. Tags are looked up by key; values may be strings or numbers.</summary>
    public static IReadOnlyList<ScanRecord> Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Array)
        {
            throw new FormatException("ExifTool JSON output is not an array.");
        }

        var records = new List<ScanRecord>();
        foreach (var element in document.RootElement.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var sourceFile = GetString(element, "SourceFile");
            if (sourceFile is null)
            {
                continue;
            }

            records.Add(new ScanRecord(
                sourceFile,
                ParseExifDate(GetString(element, "DateTimeOriginal")),
                ParseExifDate(GetString(element, "CreateDate")),
                GetString(element, "OffsetTimeOriginal"),
                GetString(element, "OffsetTime"),
                GetString(element, "OffsetTimeDigitized"),
                GetString(element, "Error")));
        }

        return records;
    }

    /// <summary>
    /// Parses "yyyy:MM:dd HH:mm:ss" from the first 19 characters (sub-seconds or a zone suffix are ignored).
    /// Returns null for missing, zero ("0000:00:00 00:00:00") or malformed dates.
    /// </summary>
    public static LocalDateTime? ParseExifDate(string? value)
    {
        if (value is null || value.Length < 19)
        {
            return null;
        }

        var head = value[..19];
        if (head.StartsWith("0000", StringComparison.Ordinal))
        {
            return null;
        }

        var result = ExifDatePattern.Parse(head);
        return result.Success ? result.Value : null;
    }

    /// <summary>Returns the property as a string; numbers are rendered invariantly; null/absent gives null.</summary>
    private static string? GetString(JsonElement element, string key)
    {
        if (!element.TryGetProperty(key, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Null or JsonValueKind.Undefined => null,
            _ => value.GetRawText(),
        };
    }
}
