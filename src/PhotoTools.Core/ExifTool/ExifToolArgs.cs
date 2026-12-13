using PhotoTools.Core.Localization;
using PhotoTools.Core.Model;

namespace PhotoTools.Core.ExifTool;

/// <summary>
/// Builders for the scan and write commands. Used for both the UI preview and the actual run,
/// so what the user sees is exactly what runs.
/// </summary>
public static class ExifToolArgs
{
    /// <summary>The three EXIF 2.31 offset tags, written together.</summary>
    public static readonly IReadOnlyList<string> OffsetTags = ["OffsetTimeOriginal", "OffsetTime", "OffsetTimeDigitized"];

    /// <summary>Built on each access so the explanation follows the current UI language.</summary>
    public static ExifToolArgument CharsetFilenameUtf8 => new(["-charset", "filename=utf8"], CoreStrings.ArgCharset);

    /// <summary>Read-only scan of capture dates and existing offsets.</summary>
    public static ExifToolCommand BuildScan(IReadOnlyList<string> files)
    {
        ExifToolArgument[] arguments =
        [
            CharsetFilenameUtf8,
            new("-json", CoreStrings.ArgJson),
            new("-n", CoreStrings.ArgRawValues),
            new("-DateTimeOriginal", CoreStrings.ArgReadDateTimeOriginal),
            new("-CreateDate", CoreStrings.ArgReadCreateDate),
            new("-OffsetTimeOriginal", CoreStrings.ArgReadOffsetTimeOriginal),
            new("-OffsetTime", CoreStrings.ArgReadOffsetTime),
            new("-OffsetTimeDigitized", CoreStrings.ArgReadOffsetTimeDigitized),
        ];
        return new ExifToolCommand(CoreStrings.CommandScanTitle, arguments, files);
    }

    /// <summary>Write all three offset tags with one offset value to a group of files.</summary>
    public static ExifToolCommand BuildWrite(string offset, IReadOnlyList<string> files, WriteOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var arguments = new List<ExifToolArgument>
        {
            CharsetFilenameUtf8,
            new(["-wm", "cg"], CoreStrings.ArgWriteModeCreate),
        };
        if (options.PreserveModificationTime)
        {
            arguments.Add(new ExifToolArgument("-P", CoreStrings.ArgPreserveTime));
        }

        if (options.OverwriteOriginal)
        {
            arguments.Add(new ExifToolArgument("-overwrite_original", CoreStrings.ArgOverwriteOriginal));
        }

        foreach (var tag in OffsetTags)
        {
            arguments.Add(new ExifToolArgument($"-{tag}={offset}", Text.Format(CoreStrings.ArgCreateTag, tag, offset)));
        }

        return new ExifToolCommand(Text.Format(CoreStrings.CommandWriteTitle, offset), arguments, files);
    }
}
