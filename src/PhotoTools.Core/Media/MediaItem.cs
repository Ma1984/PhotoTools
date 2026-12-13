using PhotoTools.Core.Files;

namespace PhotoTools.Core.Media;

/// <summary>
/// One entry of the filmstrip. Usually a single file; a raw file and a photo with the same base name in the same folder
/// (IMG_0001.ORF + IMG_0001.JPG) form one item, the way Lightroom Classic shows RAW+JPEG. Metadata goes to every file of
/// the item: the photo in place, the raw file through its XMP sidecar.
/// </summary>
public sealed record MediaItem(MediaFile Primary, IReadOnlyList<MediaFile> Companions)
{
    public MediaItem(MediaFile file)
        : this(file, [])
    {
    }

    public string FullPath => Primary.FullPath;

    public string Name => Primary.Name;

    public MediaKind Kind => Primary.Kind;

    /// <summary>The primary file followed by its companions.</summary>
    public IReadOnlyList<MediaFile> Files => [Primary, .. Companions];

    public IEnumerable<string> Paths => Files.Select(f => f.FullPath);

    public bool IsGroup => Companions.Count > 0;

    /// <summary>Badge text: "ORF+JPG" for a group, otherwise the extension in capitals.</summary>
    public string Badge => string.Join('+', Files.Select(f => Path.GetExtension(f.FullPath).TrimStart('.').ToUpperInvariant()));
}

/// <summary>Builds filmstrip items from a folder listing.</summary>
public static class MediaGrouping
{
    /// <summary>
    /// Groups raw files with photos of the same base name (raw first, as the primary). Videos are never grouped. With
    /// <paramref name="separate"/> every file is its own item ("show RAW and JPEG separately" in the settings).
    /// The order of <paramref name="files"/> is kept (by the primary's position).
    /// </summary>
    public static IReadOnlyList<MediaItem> Group(IReadOnlyList<MediaFile> files, bool separate = false)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (separate)
        {
            return [.. files.Select(f => new MediaItem(f))];
        }

        var byBase = new Dictionary<string, List<MediaFile>>(PathUtil.Comparer);
        foreach (var file in files)
        {
            if (file.Kind is MediaKind.Raw or MediaKind.Photo)
            {
                var key = Path.Combine(Path.GetDirectoryName(file.FullPath) ?? string.Empty, Path.GetFileNameWithoutExtension(file.FullPath));
                if (!byBase.TryGetValue(key, out var list))
                {
                    byBase[key] = list = [];
                }

                list.Add(file);
            }
        }

        var companionOf = new Dictionary<string, MediaFile>(PathUtil.Comparer);
        var companions = new Dictionary<string, List<MediaFile>>(PathUtil.Comparer);
        foreach (var list in byBase.Values)
        {
            var raws = list.Where(f => f.Kind == MediaKind.Raw).ToList();
            var photos = list.Where(f => f.Kind == MediaKind.Photo).ToList();
            // Only the plain case is grouped: one raw file and its photo(s). Two raws with one base name stay separate.
            if (raws.Count != 1 || photos.Count == 0)
            {
                continue;
            }

            companions[raws[0].FullPath] = photos;
            foreach (var photo in photos)
            {
                companionOf[photo.FullPath] = raws[0];
            }
        }

        var items = new List<MediaItem>(files.Count);
        foreach (var file in files)
        {
            if (companionOf.ContainsKey(file.FullPath))
            {
                continue;
            }

            items.Add(companions.TryGetValue(file.FullPath, out var list) ? new MediaItem(file, list) : new MediaItem(file));
        }

        return items;
    }
}
