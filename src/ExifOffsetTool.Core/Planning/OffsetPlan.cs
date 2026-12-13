using ExifOffsetTool.Core.ExifTool;
using ExifOffsetTool.Core.Model;

namespace ExifOffsetTool.Core.Planning;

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
            .Where(f => f.Status == PlanStatus.WillWrite && f.NewOffsetText is not null)
            .GroupBy(f => f.NewOffsetText!, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal)
            .Select(g => new OffsetGroup(g.Key, [.. g.OrderBy(f => f.RelativePath, StringComparer.Ordinal)]))];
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

    public IReadOnlyList<OffsetGroup> Groups { get; }

    public PlanSummary Summary { get; }

    public int FilesToWrite => Summary.WillWrite;
}
