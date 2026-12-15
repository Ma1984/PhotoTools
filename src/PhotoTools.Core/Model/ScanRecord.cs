using NodaTime;

namespace PhotoTools.Core.Model;

/// <summary>Metadata read from one file by the scan command.</summary>
/// <param name="SourceFile">The file path as it was passed to ExifTool.</param>
/// <param name="DateTimeOriginal">Parsed DateTimeOriginal, or null when missing or zero.</param>
/// <param name="CreateDate">Parsed CreateDate, or null when missing or zero.</param>
/// <param name="OffsetTimeOriginal">Raw OffsetTimeOriginal value, or null when the tag is absent.</param>
/// <param name="OffsetTime">Raw OffsetTime value, or null when the tag is absent.</param>
/// <param name="OffsetTimeDigitized">Raw OffsetTimeDigitized value, or null when the tag is absent.</param>
/// <param name="Error">ExifTool's error message for this file, if any.</param>
/// <param name="DateZone">
/// A zone suffix on DateTimeOriginal ("+02:00" or "Z"). EXIF dates never have one; XMP dates (sidecars) do once a time
/// zone was set, so a raw file whose sidecar has it counts as having an offset.
/// </param>
/// <param name="VideoZone">The offset of a video's local creation date (QuickTime Keys CreationDate), or null.</param>
public sealed record ScanRecord(
    string SourceFile,
    LocalDateTime? DateTimeOriginal,
    LocalDateTime? CreateDate,
    string? OffsetTimeOriginal,
    string? OffsetTime,
    string? OffsetTimeDigitized,
    string? Error = null,
    string? DateZone = null,
    string? VideoZone = null)
{
    /// <summary>Capture time: DateTimeOriginal, falling back to CreateDate.</summary>
    public LocalDateTime? CaptureTime => DateTimeOriginal ?? CreateDate;

    /// <summary>True when ANY of the three offset tags is present (whatever its value).</summary>
    public bool HasAnyOffset => OffsetTimeOriginal is not null || OffsetTime is not null || OffsetTimeDigitized is not null || DateZone is not null || VideoZone is not null;

    /// <summary>The first present offset value, for display.</summary>
    public string? ExistingOffset => OffsetTimeOriginal ?? OffsetTime ?? OffsetTimeDigitized ?? DateZone ?? VideoZone;

    /// <summary>
    /// A raw file's record combined with its XMP sidecar's (Lightroom reads the sidecar first): the sidecar's capture time
    /// and zone win, the raw file's EXIF offsets still count.
    /// </summary>
    public static ScanRecord MergeSidecar(ScanRecord raw, ScanRecord sidecar)
    {
        ArgumentNullException.ThrowIfNull(raw);
        ArgumentNullException.ThrowIfNull(sidecar);
        return raw with
        {
            DateTimeOriginal = sidecar.DateTimeOriginal ?? raw.DateTimeOriginal,
            CreateDate = sidecar.CreateDate ?? raw.CreateDate,
            DateZone = sidecar.DateZone ?? raw.DateZone,
        };
    }
}
