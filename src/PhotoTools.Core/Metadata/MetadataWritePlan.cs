using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Media;
using PhotoTools.Core.Model;

namespace PhotoTools.Core.Metadata;

/// <summary>Where the values of a file are written.</summary>
public enum MetadataTarget
{
    /// <summary>XMP inside a JPEG/DNG/TIFF/HEIC/PNG (EXIF:Rating too when the photo already has it).</summary>
    Photo,

    /// <summary>XMP inside an MP4/MOV/M4V.</summary>
    Video,

    /// <summary>The XMP sidecar of a raw file, edited in place.</summary>
    ExistingSidecar,

    /// <summary>A raw file without sidecar: NAME.xmp is created from it; the raw file is only read.</summary>
    NewSidecar,
}

/// <summary>One ExifTool call: the same assignments for several files.</summary>
public sealed record MetadataWriteGroup(MetadataTarget Target, IReadOnlyList<ExifToolArgument> Operations, IReadOnlyList<string> Files)
{
    public ExifToolCommand BuildCommand(WriteOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var arguments = new List<ExifToolArgument> { ExifToolArgs.CharsetFilenameUtf8 };
        if (Target == MetadataTarget.NewSidecar)
        {
            arguments.Add(new ExifToolArgument(["-o", "%d%f.xmp"], CoreStrings.GpsArgNewSidecar));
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

        arguments.Add(new ExifToolArgument("-E", CoreStrings.MetaArgEscape));
        if (Operations.Any(o => o.Tokens.Any(t => t.StartsWith("-IPTC:", StringComparison.Ordinal))))
        {
            arguments.Add(new ExifToolArgument("-codedcharacterset=utf8", CoreStrings.KwArgIptcUtf8));
        }

        arguments.AddRange(Operations);
        return new ExifToolCommand(Text.Format(CoreStrings.MetaWriteTitle, Files.Count, MetadataWritePlan.TargetTitle(Target)), arguments, Files);
    }
}

/// <summary>A file whose values cannot be written.</summary>
public sealed record MetadataSkippedFile(string FullPath, string Reason);

/// <summary>Turns per-file rating/label changes into ExifTool calls, grouped by target and identical assignments.</summary>
public sealed class MetadataWritePlan
{
    private MetadataWritePlan(IReadOnlyList<MetadataWriteGroup> groups, IReadOnlyList<MetadataSkippedFile> skipped, int fileCount)
    {
        Groups = groups;
        Skipped = skipped;
        FileCount = fileCount;
    }

    public static MetadataWritePlan Empty { get; } = new([], [], 0);

    public IReadOnlyList<MetadataWriteGroup> Groups { get; }

    public IReadOnlyList<MetadataSkippedFile> Skipped { get; }

    public int FileCount { get; }

    public static string TargetTitle(MetadataTarget target)
    {
        return target switch
        {
            MetadataTarget.Photo => CoreStrings.GpsTargetPhotoInPlace,
            MetadataTarget.Video => CoreStrings.GpsTargetVideo,
            MetadataTarget.ExistingSidecar => CoreStrings.GpsTargetExistingSidecar,
            _ => CoreStrings.GpsTargetNewSidecar,
        };
    }

    /// <summary>One file's change: the new value per changed field (empty = remove the tag).</summary>
    public sealed record FileChange(string FullPath, IReadOnlyDictionary<MetadataField, string> Values, bool HasExifRating = false, bool HasIptc = false);

    public static MetadataWritePlan Create(IEnumerable<FileChange> changes, IReadOnlySet<string>? videoExtensions = null, Func<string, bool>? fileExists = null)
    {
        ArgumentNullException.ThrowIfNull(changes);
        fileExists ??= File.Exists;
        var buckets = new Dictionary<string, (MetadataTarget Target, IReadOnlyList<ExifToolArgument> Ops, List<string> Files)>(StringComparer.Ordinal);
        var order = new List<string>();
        var skipped = new List<MetadataSkippedFile>();
        var count = 0;
        foreach (var change in changes)
        {
            if (change.Values.Count == 0)
            {
                continue;
            }

            MetadataTarget target;
            var file = change.FullPath;
            switch (MediaTypes.Classify(file, videoExtensions))
            {
                case MediaKind.Photo:
                    target = MetadataTarget.Photo;
                    break;
                case MediaKind.Raw:
                    var sidecar = MediaTypes.SidecarPath(file);
                    target = fileExists(sidecar) ? MetadataTarget.ExistingSidecar : MetadataTarget.NewSidecar;
                    file = target == MetadataTarget.ExistingSidecar ? sidecar : file;
                    break;
                case MediaKind.Video when MediaTypes.WritableVideoExtensions.Contains(Path.GetExtension(file).TrimStart('.')):
                    target = MetadataTarget.Video;
                    break;
                case MediaKind.Video:
                    skipped.Add(new MetadataSkippedFile(change.FullPath, CoreStrings.GpsSkipVideoFormat));
                    continue;
                default:
                    skipped.Add(new MetadataSkippedFile(change.FullPath, CoreStrings.GpsSkipUnsupported));
                    continue;
            }

            var ops = Operations(change, exifRating: change.HasExifRating && target == MetadataTarget.Photo, iptc: change.HasIptc && target == MetadataTarget.Photo);
            var key = target + "\n" + string.Join("\n", ops.SelectMany(o => o.Tokens));
            if (!buckets.TryGetValue(key, out var bucket))
            {
                buckets[key] = bucket = (target, ops, []);
                order.Add(key);
            }

            bucket.Files.Add(file);
            count++;
        }

        var groups = order.Select(k => buckets[k]).Select(b => new MetadataWriteGroup(b.Target, b.Ops, b.Files)).OrderBy(g => g.Target).ToList();
        return new MetadataWritePlan(groups, skipped, count);
    }

    private static List<ExifToolArgument> Operations(FileChange change, bool exifRating, bool iptc)
    {
        var ops = new List<ExifToolArgument>();
        foreach (var (field, raw) in change.Values.OrderBy(v => v.Key))
        {
            var value = MetadataValues.Normalize(field, raw);
            var tag = MetadataValues.XmpTag(field);
            ops.Add(Assign(tag, value));
            if (field == MetadataField.Rating && exifRating && value != "-1")
            {
                ops.Add(Assign("EXIF:Rating", value));
            }

            if (iptc && MetadataValues.IptcTag(field) is { } iptcTag)
            {
                // IPTC fields are short: ObjectName 64 bytes, Caption-Abstract 2000 bytes (ExifTool truncates longer text).
                ops.Add(Assign(iptcTag, value));
            }
        }

        return ops;
    }

    private static ExifToolArgument Assign(string tag, string value)
    {
        return value.Length == 0
            ? new ExifToolArgument($"-{tag}=", Text.Format(CoreStrings.MetaArgClear, tag))
            : new ExifToolArgument($"-{tag}={MetadataValues.EscapeForArgFile(value)}", Text.Format(CoreStrings.MetaArgSet, tag, value.Replace("\n", " ⏎ ", StringComparison.Ordinal)));
    }
}
