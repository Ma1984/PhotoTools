namespace PhotoTools.Core.Keywords;

/// <summary>
/// Hierarchical keywords as Lightroom Classic writes them to XMP-lr:HierarchicalSubject: levels joined with '|'
/// ("Places|Europe|Norway").
/// </summary>
public static class KeywordPath
{
    public const char Separator = '|';

    /// <summary>Trims every level and drops empty levels; '|' and '>' both separate levels in typed text.</summary>
    public static string Normalize(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return string.Join(Separator, text.Split([Separator, '>'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));
    }

    public static IReadOnlyList<string> Levels(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path.Split(Separator, StringSplitOptions.RemoveEmptyEntries);
    }

    public static string Leaf(string path)
    {
        var levels = Levels(path);
        return levels.Count == 0 ? string.Empty : levels[^1];
    }

    /// <summary>"A|B|C" → "A", "A|B", "A|B|C".</summary>
    public static IEnumerable<string> SelfAndAncestors(string path)
    {
        var levels = Levels(path);
        for (var i = 1; i <= levels.Count; i++)
        {
            yield return string.Join(Separator, levels.Take(i));
        }
    }

    /// <summary>True when <paramref name="path"/> is <paramref name="root"/> or below it.</summary>
    public static bool IsSelfOrDescendant(string path, string root)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(root);
        return string.Equals(path, root, StringComparison.Ordinal) || path.StartsWith(root + Separator, StringComparison.Ordinal);
    }
}
