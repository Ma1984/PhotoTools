using PhotoTools.Core.Files;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Model;
using NodaTime;

namespace PhotoTools.Core.Planning;

/// <summary>Turns scan results into a plan. Pure function of its inputs; no I/O.</summary>
public sealed class OffsetPlanner
{
    private readonly ZoneResolver _zoneResolver;
    private readonly AmbiguousTimePolicy _ambiguousPolicy;
    private readonly VideoTimePolicy _videoTime;
    private readonly Dictionary<string, DateTimeZone?> _zoneCache = new(StringComparer.Ordinal);

    public OffsetPlanner(ZoneResolver zoneResolver, AmbiguousTimePolicy ambiguousPolicy, VideoTimePolicy videoTime = VideoTimePolicy.Utc)
    {
        ArgumentNullException.ThrowIfNull(zoneResolver);
        _zoneResolver = zoneResolver;
        _ambiguousPolicy = ambiguousPolicy;
        _videoTime = videoTime;
    }

    /// <summary>Plans every scanned file, plus rows for files that were not scanned (cloud-only, errors).</summary>
    /// <param name="rootFolder">Used for relative paths in the UI.</param>
    /// <param name="scanned">ExifTool scan records, keyed back to the requested full paths.</param>
    /// <param name="cloudOnly">Files skipped before the scan because they are OneDrive online-only.</param>
    /// <param name="missing">Requested files ExifTool did not report (with a reason).</param>
    public OffsetPlan Plan(
        string rootFolder,
        IReadOnlyList<(string FullPath, ScanRecord Record)> scanned,
        IReadOnlyList<string>? cloudOnly = null,
        IReadOnlyList<(string FullPath, string Reason)>? missing = null)
    {
        ArgumentNullException.ThrowIfNull(scanned);
        var files = new List<PlannedFile>(scanned.Count + (cloudOnly?.Count ?? 0) + (missing?.Count ?? 0));
        foreach (var (fullPath, record) in scanned)
        {
            files.Add(PlanFile(rootFolder, fullPath, record));
        }

        foreach (var path in cloudOnly ?? [])
        {
            files.Add(new PlannedFile(path, PathUtil.Relative(rootFolder, path), null, null, _zoneResolver.ResolveForFile(path), null,
                PlanStatus.CloudOnly, CoreStrings.StatusCloudOnly));
        }

        foreach (var (path, reason) in missing ?? [])
        {
            files.Add(new PlannedFile(path, PathUtil.Relative(rootFolder, path), null, null, _zoneResolver.ResolveForFile(path), null,
                PlanStatus.ReadError, Text.Format(CoreStrings.StatusSkipReason, reason)));
        }

        files.Sort((a, b) => string.Compare(a.RelativePath, b.RelativePath, StringComparison.Ordinal));
        return new OffsetPlan(files);
    }

    /// <summary>Plans a single file.</summary>
    public PlannedFile PlanFile(string rootFolder, string fullPath, ScanRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);
        var relative = PathUtil.Relative(rootFolder, fullPath);
        var zone = _zoneResolver.ResolveForFile(fullPath);
        var capture = record.CaptureTime;

        if (record.Error is not null)
        {
            return Row(PlanStatus.ReadError, Text.Format(CoreStrings.StatusExifToolError, record.Error));
        }

        // Rule 1: a file that already has ANY offset tag is never modified.
        if (record.HasAnyOffset)
        {
            return Row(PlanStatus.HasOffset, Text.Format(CoreStrings.StatusHasOffset, record.ExistingOffset));
        }

        if (capture is not { } local)
        {
            return Row(PlanStatus.NoDate, CoreStrings.StatusNoDate);
        }

        var tz = GetZone(zone.ZoneId);
        if (tz is null)
        {
            return Row(PlanStatus.UnknownZone, Text.Format(CoreStrings.StatusUnknownZone, zone.ZoneId));
        }

        // A video's QuickTime CreateDate is UTC by the standard: the zone gives the offset of that instant and the local time.
        if (_videoTime == VideoTimePolicy.Utc && Media.MediaTypes.Classify(fullPath) == Media.MediaKind.Video && record.CreateDate is { } utc)
        {
            var offset = tz.GetUtcOffset(utc.InUtc().ToInstant());
            capture = utc.PlusSeconds(offset.Seconds);
            return Row(PlanStatus.WillWrite, Text.Format(CoreStrings.StatusWrite, OffsetFormatter.Format(offset)), offset);
        }

        var result = OffsetCalculator.Compute(tz, local, _ambiguousPolicy);
        return result.Status switch
        {
            PlanStatus.WillWrite => Row(PlanStatus.WillWrite, Text.Format(CoreStrings.StatusWrite, OffsetFormatter.Format(result.Offset!.Value)), result.Offset),
            PlanStatus.Ambiguous => Row(PlanStatus.Ambiguous, CoreStrings.StatusAmbiguous),
            PlanStatus.Nonexistent => Row(PlanStatus.Nonexistent, CoreStrings.StatusNonexistent),
            _ => Row(result.Status, Text.Format(CoreStrings.StatusSkipReason, result.Status)),
        };

        PlannedFile Row(PlanStatus status, string text, Offset? offset = null)
        {
            return new PlannedFile(fullPath, relative, capture, record.ExistingOffset, zone, offset, status, text);
        }
    }

    private DateTimeZone? GetZone(string zoneId)
    {
        if (!_zoneCache.TryGetValue(zoneId, out var zone))
        {
            zone = OffsetCalculator.FindZone(zoneId);
            _zoneCache[zoneId] = zone;
        }

        return zone;
    }
}
