using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Files;
using PhotoTools.Core.Media;
using PhotoTools.Core.Model;
using PhotoTools.Core.Localization;

namespace PhotoTools.Core.Gps;

/// <summary>One ExifTool call: a target kind, a position and the files (or sidecars) it goes to.</summary>
public sealed record GpsWriteGroup(GpsTarget Target, GeoPoint? Point, IReadOnlyList<string> Files)
{
    public ExifToolCommand BuildCommand(WriteOptions options)
    {
        return Point is { } point ? GpsArgs.BuildWrite(Target, point, Files, options) : GpsArgs.BuildRemove(Target, Files, options);
    }

    /// <summary>The group removes the position instead of writing one.</summary>
    public bool IsRemoval => Point is null;

    /// <summary>"50.0875, 14.4214" or the removal label, for the log.</summary>
    public string PointText => Point?.ToString() ?? CoreStrings.GpsRemoved;
}

/// <summary>A file that cannot get a position, with the reason shown to the user.</summary>
public sealed record GpsSkippedFile(string FullPath, string Reason);

/// <summary>
/// Turns "these files go to this position" assignments into ExifTool calls: photos in place, videos in place,
/// raw files through XMP sidecars. Pure apart from checking whether a sidecar exists, which is injectable for tests.
/// </summary>
public sealed class GpsWritePlan
{
    private GpsWritePlan(IReadOnlyList<GpsWriteGroup> groups, IReadOnlyList<GpsSkippedFile> skipped, int fileCount)
    {
        Groups = groups;
        Skipped = skipped;
        FileCount = fileCount;
    }

    public static GpsWritePlan Empty { get; } = new([], [], 0);

    public IReadOnlyList<GpsWriteGroup> Groups { get; }

    public IReadOnlyList<GpsSkippedFile> Skipped { get; }

    /// <summary>Media files that will get a position (a photo counts once even though it gets two commands).</summary>
    public int FileCount { get; }

    /// <summary>True when a position can be written for this file (photos, raw files via sidecar, MP4/MOV/M4V/3GP).</summary>
    public static bool CanWrite(string path, IReadOnlySet<string>? videoExtensions = null)
    {
        return MediaTypes.Classify(path, videoExtensions) switch
        {
            MediaKind.Photo or MediaKind.Raw => true,
            MediaKind.Video => MediaTypes.WritableVideoExtensions.Contains(Path.GetExtension(path).TrimStart('.')),
            _ => false,
        };
    }

    /// <param name="assignments">Media file path → position. A later assignment of the same file wins.</param>
    /// <param name="videoExtensions">Which extensions count as video; default <see cref="MediaTypes.DefaultVideoExtensions"/>.</param>
    /// <param name="fileExists">File existence check, used for sidecars. Default <see cref="File.Exists(string)"/>.</param>
    /// <param name="removals">Media files whose position is removed (ignored for files that also get an assignment).</param>
    /// <param name="sourceOf">Where a file's current position is stored; a raw file with it inside cannot lose it.</param>
    public static GpsWritePlan Create(
        IEnumerable<KeyValuePair<string, GeoPoint>> assignments,
        IReadOnlySet<string>? videoExtensions = null,
        Func<string, bool>? fileExists = null,
        IEnumerable<string>? removals = null,
        Func<string, GpsSource>? sourceOf = null)
    {
        ArgumentNullException.ThrowIfNull(assignments);
        fileExists ??= File.Exists;

        var latest = new Dictionary<string, GeoPoint>(PathUtil.Comparer);
        var order = new List<string>();
        foreach (var (path, point) in assignments)
        {
            if (!latest.ContainsKey(path))
            {
                order.Add(path);
            }

            latest[path] = point;
        }

        var buckets = new Dictionary<(GpsTarget, GeoPoint?), List<string>>();
        var skipped = new List<GpsSkippedFile>();
        var count = 0;

        void Add(GpsTarget target, GeoPoint? point, string file)
        {
            if (!buckets.TryGetValue((target, point), out var list))
            {
                buckets[(target, point)] = list = [];
            }

            list.Add(file);
        }

        foreach (var path in order)
        {
            var point = latest[path];
            switch (MediaTypes.Classify(path, videoExtensions))
            {
                case MediaKind.Photo:
                    Add(GpsTarget.PhotoInPlace, point, path);
                    Add(GpsTarget.PhotoXmpUpdate, point, path);
                    count++;
                    break;
                case MediaKind.Raw:
                    var sidecar = MediaTypes.SidecarPath(path);
                    if (fileExists(sidecar))
                    {
                        Add(GpsTarget.ExistingSidecar, point, sidecar);
                    }
                    else
                    {
                        Add(GpsTarget.NewSidecar, point, path);
                    }

                    count++;
                    break;
                case MediaKind.Video when MediaTypes.WritableVideoExtensions.Contains(Path.GetExtension(path).TrimStart('.')):
                    Add(GpsTarget.Video, point, path);
                    count++;
                    break;
                case MediaKind.Video:
                    skipped.Add(new GpsSkippedFile(path, CoreStrings.GpsSkipVideoFormat));
                    break;
                default:
                    skipped.Add(new GpsSkippedFile(path, CoreStrings.GpsSkipUnsupported));
                    break;
            }
        }

        foreach (var path in removals ?? [])
        {
            if (latest.ContainsKey(path))
            {
                continue;
            }

            switch (MediaTypes.Classify(path, videoExtensions))
            {
                case MediaKind.Photo:
                    Add(GpsTarget.RemovePhoto, null, path);
                    count++;
                    break;
                case MediaKind.Raw when sourceOf?.Invoke(path) == GpsSource.File:
                    skipped.Add(new GpsSkippedFile(path, CoreStrings.GpsSkipRawRemove));
                    break;
                case MediaKind.Raw when fileExists(MediaTypes.SidecarPath(path)):
                    Add(GpsTarget.RemoveSidecar, null, MediaTypes.SidecarPath(path));
                    count++;
                    break;
                case MediaKind.Raw:
                    skipped.Add(new GpsSkippedFile(path, CoreStrings.GpsSkipRawRemove));
                    break;
                case MediaKind.Video when MediaTypes.WritableVideoExtensions.Contains(Path.GetExtension(path).TrimStart('.')):
                    Add(GpsTarget.RemoveVideo, null, path);
                    count++;
                    break;
                case MediaKind.Video:
                    skipped.Add(new GpsSkippedFile(path, CoreStrings.GpsSkipVideoFormat));
                    break;
                default:
                    skipped.Add(new GpsSkippedFile(path, CoreStrings.GpsSkipUnsupported));
                    break;
            }
        }

        // Stable order: by target (photos, XMP refresh, videos, sidecars), then by position as first assigned.
        var groups = buckets
            .Select(b => new GpsWriteGroup(b.Key.Item1, b.Key.Item2, b.Value))
            .OrderBy(g => g.Target)
            .ThenBy(g => g.Point is null ? int.MaxValue : order.FindIndex(p => latest[p] == g.Point))
            .ToList();
        return new GpsWritePlan(groups, skipped, count);
    }
}
