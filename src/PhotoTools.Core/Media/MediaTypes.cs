namespace PhotoTools.Core.Media;

/// <summary>What kind of media a file is, by extension.</summary>
public enum MediaKind
{
    /// <summary>Not a supported photo or video.</summary>
    None,

    /// <summary>A photo whose metadata is written into the file itself (JPEG, DNG, TIFF, HEIC, PNG).</summary>
    Photo,

    /// <summary>A camera raw file. Metadata goes to an XMP sidecar next to it (Lightroom Classic convention); the raw file is never modified.</summary>
    Raw,

    /// <summary>A video.</summary>
    Video,
}

/// <summary>Which media the file browser shows.</summary>
public enum MediaFilter
{
    All,
    Photos,
    Videos,
}

/// <summary>Extension lists and classification. Comparisons ignore case.</summary>
public static class MediaTypes
{
    /// <summary>Photos written in place.</summary>
    public static IReadOnlySet<string> PhotoExtensions { get; } = Set("jpg", "jpeg", "dng", "tif", "tiff", "heic", "heif", "png");

    /// <summary>Raw formats that get an XMP sidecar.</summary>
    public static IReadOnlySet<string> RawExtensions { get; } =
        Set("orf", "ori", "cr2", "cr3", "crw", "nef", "nrw", "arw", "srf", "sr2", "rw2", "rwl", "raf", "pef", "srw", "erf", "3fr", "iiq", "x3f", "mos", "mrw");

    /// <summary>Default video extensions (configurable later in settings).</summary>
    public const string DefaultVideoExtensions = "mp4,mov,m4v,mts,m2ts,avi";

    /// <summary>Video containers ExifTool can write (QuickTime based). MTS/M2TS/AVI are read-only for ExifTool.</summary>
    public static IReadOnlySet<string> WritableVideoExtensions { get; } = Set("mp4", "mov", "m4v", "3gp", "3g2");

    /// <summary>Classifies by extension. <paramref name="videoExtensions"/> overrides the default video list.</summary>
    public static MediaKind Classify(string path, IReadOnlySet<string>? videoExtensions = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        var ext = Path.GetExtension(path);
        if (ext.Length < 2)
        {
            return MediaKind.None;
        }

        ext = ext[1..];
        if (PhotoExtensions.Contains(ext))
        {
            return MediaKind.Photo;
        }

        if (RawExtensions.Contains(ext))
        {
            return MediaKind.Raw;
        }

        return (videoExtensions ?? DefaultVideoSet).Contains(ext) ? MediaKind.Video : MediaKind.None;
    }

    /// <summary>True when the kind passes the filter.</summary>
    public static bool Matches(MediaKind kind, MediaFilter filter)
    {
        return filter switch
        {
            MediaFilter.Photos => kind is MediaKind.Photo or MediaKind.Raw,
            MediaFilter.Videos => kind == MediaKind.Video,
            _ => kind != MediaKind.None,
        };
    }

    /// <summary>Sidecar path in the Lightroom Classic convention: same folder and base name, extension .xmp (IMG_0001.ORF → IMG_0001.xmp).</summary>
    public static string SidecarPath(string rawPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rawPath);
        return Path.ChangeExtension(rawPath, ".xmp");
    }

    /// <summary>Parses a comma separated extension list into a case-insensitive set.</summary>
    public static IReadOnlySet<string> ParseExtensions(string? list)
    {
        return new HashSet<string>(Files.ExtensionFilter.Parse(list), StringComparer.OrdinalIgnoreCase);
    }

    private static readonly IReadOnlySet<string> DefaultVideoSet = ParseExtensions(DefaultVideoExtensions);

    private static HashSet<string> Set(params string[] values)
    {
        return new HashSet<string>(values, StringComparer.OrdinalIgnoreCase);
    }
}
