namespace ExifOffsetTool.Core.Model;

/// <summary>The time zone chosen for a file and why.</summary>
/// <param name="ZoneId">IANA zone id.</param>
/// <param name="Source">Default zone or explicit folder zone.</param>
/// <param name="SourceFolder">The folder that defines the zone (null for the default zone).</param>
public sealed record ZoneResolution(string ZoneId, ZoneSource Source, string? SourceFolder)
{
    /// <summary>Short label such as "Europe/Prague (default)" or "Asia/Kolkata (folder)".</summary>
    public string Display => Source == ZoneSource.Default ? $"{ZoneId} (default)" : $"{ZoneId} (folder)";
}
