using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Model;
using PhotoTools.Core.Localization;

namespace PhotoTools.Core.Gps;

/// <summary>How the position reaches a file.</summary>
public enum GpsTarget
{
    /// <summary>EXIF GPS tags inside a JPEG/DNG/TIFF/HEIC/PNG.</summary>
    PhotoInPlace,

    /// <summary>Same files: refresh XMP GPS tags only where the file already has them, so EXIF and XMP never disagree.</summary>
    PhotoXmpUpdate,

    /// <summary>XMP and QuickTime GPS tags inside an MP4/MOV.</summary>
    Video,

    /// <summary>An XMP sidecar that already exists next to a raw file; it is edited in place.</summary>
    ExistingSidecar,

    /// <summary>A raw file without sidecar; ExifTool creates IMG_0001.xmp from it. The raw file itself is only read.</summary>
    NewSidecar,

    /// <summary>Remove the position from photos: the EXIF GPS block and the XMP GPS tags.</summary>
    RemovePhoto,

    /// <summary>Remove the position from videos: XMP, QuickTime Keys and UserData.</summary>
    RemoveVideo,

    /// <summary>Remove the position from the XMP sidecars of raw files (the raw files are not touched).</summary>
    RemoveSidecar,
}

/// <summary>Builders for GPS read and write commands, shared by the UI preview and the actual run.</summary>
public static class GpsArgs
{
    /// <summary>Read-only: signed decimal latitude/longitude (Composite tags cover EXIF, XMP and QuickTime).</summary>
    public static ExifToolCommand BuildRead(IReadOnlyList<string> files)
    {
        ExifToolArgument[] arguments =
        [
            ExifToolArgs.CharsetFilenameUtf8,
            new("-json", CoreStrings.GpsArgJson),
            new("-n", CoreStrings.GpsArgRawNumbers),
            new("-GPSLatitude", CoreStrings.GpsArgReadLatitude),
            new("-GPSLongitude", CoreStrings.GpsArgReadLongitude),
        ];
        return new ExifToolCommand(CoreStrings.GpsReadTitle, arguments, files);
    }

    /// <summary>One write command for one target kind and one position.</summary>
    public static ExifToolCommand BuildWrite(GpsTarget target, GeoPoint point, IReadOnlyList<string> files, WriteOptions options)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(options);
        var arguments = new List<ExifToolArgument> { ExifToolArgs.CharsetFilenameUtf8 };
        var title = Text.Format(CoreStrings.GpsWriteTitle, point, TargetTitle(target));

        if (target == GpsTarget.NewSidecar)
        {
            arguments.Add(new ExifToolArgument(
                ["-o", "%d%f.xmp"],
                CoreStrings.GpsArgNewSidecar));
            arguments.Add(new ExifToolArgument(["-tagsFromFile", "@", "-all"], CoreStrings.ArgCopyRawMetadata));
        }
        else
        {
            if (target == GpsTarget.PhotoXmpUpdate)
            {
                arguments.Add(new ExifToolArgument(["-wm", "w"], CoreStrings.GpsArgEditOnly));
            }

            if (options.PreserveModificationTime)
            {
                arguments.Add(new ExifToolArgument("-P", CoreStrings.GpsArgPreserveTime));
            }

            if (options.OverwriteOriginal)
            {
                arguments.Add(new ExifToolArgument("-overwrite_original", CoreStrings.GpsArgOverwriteOriginal));
            }
        }

        switch (target)
        {
            case GpsTarget.PhotoInPlace:
                arguments.Add(new ExifToolArgument($"-EXIF:GPSLatitude={point.AbsLatitudeText}", CoreStrings.GpsArgExifLatitude));
                arguments.Add(new ExifToolArgument($"-EXIF:GPSLatitudeRef={point.LatitudeRef}", CoreStrings.GpsArgExifLatitudeRef));
                arguments.Add(new ExifToolArgument($"-EXIF:GPSLongitude={point.AbsLongitudeText}", CoreStrings.GpsArgExifLongitude));
                arguments.Add(new ExifToolArgument($"-EXIF:GPSLongitudeRef={point.LongitudeRef}", CoreStrings.GpsArgExifLongitudeRef));
                break;
            case GpsTarget.Video:
                AddXmp(arguments, point);
                arguments.Add(new ExifToolArgument(
                    $"-Keys:GPSCoordinates={point}",
                    CoreStrings.GpsArgKeysLocation));
                arguments.Add(new ExifToolArgument(
                    $"-UserData:GPSCoordinates={point}",
                    CoreStrings.GpsArgUserDataLocation));
                break;
            case GpsTarget.PhotoXmpUpdate:
            case GpsTarget.ExistingSidecar:
            case GpsTarget.NewSidecar:
                AddXmp(arguments, point);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(target), target, null);
        }

        return new ExifToolCommand(title, arguments, files);
    }

    /// <summary>Removes the position from the files of a removal target.</summary>
    public static ExifToolCommand BuildRemove(GpsTarget target, IReadOnlyList<string> files, WriteOptions options)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(options);
        var arguments = new List<ExifToolArgument> { ExifToolArgs.CharsetFilenameUtf8 };
        if (options.PreserveModificationTime)
        {
            arguments.Add(new ExifToolArgument("-P", CoreStrings.GpsArgPreserveTime));
        }

        if (options.OverwriteOriginal)
        {
            arguments.Add(new ExifToolArgument("-overwrite_original", CoreStrings.GpsArgOverwriteOriginal));
        }

        switch (target)
        {
            case GpsTarget.RemovePhoto:
                arguments.Add(new ExifToolArgument("-gps:all=", CoreStrings.GpsArgRemoveExif));
                arguments.Add(new ExifToolArgument("-XMP-exif:GPS*=", CoreStrings.GpsArgRemoveXmp));
                break;
            case GpsTarget.RemoveVideo:
                arguments.Add(new ExifToolArgument("-XMP-exif:GPS*=", CoreStrings.GpsArgRemoveXmp));
                arguments.Add(new ExifToolArgument("-Keys:GPSCoordinates=", CoreStrings.GpsArgRemoveQuickTime));
                arguments.Add(new ExifToolArgument("-UserData:GPSCoordinates=", CoreStrings.GpsArgRemoveQuickTime));
                arguments.Add(new ExifToolArgument("-ItemList:GPSCoordinates=", CoreStrings.GpsArgRemoveQuickTime));
                break;
            case GpsTarget.RemoveSidecar:
                arguments.Add(new ExifToolArgument("-XMP-exif:GPS*=", CoreStrings.GpsArgRemoveXmp));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(target), target, null);
        }

        return new ExifToolCommand(Text.Format(CoreStrings.GpsRemoveTitle, TargetTitle(target)), arguments, files);
    }

    public static string TargetTitle(GpsTarget target)
    {
        return target switch
        {
            GpsTarget.PhotoInPlace => CoreStrings.GpsTargetPhotoInPlace,
            GpsTarget.PhotoXmpUpdate => CoreStrings.GpsTargetPhotoXmpUpdate,
            GpsTarget.Video => CoreStrings.GpsTargetVideo,
            GpsTarget.ExistingSidecar => CoreStrings.GpsTargetExistingSidecar,
            GpsTarget.NewSidecar => CoreStrings.GpsTargetNewSidecar,
            GpsTarget.RemovePhoto => CoreStrings.GpsTargetPhotoInPlace,
            GpsTarget.RemoveVideo => CoreStrings.GpsTargetVideo,
            GpsTarget.RemoveSidecar => CoreStrings.GpsTargetExistingSidecar,
            _ => target.ToString(),
        };
    }

    private static void AddXmp(List<ExifToolArgument> arguments, GeoPoint point)
    {
        arguments.Add(new ExifToolArgument($"-XMP-exif:GPSLatitude={point.LatitudeText}", CoreStrings.GpsArgXmpLatitude));
        arguments.Add(new ExifToolArgument($"-XMP-exif:GPSLongitude={point.LongitudeText}", CoreStrings.GpsArgXmpLongitude));
    }
}
