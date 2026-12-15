using NodaTime;

namespace PhotoTools.Core.Model;

/// <summary>One row of the plan: a file, what was read and what will happen to it.</summary>
public sealed record PlannedFile(
    string FullPath,
    string RelativePath,
    LocalDateTime? CaptureTime,
    string? ExistingOffset,
    ZoneResolution? Zone,
    Offset? NewOffset,
    PlanStatus Status,
    string StatusText)
{
    /// <summary>New offset formatted for EXIF ("+02:00"), or null when nothing will be written.</summary>
    public string? NewOffsetText => NewOffset is { } o ? OffsetFormatter.Format(o) : null;

    /// <summary>A raw file: the zone goes to its XMP sidecar as XMP dates with offset; the raw file is never modified.</summary>
    public bool UsesSidecar => Media.MediaTypes.Classify(FullPath) == Media.MediaKind.Raw;

    /// <summary>A video: the zone goes into QuickTime Keys and XMP (<see cref="ExifTool.ExifToolArgs.BuildVideoDates"/>).</summary>
    public bool IsVideo => Media.MediaTypes.Classify(FullPath) == Media.MediaKind.Video;

    /// <summary>The XMP date with offset written to the sidecar, e.g. "2024:07:15 12:00:00+02:00".</summary>
    public string? XmpDateText => CaptureTime is { } t && NewOffsetText is { } o
        ? t.ToString("uuuu':'MM':'dd HH':'mm':'ss", System.Globalization.CultureInfo.InvariantCulture) + o
        : null;

    /// <summary>True when the file is not going to be written.</summary>
    public bool IsSkipped => Status != PlanStatus.WillWrite;
}
