using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Media;
using PhotoTools.Core.Model;

namespace PhotoTools.Core.TimeShift;

/// <summary>Where the new dates of a file go.</summary>
public enum ShiftTarget
{
    /// <summary>EXIF (and XMP, where present) dates inside a JPEG/DNG/TIFF/HEIC.</summary>
    Photo,

    /// <summary>The XMP sidecar of a raw file, edited in place.</summary>
    ExistingSidecar,

    /// <summary>A raw file without sidecar: NAME.xmp is created from it; the raw file is only read.</summary>
    NewSidecar,
}

public enum ShiftStatus
{
    WillWrite,
    NoShift,
    NoDate,
    ReadError,
}

/// <summary>One date tag of a file: what it holds now and what it will hold.</summary>
public sealed record ShiftedTag(string WriteTag, ExifDate Old, ExifDate New);

/// <summary>The plan for one file.</summary>
public sealed record TimeShiftFile(
    string FullPath,
    ShiftTarget Target,
    ShiftStatus Status,
    ExifDate? Capture,
    ExifDate? NewCapture,
    IReadOnlyList<ShiftedTag> Tags,
    string? Model,
    string? Error = null)
{
    /// <summary>The file ExifTool writes: the photo itself or the raw file's sidecar.</summary>
    public string WritePath => Target == ShiftTarget.Photo ? FullPath : MediaTypes.SidecarPath(FullPath);
}

/// <summary>
/// Moves the capture time of photos by a fixed number of seconds. Every date that is present moves:
/// DateTimeOriginal, CreateDate and ModifyDate in EXIF, and the XMP dates (with their zone suffix kept).
/// Raw files are never modified: their dates go to the XMP sidecar, Lightroom Classic style.
/// </summary>
public sealed class TimeShiftPlan
{
    private TimeShiftPlan(IReadOnlyList<TimeShiftFile> files, long shiftSeconds)
    {
        Files = files;
        ShiftSeconds = shiftSeconds;
        WriteFiles = [.. files.Where(f => f.Status == ShiftStatus.WillWrite)];
    }

    public static TimeShiftPlan Empty { get; } = new([], 0);

    public IReadOnlyList<TimeShiftFile> Files { get; }

    public IReadOnlyList<TimeShiftFile> WriteFiles { get; }

    public long ShiftSeconds { get; }

    public int Count(ShiftStatus status)
    {
        return Files.Count(f => f.Status == status);
    }

    /// <summary>The single write command, or null when nothing will be written.</summary>
    public ExifToolCommand? BuildCommand(WriteOptions options)
    {
        return WriteFiles.Count == 0 ? null : TimeShiftArgs.BuildWrite(WriteFiles, options);
    }

    /// <param name="readings">What the read command reported.</param>
    /// <param name="shiftSeconds">Positive: later, negative: earlier.</param>
    public static TimeShiftPlan Create(IEnumerable<TimeShiftReading> readings, long shiftSeconds)
    {
        ArgumentNullException.ThrowIfNull(readings);
        return new TimeShiftPlan([.. readings.Select(r => PlanFile(r, shiftSeconds))], shiftSeconds);
    }

    private static TimeShiftFile PlanFile(TimeShiftReading reading, long shift)
    {
        var raw = MediaTypes.Classify(reading.FullPath) == MediaKind.Raw;
        var target = !raw ? ShiftTarget.Photo : reading.SidecarTags is null ? ShiftTarget.NewSidecar : ShiftTarget.ExistingSidecar;
        if (reading.Error is not null)
        {
            return new TimeShiftFile(reading.FullPath, target, ShiftStatus.ReadError, null, null, [], reading.Model, reading.Error);
        }

        var current = raw ? RawDates(reading) : PhotoDates(reading);
        var tags = current.Select(c => new ShiftedTag(c.WriteTag, c.Date, c.Date.Plus(shift))).ToList();
        var capture = tags.FirstOrDefault(t => t.WriteTag.EndsWith("DateTimeOriginal", StringComparison.Ordinal))
            ?? tags.FirstOrDefault(t => t.WriteTag.EndsWith("CreateDate", StringComparison.Ordinal));
        var status = capture is null ? ShiftStatus.NoDate : shift == 0 ? ShiftStatus.NoShift : ShiftStatus.WillWrite;
        return new TimeShiftFile(reading.FullPath, target, status, capture?.Old, capture?.New, tags, reading.Model);
    }

    private static List<(string WriteTag, ExifDate Date)> PhotoDates(TimeShiftReading reading)
    {
        (string Read, string Write)[] map =
        [
            ("EXIF:DateTimeOriginal", "EXIF:DateTimeOriginal"),
            ("XMP:DateTimeOriginal", "XMP-exif:DateTimeOriginal"),
            ("EXIF:CreateDate", "EXIF:CreateDate"),
            ("XMP:CreateDate", "XMP-xmp:CreateDate"),
            ("XMP:DateCreated", "XMP-photoshop:DateCreated"),
            ("EXIF:ModifyDate", "EXIF:ModifyDate"),
            ("XMP:ModifyDate", "XMP-xmp:ModifyDate"),
        ];
        var result = new List<(string, ExifDate)>();
        foreach (var (read, write) in map)
        {
            if (ExifDate.TryParse(reading.Tags.GetValueOrDefault(read), out var date))
            {
                result.Add((write, date));
            }
        }

        return result;
    }

    /// <summary>Sidecar values win over the raw file's (that is what Lightroom shows); DateCreated follows DateTimeOriginal.</summary>
    private static List<(string WriteTag, ExifDate Date)> RawDates(TimeShiftReading reading)
    {
        var sidecar = reading.SidecarTags ?? new Dictionary<string, string>();
        bool Get(string sidecarKey, string? rawKey, out ExifDate date)
        {
            return ExifDate.TryParse(sidecar.GetValueOrDefault(sidecarKey), out date)
                || (rawKey is not null && ExifDate.TryParse(reading.Tags.GetValueOrDefault(rawKey), out date));
        }

        var result = new List<(string, ExifDate)>();
        if (Get("XMP:DateTimeOriginal", "EXIF:DateTimeOriginal", out var original))
        {
            result.Add(("XMP-exif:DateTimeOriginal", original));
            result.Add(("XMP-photoshop:DateCreated", Get("XMP:DateCreated", null, out var created) ? created : original));
        }

        if (Get("XMP:CreateDate", "EXIF:CreateDate", out var create))
        {
            result.Add(("XMP-xmp:CreateDate", create));
        }

        if (Get("XMP:ModifyDate", "EXIF:ModifyDate", out var modify))
        {
            result.Add(("XMP-xmp:ModifyDate", modify));
        }

        return result;
    }
}
