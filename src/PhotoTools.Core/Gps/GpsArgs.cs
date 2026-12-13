using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Model;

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
            new("-json", "Output one JSON object per file. Nothing is written."),
            new("-n", "Raw numbers: signed decimal degrees, negative for south and west."),
            new("-GPSLatitude", "Read the latitude (from EXIF, XMP or QuickTime GPSCoordinates)."),
            new("-GPSLongitude", "Read the longitude."),
        ];
        return new ExifToolCommand("Read GPS (read-only)", arguments, files);
    }

    /// <summary>One write command for one target kind and one position.</summary>
    public static ExifToolCommand BuildWrite(GpsTarget target, GeoPoint point, IReadOnlyList<string> files, WriteOptions options)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(options);
        var arguments = new List<ExifToolArgument> { ExifToolArgs.CharsetFilenameUtf8 };
        var title = $"Write GPS {point} – {TargetTitle(target)}";

        if (target == GpsTarget.NewSidecar)
        {
            arguments.Add(new ExifToolArgument(
                ["-o", "%d%f.xmp"],
                "Create a new XMP sidecar next to each raw file (IMG_0001.ORF → IMG_0001.xmp, the Lightroom Classic name). "
                + "ExifTool copies the raw file's metadata into it and adds the position; the raw file is not modified. "
                + "Fails for a file whose sidecar already exists, so nothing is ever overwritten by accident."));
        }
        else
        {
            if (target == GpsTarget.PhotoXmpUpdate)
            {
                arguments.Add(new ExifToolArgument(["-wm", "w"], "Write mode edit-only: change XMP GPS tags that already exist, never add new ones."));
            }

            if (options.PreserveModificationTime)
            {
                arguments.Add(new ExifToolArgument("-P", "Preserve the file's modification date/time."));
            }

            if (options.OverwriteOriginal)
            {
                arguments.Add(new ExifToolArgument("-overwrite_original", "Do not keep a backup: no <name>_original copy is made."));
            }
        }

        switch (target)
        {
            case GpsTarget.PhotoInPlace:
                arguments.Add(new ExifToolArgument($"-EXIF:GPSLatitude={point.AbsLatitudeText}", "EXIF latitude (absolute value)."));
                arguments.Add(new ExifToolArgument($"-EXIF:GPSLatitudeRef={point.LatitudeRef}", "EXIF latitude reference: N or S."));
                arguments.Add(new ExifToolArgument($"-EXIF:GPSLongitude={point.AbsLongitudeText}", "EXIF longitude (absolute value)."));
                arguments.Add(new ExifToolArgument($"-EXIF:GPSLongitudeRef={point.LongitudeRef}", "EXIF longitude reference: E or W."));
                break;
            case GpsTarget.Video:
                AddXmp(arguments, point);
                arguments.Add(new ExifToolArgument(
                    $"-Keys:GPSCoordinates={point}",
                    "QuickTime Keys location (com.apple.quicktime.location.ISO6709), read by phones, Apple Photos and Google Photos."));
                arguments.Add(new ExifToolArgument(
                    $"-UserData:GPSCoordinates={point}",
                    "QuickTime UserData location (©xyz), written by many cameras and Android phones; updated so no stale position remains."));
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

    public static string TargetTitle(GpsTarget target)
    {
        return target switch
        {
            GpsTarget.PhotoInPlace => "photos (EXIF)",
            GpsTarget.PhotoXmpUpdate => "photos (existing XMP GPS)",
            GpsTarget.Video => "videos (XMP + QuickTime)",
            GpsTarget.ExistingSidecar => "raw files (existing XMP sidecars)",
            GpsTarget.NewSidecar => "raw files (new XMP sidecars)",
            _ => target.ToString(),
        };
    }

    private static void AddXmp(List<ExifToolArgument> arguments, GeoPoint point)
    {
        arguments.Add(new ExifToolArgument($"-XMP-exif:GPSLatitude={point.LatitudeText}", "XMP latitude (signed, ExifTool stores it with N/S), read by Lightroom Classic."));
        arguments.Add(new ExifToolArgument($"-XMP-exif:GPSLongitude={point.LongitudeText}", "XMP longitude (signed, stored with E/W)."));
    }
}
