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
            new("-CreationDate", CoreStrings.ArgReadCreationDate),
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

    /// <summary>
    /// Time zone for raw files, written to their XMP sidecars (Lightroom Classic convention): XMP dates carry the offset
    /// ("2024:07:15 12:00:00+02:00"). One ExifTool call with one -execute block per file, because every file has its own
    /// capture time. A missing sidecar is created from the raw file with -o (never overwriting); the raw file is only read.
    /// </summary>
    /// <param name="files">Raw file and the XMP date with offset for it.</param>
    /// <param name="options">-P and backups apply to existing sidecars.</param>
    /// <param name="fileExists">Sidecar existence check; default <see cref="File.Exists(string)"/>.</param>
    public static ExifToolCommand BuildSidecarDates(IReadOnlyList<(string RawPath, string XmpDate)> files, WriteOptions options, Func<string, bool>? fileExists = null)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(options);
        fileExists ??= File.Exists;
        var arguments = new List<ExifToolArgument>();
        for (var i = 0; i < files.Count; i++)
        {
            var (raw, date) = files[i];
            var sidecar = Media.MediaTypes.SidecarPath(raw);
            arguments.Add(CharsetFilenameUtf8);
            if (fileExists(sidecar))
            {
                if (options.PreserveModificationTime)
                {
                    arguments.Add(new ExifToolArgument("-P", CoreStrings.ArgPreserveTime));
                }

                if (options.OverwriteOriginal)
                {
                    arguments.Add(new ExifToolArgument("-overwrite_original", CoreStrings.ArgOverwriteOriginal));
                }

                AddDates(date);
                arguments.Add(new ExifToolArgument(sidecar, CoreStrings.ArgExistingSidecar));
            }
            else
            {
                arguments.Add(new ExifToolArgument(["-o", sidecar], CoreStrings.ArgNewSidecar));
                arguments.Add(new ExifToolArgument(["-tagsFromFile", "@", "-all"], CoreStrings.ArgCopyRawMetadata));
                AddDates(date);
                arguments.Add(new ExifToolArgument(raw, CoreStrings.ArgRawSource));
            }

            if (i < files.Count - 1)
            {
                arguments.Add(new ExifToolArgument("-execute", CoreStrings.ArgExecute));
            }
        }

        return new ExifToolCommand(Text.Format(CoreStrings.CommandSidecarTitle, files.Count), arguments, []);

        void AddDates(string date)
        {
            arguments.Add(new ExifToolArgument($"-XMP-exif:DateTimeOriginal={date}", CoreStrings.ArgXmpDateTimeOriginal));
            arguments.Add(new ExifToolArgument($"-XMP-photoshop:DateCreated={date}", CoreStrings.ArgXmpDateCreated));
        }
    }

    /// <summary>
    /// Writes the time zone into videos (MP4, MOV): the local creation date with its offset as QuickTime Keys
    /// CreationDate and XMP DateTimeOriginal, one ExifTool run per file joined with -execute. QuickTime CreateDate
    /// stays as it is (UTC by the standard).
    /// </summary>
    /// <param name="files">Each video with its local date and offset ("2026:09:14 18:42:07+02:00").</param>
    /// <param name="options">Backups and modification time.</param>
    public static ExifToolCommand BuildVideoDates(IReadOnlyList<(string Path, string Date)> files, WriteOptions options)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(options);
        var arguments = new List<ExifToolArgument>();
        for (var i = 0; i < files.Count; i++)
        {
            var (path, date) = files[i];
            arguments.Add(CharsetFilenameUtf8);
            if (options.PreserveModificationTime)
            {
                arguments.Add(new ExifToolArgument("-P", CoreStrings.ArgPreserveTime));
            }

            if (options.OverwriteOriginal)
            {
                arguments.Add(new ExifToolArgument("-overwrite_original", CoreStrings.ArgOverwriteOriginal));
            }

            arguments.Add(new ExifToolArgument($"-Keys:CreationDate={date}", CoreStrings.ArgKeysCreationDate));
            arguments.Add(new ExifToolArgument($"-XMP-exif:DateTimeOriginal={date}", CoreStrings.ArgXmpDateTimeOriginal));
            arguments.Add(new ExifToolArgument(path, CoreStrings.ArgVideoFile));
            if (i < files.Count - 1)
            {
                arguments.Add(new ExifToolArgument("-execute", CoreStrings.ArgExecute));
            }
        }

        return new ExifToolCommand(Text.Format(CoreStrings.CommandVideoTitle, files.Count), arguments, []);
    }
}
