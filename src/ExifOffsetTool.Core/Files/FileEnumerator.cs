namespace ExifOffsetTool.Core.Files;

/// <summary>Files found in the checked folders, split into scannable and online-only.</summary>
public sealed record EnumeratedFiles(IReadOnlyList<string> Files, IReadOnlyList<string> CloudOnly, IReadOnlyList<string> Unsupported);

/// <summary>Enumerates matching files in the checked folders (each folder recursively, without duplicates).</summary>
public static class FileEnumerator
{
    public static EnumeratedFiles Enumerate(
        IEnumerable<string> checkedFolders,
        ExtensionFilter filter,
        bool skipCloudOnly,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(checkedFolders);
        ArgumentNullException.ThrowIfNull(filter);

        var roots = RemoveNested(checkedFolders.Select(PathUtil.Normalize));
        var files = new List<string>();
        var cloudOnly = new List<string>();
        var unsupported = new List<string>();
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.System,
            ReturnSpecialDirectories = false,
        };

        foreach (var root in roots)
        {
            if (!Directory.Exists(root))
            {
                continue;
            }

            foreach (var path in Directory.EnumerateFiles(root, "*", options))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!filter.Matches(path))
                {
                    continue;
                }

                if (path.Contains('\n', StringComparison.Ordinal) || path.Contains('\r', StringComparison.Ordinal))
                {
                    // An argfile has one argument per line, so such a name cannot be passed to ExifTool.
                    unsupported.Add(path);
                }
                else if (skipCloudOnly && CloudFileDetector.IsOnlineOnly(path))
                {
                    cloudOnly.Add(path);
                }
                else
                {
                    files.Add(path);
                }
            }
        }

        files.Sort(PathUtil.Comparer);
        cloudOnly.Sort(PathUtil.Comparer);
        return new EnumeratedFiles(files, cloudOnly, unsupported);
    }

    /// <summary>Keeps only top-most folders: a checked folder already includes all its subfolders.</summary>
    public static IReadOnlyList<string> RemoveNested(IEnumerable<string> folders)
    {
        var sorted = folders.Distinct(PathUtil.Comparer).OrderBy(f => f.Length).ToList();
        var result = new List<string>();
        foreach (var folder in sorted)
        {
            if (!result.Any(r => PathUtil.IsSameOrUnder(folder, r)))
            {
                result.Add(folder);
            }
        }

        return result;
    }
}
