namespace ExifOffsetTool.Core.Files;

/// <summary>Path normalization and comparison that follow the platform's file system rules.</summary>
public static class PathUtil
{
    /// <summary>Case-insensitive on Windows (and macOS), case-sensitive on Linux.</summary>
    public static StringComparer Comparer { get; } =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static StringComparison Comparison { get; } =
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>Full path without a trailing separator (except for a root such as "/" or "C:\").</summary>
    public static string Normalize(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = Path.GetFullPath(path);
        var root = Path.GetPathRoot(full);
        if (full.Length > (root?.Length ?? 0))
        {
            full = Path.TrimEndingDirectorySeparator(full);
        }

        return full;
    }

    /// <summary>Key used to match paths reported by ExifTool, which prints '/' even on Windows.</summary>
    public static string MatchKey(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path.Replace('\\', '/');
    }

    /// <summary>True when <paramref name="path"/> equals <paramref name="ancestor"/> or lies below it.</summary>
    public static bool IsSameOrUnder(string path, string ancestor)
    {
        var p = Normalize(path);
        var a = Normalize(ancestor);
        if (string.Equals(p, a, Comparison))
        {
            return true;
        }

        var prefix = Path.EndsInDirectorySeparator(a) ? a : a + Path.DirectorySeparatorChar;
        return p.StartsWith(prefix, Comparison);
    }

    /// <summary>Path relative to root, or the full path when it lies outside root.</summary>
    public static string Relative(string root, string path)
    {
        if (string.IsNullOrEmpty(root) || !IsSameOrUnder(path, root))
        {
            return path;
        }

        return Path.GetRelativePath(Normalize(root), Normalize(path));
    }
}
