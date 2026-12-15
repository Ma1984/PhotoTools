using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Model;

namespace PhotoTools.Core.Planning;

/// <summary>Files that get the same offset; written by one ExifTool call.</summary>
public sealed record OffsetGroup(string Offset, IReadOnlyList<PlannedFile> Files)
{
    /// <summary>The write command for this group (the same object is previewed and executed).</summary>
    public ExifToolCommand BuildCommand(WriteOptions options)
    {
        return ExifToolArgs.BuildWrite(Offset, [.. Files.Select(f => f.FullPath)], options);
    }
}

/// <summary>Counts per status for the summary panel.</summary>
public sealed record PlanSummary(
    int Total,
    int WillWrite,
    int HasOffset,
    int NoDate,
    int Ambiguous,
    int Nonexistent,
    int CloudOnly,
    int ReadError,
    int UnknownZone)
{
    public int Skipped => Total - WillWrite;
}

/// <summary>The complete plan: every file with its status, plus the write groups.</summary>
public sealed class OffsetPlan
{
    public OffsetPlan(IReadOnlyList<PlannedFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        Files = files;
        Groups = [.. files
            .Where(f => f.Status == PlanStatus.WillWrite && f.NewOffsetText is not null && !f.UsesSidecar && !f.IsVideo)
            .GroupBy(f => f.NewOffsetText!, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new OffsetGroup(g.Key, [.. g.OrderBy(f => f.RelativePath, StringComparer.Ordinal)]))];
        SidecarFiles = [.. files
            .Where(f => f.Status == PlanStatus.WillWrite && f.XmpDateText is not null && f.UsesSidecar)
            .OrderBy(f => f.RelativePath, StringComparer.Ordinal)];
        VideoFiles = [.. files
            .Where(f => f.Status == PlanStatus.WillWrite && f.XmpDateText is not null && f.IsVideo)
            .OrderBy(f => f.RelativePath, StringComparer.Ordinal)];
        Summary = new PlanSummary(
            files.Count,
            Count(PlanStatus.WillWrite),
            Count(PlanStatus.HasOffset),
            Count(PlanStatus.NoDate),
            Count(PlanStatus.Ambiguous),
            Count(PlanStatus.Nonexistent),
            Count(PlanStatus.CloudOnly),
            Count(PlanStatus.ReadError),
            Count(PlanStatus.UnknownZone));

        int Count(PlanStatus status) => files.Count(f => f.Status == status);
    }

    public static OffsetPlan Empty { get; } = new([]);

    public IReadOnlyList<PlannedFile> Files { get; }

    /// <summary>In-file writes (JPEG, DNG, TIFF, HEIC…), one ExifTool call per offset.</summary>
    public IReadOnlyList<OffsetGroup> Groups { get; }

    /// <summary>Raw files whose sidecar gets XMP dates with offset; all of them in one ExifTool call.</summary>
    public IReadOnlyList<PlannedFile> SidecarFiles { get; }

    /// <summary>ExifTool calls the write needs.</summary>
    /// <summary>Videos to write (QuickTime Keys and XMP, one command for all).</summary>
    public IReadOnlyList<PlannedFile> VideoFiles { get; }

    public int CommandCount => Groups.Count + (SidecarFiles.Count > 0 ? 1 : 0) + (VideoFiles.Count > 0 ? 1 : 0);

    /// <summary>The command for <see cref="VideoFiles"/>; null when there are none.</summary>
    public ExifToolCommand? BuildVideoCommand(WriteOptions options)
    {
        return VideoFiles.Count == 0 ? null : ExifToolArgs.BuildVideoDates([.. VideoFiles.Select(f => (f.FullPath, f.XmpDateText!))], options);
    }

    /// <summary>The sidecar command, or null when no raw file is written.</summary>
    public ExifToolCommand? BuildSidecarCommand(WriteOptions options, Func<string, bool>? fileExists = null)
    {
        return SidecarFiles.Count == 0
            ? null
            : ExifToolArgs.BuildSidecarDates([.. SidecarFiles.Select(f => (f.FullPath, f.XmpDateText!))], options, fileExists);
    }

    public PlanSummary Summary { get; }

    public int FilesToWrite => Summary.WillWrite;
}
