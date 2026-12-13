using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Model;

namespace PhotoTools.Core.TimeShift;

/// <summary>Builders for the time shift read and write commands, shared by the UI preview and the actual run.</summary>
public static class TimeShiftArgs
{
    /// <summary>The tags read, as reported with -G0 ("family 0" group names).</summary>
    public static readonly IReadOnlyList<string> ReadTags =
    [
        "EXIF:DateTimeOriginal", "EXIF:CreateDate", "EXIF:ModifyDate",
        "XMP:DateTimeOriginal", "XMP:DateCreated", "XMP:CreateDate", "XMP:ModifyDate",
    ];

    /// <summary>Read-only: all capture/modify dates and the camera model.</summary>
    public static ExifToolCommand BuildRead(IReadOnlyList<string> files)
    {
        var arguments = new List<ExifToolArgument>
        {
            ExifToolArgs.CharsetFilenameUtf8,
            new("-json", CoreStrings.ArgJson),
            new("-n", CoreStrings.ArgRawValues),
            new("-G0", CoreStrings.ShiftArgGroups),
            new("-a", CoreStrings.ShiftArgDuplicates),
        };
        foreach (var tag in ReadTags)
        {
            arguments.Add(new ExifToolArgument($"-{tag}", Text.Format(CoreStrings.ShiftArgRead, tag)));
        }

        arguments.Add(new ExifToolArgument("-EXIF:Model", CoreStrings.ShiftArgReadModel));
        return new ExifToolCommand(CoreStrings.ShiftReadTitle, arguments, files);
    }

    /// <summary>
    /// One ExifTool call with one -execute block per file, because every file gets its own new values. Photos are
    /// edited in place; raw files only through their XMP sidecar (created from the raw file when missing).
    /// </summary>
    public static ExifToolCommand BuildWrite(IReadOnlyList<TimeShiftFile> files, WriteOptions options)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(options);
        var arguments = new List<ExifToolArgument>();
        for (var i = 0; i < files.Count; i++)
        {
            var file = files[i];
            arguments.Add(ExifToolArgs.CharsetFilenameUtf8);
            if (file.Target == ShiftTarget.NewSidecar)
            {
                arguments.Add(new ExifToolArgument(["-o", file.WritePath], CoreStrings.ArgNewSidecar));
                arguments.Add(new ExifToolArgument(["-tagsFromFile", "@", "-all"], CoreStrings.ArgCopyRawMetadata));
            }
            else
            {
                if (options.PreserveModificationTime)
                {
                    arguments.Add(new ExifToolArgument("-P", CoreStrings.ArgPreserveTime));
                }

                if (options.OverwriteOriginal)
                {
                    arguments.Add(new ExifToolArgument("-overwrite_original", CoreStrings.ArgOverwriteOriginal));
                }
            }

            foreach (var tag in file.Tags)
            {
                arguments.Add(new ExifToolArgument($"-{tag.WriteTag}={tag.New}", Text.Format(CoreStrings.ShiftArgWrite, tag.WriteTag, tag.Old)));
            }

            arguments.Add(file.Target switch
            {
                ShiftTarget.NewSidecar => new ExifToolArgument(file.FullPath, CoreStrings.ArgRawSource),
                ShiftTarget.ExistingSidecar => new ExifToolArgument(file.WritePath, CoreStrings.ArgExistingSidecar),
                _ => new ExifToolArgument(file.FullPath, CoreStrings.ShiftArgPhoto),
            });

            if (i < files.Count - 1)
            {
                arguments.Add(new ExifToolArgument("-execute", CoreStrings.ArgExecute));
            }
        }

        return new ExifToolCommand(Text.Format(CoreStrings.ShiftWriteTitle, files.Count), arguments, []);
    }
}
