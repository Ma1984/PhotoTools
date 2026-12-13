using ExifOffsetTool.Core.Model;

namespace ExifOffsetTool.Core.ExifTool;

/// <summary>
/// Builders for the scan and write commands. Used for both the UI preview and the actual run,
/// so what the user sees is exactly what runs.
/// </summary>
public static class ExifToolArgs
{
    /// <summary>The three EXIF 2.31 offset tags, written together.</summary>
    public static readonly IReadOnlyList<string> OffsetTags = ["OffsetTimeOriginal", "OffsetTime", "OffsetTimeDigitized"];

    public static ExifToolArgument CharsetFilenameUtf8 { get; } = new(
        ["-charset", "filename=utf8"],
        "File names in the argfile are UTF-8, so paths with diacritics or other non-ASCII characters work (needed on Windows).");

    /// <summary>Read-only scan of capture dates and existing offsets.</summary>
    public static ExifToolCommand BuildScan(IReadOnlyList<string> files)
    {
        ExifToolArgument[] arguments =
        [
            CharsetFilenameUtf8,
            new("-json", "Output one JSON object per file, keyed by tag name. Nothing is written."),
            new("-n", "Print raw values without formatting, so dates come back as \"yyyy:MM:dd HH:mm:ss\"."),
            new("-DateTimeOriginal", "Read the capture time (EXIF DateTimeOriginal), used to compute the offset."),
            new("-CreateDate", "Read CreateDate, the fallback capture time when DateTimeOriginal is missing."),
            new("-OffsetTimeOriginal", "Read the existing offset of DateTimeOriginal; if present the file is never modified."),
            new("-OffsetTime", "Read the existing offset of ModifyDate; if present the file is never modified."),
            new("-OffsetTimeDigitized", "Read the existing offset of CreateDate; if present the file is never modified."),
        ];
        return new ExifToolCommand("Scan (read-only)", arguments, files);
    }

    /// <summary>Write all three offset tags with one offset value to a group of files.</summary>
    public static ExifToolCommand BuildWrite(string offset, IReadOnlyList<string> files, WriteOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var arguments = new List<ExifToolArgument>
        {
            CharsetFilenameUtf8,
            new(["-wm", "cg"],
                "Write mode create-only: create tags that do not exist, never overwrite an existing tag. "
                + "Safety net in case a file got an offset after the scan."),
        };
        if (options.PreserveModificationTime)
        {
            arguments.Add(new ExifToolArgument("-P", "Preserve the file's modification date/time (the file system timestamp stays unchanged)."));
        }

        if (options.OverwriteOriginal)
        {
            arguments.Add(new ExifToolArgument("-overwrite_original", "Do not keep a backup: the file is replaced in place, no <name>_original copy is made."));
        }

        foreach (var tag in OffsetTags)
        {
            arguments.Add(new ExifToolArgument($"-{tag}={offset}", $"Create {tag} with the value {offset}."));
        }

        return new ExifToolCommand($"Write {offset}", arguments, files);
    }
}
