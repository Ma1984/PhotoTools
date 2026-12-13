using NodaTime;

namespace ExifOffsetTool.Core.Model;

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

    /// <summary>True when the file is not going to be written.</summary>
    public bool IsSkipped => Status != PlanStatus.WillWrite;
}
