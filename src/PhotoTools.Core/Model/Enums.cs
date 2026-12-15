namespace PhotoTools.Core.Model;

/// <summary>What to do with a local capture time that occurs twice (DST end, clocks go back).</summary>
public enum AmbiguousTimePolicy
{
    /// <summary>Do not touch the file (default).</summary>
    Skip,

    /// <summary>Use the first occurrence (the offset that was in force before the clocks went back, e.g. +02:00 in Prague).</summary>
    Earlier,

    /// <summary>Use the second occurrence (the offset in force after the clocks went back, e.g. +01:00 in Prague).</summary>
    Later,
}

/// <summary>Where the time zone used for a file came from.</summary>
public enum ZoneSource
{
    /// <summary>The configured default zone.</summary>
    Default,

    /// <summary>An explicit zone set on the file's folder or one of its ancestors.</summary>
    Folder,
}

/// <summary>Outcome of planning for a single file.</summary>
public enum PlanStatus
{
    /// <summary>The file has no offset and will get all three offset tags.</summary>
    WillWrite,

    /// <summary>The file already has at least one offset tag and is never modified.</summary>
    HasOffset,

    /// <summary>Neither DateTimeOriginal nor CreateDate holds a usable date.</summary>
    NoDate,

    /// <summary>The local capture time occurs twice (DST end) and the policy is Skip.</summary>
    Ambiguous,

    /// <summary>The local capture time does not exist in the zone (DST start gap).</summary>
    Nonexistent,

    /// <summary>OneDrive online-only placeholder; reading it would trigger a download (Windows only).</summary>
    CloudOnly,

    /// <summary>ExifTool reported an error for the file or did not return it.</summary>
    ReadError,

    /// <summary>The resolved time zone id is not known to the bundled tz database.</summary>
    UnknownZone,
}

/// <summary>How a video's QuickTime CreateDate is to be read.</summary>
public enum VideoTimePolicy
{
    /// <summary>UTC, as the QuickTime standard says (phones, most current cameras).</summary>
    Utc,

    /// <summary>Local time of the camera's clock (some older or action cameras).</summary>
    Local,
}
