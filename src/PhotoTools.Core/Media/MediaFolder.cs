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
}
