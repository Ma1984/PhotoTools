using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Localization;
using PhotoTools.Core.Media;
using PhotoTools.Core.Model;

namespace PhotoTools.Core.Keywords;

/// <summary>Where keywords of a file are written.</summary>
public enum KeywordTarget
{
    /// <summary>XMP (and IPTC, when the file already has IPTC keywords) inside a JPEG/DNG/TIFF/HEIC/PNG.</summary>
    Photo,

    /// <summary>XMP inside an MP4/MOV/M4V.</summary>
    Video,

    /// <summary>The XMP sidecar of a raw file, edited in place.</summary>
    ExistingSidecar,

    /// <summary>A raw file without sidecar: NAME.xmp is created from it; the raw file is only read.</summary>
    NewSidecar,
}

/// <summary>One ExifTool call: the same keyword operations for several files.</summary>
public sealed record KeywordWriteGroup(KeywordTarget Target, IReadOnlyList<ExifToolArgument> Operations, IReadOnlyList<string> Files)
{
    public ExifToolCommand BuildCommand(WriteOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var arguments = new List<ExifToolArgument> { ExifToolArgs.CharsetFilenameUtf8 };
        if (Target == KeywordTarget.NewSidecar)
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

        if (Operations.Any(o => o.Tokens.Any(t => t.StartsWith("-IPTC:", StringComparison.Ordinal))))
        {
            arguments.Add(new ExifToolArgument("-codedcharacterset=utf8", CoreStrings.KwArgIptcUtf8));
        }

        arguments.AddRange(Operations);
        return new ExifToolCommand(Text.Format(CoreStrings.KwWriteTitle, Files.Count, KeywordWritePlan.TargetTitle(Target)), arguments, Files);
    }
}

/// <summary>A file whose keywords cannot be written.</summary>
public sealed record KeywordSkippedFile(string FullPath, string Reason);

/// <summary>
/// Turns per-file keyword changes into ExifTool calls. Lightroom Classic convention: the full path goes to
/// XMP-lr:HierarchicalSubject, every level of it to XMP-dc:Subject. Adding first removes the same value, so nothing is
/// ever listed twice. Removing a level from dc:Subject happens only when no remaining keyword of the file uses it.
/// </summary>
public sealed class KeywordWritePlan
{
    private KeywordWritePlan(IReadOnlyList<KeywordWriteGroup> groups, IReadOnlyList<KeywordSkippedFile> skipped, int fileCount)
    {
        Groups = groups;
        Skipped = skipped;
        FileCount = fileCount;
    }

    public static KeywordWritePlan Empty { get; } = new([], [], 0);

    public IReadOnlyList<KeywordWriteGroup> Groups { get; }

    public IReadOnlyList<KeywordSkippedFile> Skipped { get; }

    public int FileCount { get; }

    public static string TargetTitle(KeywordTarget target)
    {
        return target switch
        {
            KeywordTarget.Photo => CoreStrings.GpsTargetPhotoInPlace,
            KeywordTarget.Video => CoreStrings.GpsTargetVideo,
            KeywordTarget.ExistingSidecar => CoreStrings.GpsTargetExistingSidecar,
            _ => CoreStrings.GpsTargetNewSidecar,
        };
    }

    /// <summary>One file's change.</summary>
    /// <param name="FullPath">The media file.</param>
    /// <param name="Added">Keyword paths to add.</param>
    /// <param name="Removed">Keyword paths to remove.</param>
    /// <param name="Remaining">The file's keywords after the change (decides which dc:Subject levels may go).</param>
    /// <param name="HasIptc">Mirror the flat keywords to IPTC:Keywords.</param>
    public sealed record FileChange(string FullPath, IReadOnlyCollection<string> Added, IReadOnlyCollection<string> Removed, IReadOnlyCollection<string> Remaining, bool HasIptc);

    public static KeywordWritePlan Create(IEnumerable<FileChange> changes, IReadOnlySet<string>? videoExtensions = null, Func<string, bool>? fileExists = null)
    {
        ArgumentNullException.ThrowIfNull(changes);
        fileExists ??= File.Exists;
        var buckets = new Dictionary<string, (KeywordTarget Target, IReadOnlyList<ExifToolArgument> Ops, List<string> Files)>(StringComparer.Ordinal);
        var order = new List<string>();
        var skipped = new List<KeywordSkippedFile>();
        var count = 0;
        foreach (var change in changes)
        {
            if (change.Added.Count == 0 && change.Removed.Count == 0)
            {
                continue;
            }

            KeywordTarget target;
            var file = change.FullPath;
            switch (MediaTypes.Classify(file, videoExtensions))
            {
                case MediaKind.Photo:
                    target = KeywordTarget.Photo;
                    break;
                case MediaKind.Raw:
                    var sidecar = MediaTypes.SidecarPath(file);
                    target = fileExists(sidecar) ? KeywordTarget.ExistingSidecar : KeywordTarget.NewSidecar;
                    file = target == KeywordTarget.ExistingSidecar ? sidecar : file;
                    break;
                case MediaKind.Video when MediaTypes.WritableVideoExtensions.Contains(Path.GetExtension(file).TrimStart('.')):
                    target = KeywordTarget.Video;
                    break;
                case MediaKind.Video:
                    skipped.Add(new KeywordSkippedFile(change.FullPath, CoreStrings.GpsSkipVideoFormat));
                    continue;
                default:
                    skipped.Add(new KeywordSkippedFile(change.FullPath, CoreStrings.GpsSkipUnsupported));
                    continue;
            }

            var ops = Operations(change, iptc: change.HasIptc && target == KeywordTarget.Photo);
            var key = target + "\n" + string.Join("\n", ops.SelectMany(o => o.Tokens));
            if (!buckets.TryGetValue(key, out var bucket))
            {
                buckets[key] = bucket = (target, ops, []);
                order.Add(key);
            }

            bucket.Files.Add(file);
            count++;
        }

        var groups = order.Select(k => buckets[k]).Select(b => new KeywordWriteGroup(b.Target, b.Ops, b.Files)).OrderBy(g => g.Target).ToList();
        return new KeywordWritePlan(groups, skipped, count);
    }

    private static List<ExifToolArgument> Operations(FileChange change, bool iptc)
    {
        var ops = new List<ExifToolArgument>();
        var keptLevels = new HashSet<string>(change.Remaining.SelectMany(KeywordPath.Levels), StringComparer.OrdinalIgnoreCase);
        var flatToRemove = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var path in change.Removed.Order(StringComparer.Ordinal))
        {
            ops.Add(new ExifToolArgument($"-XMP-lr:HierarchicalSubject-={path}", Text.Format(CoreStrings.KwArgRemove, path, "XMP-lr:HierarchicalSubject")));
            flatToRemove.UnionWith(KeywordPath.Levels(path).Where(l => !keptLevels.Contains(l)));
        }

        foreach (var level in flatToRemove)
        {
            ops.Add(new ExifToolArgument($"-XMP-dc:Subject-={level}", Text.Format(CoreStrings.KwArgRemove, level, "XMP-dc:Subject")));
            if (iptc)
            {
                ops.Add(new ExifToolArgument($"-IPTC:Keywords-={level}", Text.Format(CoreStrings.KwArgRemove, level, "IPTC:Keywords")));
            }
        }

        var flatToAdd = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var path in change.Added.Order(StringComparer.Ordinal))
        {
            ops.Add(new ExifToolArgument([$"-XMP-lr:HierarchicalSubject-={path}", $"-XMP-lr:HierarchicalSubject+={path}"], Text.Format(CoreStrings.KwArgAdd, path, "XMP-lr:HierarchicalSubject")));
            flatToAdd.UnionWith(KeywordPath.Levels(path));
        }

        foreach (var level in flatToAdd)
        {
            ops.Add(new ExifToolArgument([$"-XMP-dc:Subject-={level}", $"-XMP-dc:Subject+={level}"], Text.Format(CoreStrings.KwArgAdd, level, "XMP-dc:Subject")));
            if (iptc)
            {
                ops.Add(new ExifToolArgument([$"-IPTC:Keywords-={level}", $"-IPTC:Keywords+={level}"], Text.Format(CoreStrings.KwArgAdd, level, "IPTC:Keywords")));
            }
        }

        return ops;
    }
}
