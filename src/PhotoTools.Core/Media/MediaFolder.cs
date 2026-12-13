namespace PhotoTools.Core.Media;

/// <summary>A media file in a folder listing.</summary>
public sealed record MediaFile(string FullPath, MediaKind Kind)
{
    public string Name => Path.GetFileName(FullPath);
}

/// <summary>Lists the photos and videos directly in one folder (not recursive), the way the file browser shows them.</summary>
public static class MediaFolder
{
    private static readonly EnumerationOptions Options = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
    };

    /// <summary>
    /// Media files sorted by name. XMP sidecars are not listed (they belong to their raw file). Files whose name contains a
    /// line break are left out because an argfile cannot carry them.
    /// </summary>
    public static IReadOnlyList<MediaFile> List(string folder, MediaFilter filter = MediaFilter.All, IReadOnlySet<string>? videoExtensions = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        if (!Directory.Exists(folder))
        {
            return [];
        }

        var result = new List<MediaFile>();
        try
        {
            foreach (var path in Directory.EnumerateFiles(folder, "*", Options))
            {
                if (path.Contains('\n', StringComparison.Ordinal) || path.Contains('\r', StringComparison.Ordinal))
                {
                    continue;
                }

                var kind = MediaTypes.Classify(path, videoExtensions);
                if (kind != MediaKind.None && MediaTypes.Matches(kind, filter))
                {
                    result.Add(new MediaFile(path, kind));
                }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        result.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
        return result;
    }

    /// <summary>
    /// Media of a folder and all its subfolders (photos for the time zone tool). OneDrive online-only files are returned
    /// separately when <paramref name="skipCloudOnly"/> is set, because reading them would download them.
    /// </summary>
    public static (IReadOnlyList<string> Files, IReadOnlyList<string> CloudOnly) ListTree(
        string folder,
        MediaFilter filter,
        IReadOnlySet<string>? videoExtensions,
        bool skipCloudOnly,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        var files = new List<string>();
        var cloud = new List<string>();
        if (!Directory.Exists(folder))
        {
            return (files, cloud);
        }

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.Hidden | FileAttributes.System,
        };
        foreach (var path in Directory.EnumerateFiles(folder, "*", options))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (path.Contains('\n', StringComparison.Ordinal) || path.Contains('\r', StringComparison.Ordinal))
            {
                continue;
            }

            var kind = MediaTypes.Classify(path, videoExtensions);
            if (kind == MediaKind.None || !MediaTypes.Matches(kind, filter))
            {
                continue;
            }

            if (skipCloudOnly && Files.CloudFileDetector.IsOnlineOnly(path))
            {
                cloud.Add(path);
            }
            else
            {
                files.Add(path);
            }
        }

        files.Sort(StringComparer.CurrentCultureIgnoreCase);
        return (files, cloud);
    }
}
