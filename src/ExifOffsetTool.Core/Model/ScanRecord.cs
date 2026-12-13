using NodaTime;

namespace ExifOffsetTool.Core.Model;

/// <summary>Metadata read from one file by the scan command.</summary>
/// <param name="SourceFile">The file path as it was passed to ExifTool.</param>
/// <param name="DateTimeOriginal">Parsed DateTimeOriginal, or null when missing or zero.</param>
/// <param name="CreateDate">Parsed CreateDate, or null when missing or zero.</param>
/// <param name="OffsetTimeOriginal">Raw OffsetTimeOriginal value, or null when the tag is absent.</param>
/// <param name="OffsetTime">Raw OffsetTime value, or null when the tag is absent.</param>
/// <param name="OffsetTimeDigitized">Raw OffsetTimeDigitized value, or null when the tag is absent.</param>
/// <param name="Error">ExifTool's error message for this file, if any.</param>
public sealed record ScanRecord(
    string SourceFile,
    LocalDateTime? DateTimeOriginal,
    LocalDateTime? CreateDate,
    string? OffsetTimeOriginal,
    string? OffsetTime,
    string? OffsetTimeDigitized,
    string? Error = null)
{
    /// <summary>Capture time: DateTimeOriginal, falling back to CreateDate.</summary>
    public LocalDateTime? CaptureTime => DateTimeOriginal ?? CreateDate;

    /// <summary>True when ANY of the three offset tags is present (whatever its value).</summary>
    public bool HasAnyOffset => OffsetTimeOriginal is not null || OffsetTime is not null || OffsetTimeDigitized is not null;

    /// <summary>The first present offset value, for display.</summary>
    public string? ExistingOffset => OffsetTimeOriginal ?? OffsetTime ?? OffsetTimeDigitized;
}
