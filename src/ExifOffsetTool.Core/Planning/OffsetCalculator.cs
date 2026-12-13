using ExifOffsetTool.Core.Model;
using NodaTime;

namespace ExifOffsetTool.Core.Planning;

/// <summary>Result of mapping a local capture time into a zone.</summary>
public readonly record struct OffsetResult(Offset? Offset, PlanStatus Status)
{
    public bool Success => Offset.HasValue;
}

/// <summary>Computes the UTC offset of a zone at a local time, handling DST gaps and overlaps explicitly.</summary>
public static class OffsetCalculator
{
    /// <summary>Returns null for an unknown zone id.</summary>
    public static DateTimeZone? FindZone(string zoneId)
    {
        return DateTimeZoneProviders.Tzdb.GetZoneOrNull(zoneId);
    }

    /// <summary>All zone ids of the bundled tz database, sorted.</summary>
    public static IReadOnlyList<string> AllZoneIds { get; } = [.. DateTimeZoneProviders.Tzdb.Ids.Order(StringComparer.Ordinal)];

    /// <summary>The tz database version bundled with NodaTime, e.g. "2025b".</summary>
    public static string TzdbVersion => DateTimeZoneProviders.Tzdb.VersionId;

    public static OffsetResult Compute(DateTimeZone zone, LocalDateTime local, AmbiguousTimePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(zone);
        var mapping = zone.MapLocal(local);
        return mapping.Count switch
        {
            1 => new OffsetResult(mapping.Single().Offset, PlanStatus.WillWrite),
            0 => new OffsetResult(null, PlanStatus.Nonexistent),
            _ => policy switch
            {
                AmbiguousTimePolicy.Earlier => new OffsetResult(mapping.First().Offset, PlanStatus.WillWrite),
                AmbiguousTimePolicy.Later => new OffsetResult(mapping.Last().Offset, PlanStatus.WillWrite),
                _ => new OffsetResult(null, PlanStatus.Ambiguous),
            },
        };
    }
}
