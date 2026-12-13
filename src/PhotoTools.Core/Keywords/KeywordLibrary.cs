using System.Text;

namespace PhotoTools.Core.Keywords;

/// <summary>
/// The user's own keyword list: hierarchical paths, every ancestor implied. Imports and exports Lightroom Classic's
/// keyword text file (one keyword per line, one tab of indentation per level). Lightroom's synonym lines ({…}) are
/// skipped and its brackets for "do not export" keywords ([…]) are removed: this version has no synonyms or export flags.
/// </summary>
public sealed class KeywordLibrary
{
    private readonly SortedSet<string> _paths = new(StringComparer.Create(System.Globalization.CultureInfo.InvariantCulture, System.Globalization.CompareOptions.IgnoreCase));

    public KeywordLibrary(IEnumerable<string>? paths = null)
    {
        foreach (var path in paths ?? [])
        {
            Add(path);
        }
    }

    /// <summary>All paths including ancestors, sorted case-insensitively.</summary>
    public IReadOnlyCollection<string> Paths => _paths;

    public int Count => _paths.Count;

    /// <summary>Adds the path and its ancestors. Returns false when it was already there.</summary>
    public bool Add(string path)
    {
        var normalized = KeywordPath.Normalize(path);
        if (normalized.Length == 0 || _paths.Contains(normalized))
        {
            return false;
        }

        // Reuse the spelling of levels that exist already ("places|x" goes under "Places").
        var current = string.Empty;
        foreach (var level in KeywordPath.Levels(normalized))
        {
            var candidate = current.Length == 0 ? level : current + KeywordPath.Separator + level;
            current = _paths.TryGetValue(candidate, out var existing) ? existing : candidate;
            _paths.Add(current);
        }

        return true;
    }

    public bool Contains(string path)
    {
        return _paths.Contains(KeywordPath.Normalize(path));
    }

    /// <summary>Removes the keyword and everything below it. Returns how many paths were removed.</summary>
    public int Remove(string path)
    {
        var normalized = KeywordPath.Normalize(path);
        return _paths.RemoveWhere(p => KeywordPath.IsSelfOrDescendant(p, normalized));
    }

    /// <summary>Direct children of <paramref name="parent"/> (empty string: top level).</summary>
    public IEnumerable<string> Children(string parent)
    {
        var depth = parent.Length == 0 ? 1 : KeywordPath.Levels(parent).Count + 1;
        return _paths.Where(p => KeywordPath.Levels(p).Count == depth && (parent.Length == 0 || p.StartsWith(parent + KeywordPath.Separator, StringComparison.Ordinal)));
    }

    /// <summary>Parses Lightroom's "Export Keywords" text. Returns the leaf-most paths found.</summary>
    public static IReadOnlyList<string> ParseLightroom(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var stack = new List<string>();
        var result = new List<string>();
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.TrimEnd('\r');
            if (line.Trim().Length == 0)
            {
                continue;
            }

            var depth = line.TakeWhile(c => c == '\t').Count();
            var name = line.Trim();
            if (name.StartsWith('{') && name.EndsWith('}'))
            {
                continue; // synonym
            }

            if (name.StartsWith('[') && name.EndsWith(']'))
            {
                name = name[1..^1].Trim();
            }

            name = name.Replace(KeywordPath.Separator, '/');
            if (name.Length == 0)
            {
                continue;
            }

            depth = Math.Min(depth, stack.Count);
            stack.RemoveRange(depth, stack.Count - depth);
            stack.Add(name);
            result.Add(string.Join(KeywordPath.Separator, stack));
        }

        return result;
    }

    /// <summary>Imports a Lightroom keyword file. Returns how many new paths were added.</summary>
    public int ImportLightroom(string text)
    {
        var before = _paths.Count;
        foreach (var path in ParseLightroom(text))
        {
            Add(path);
        }

        return _paths.Count - before;
    }

    /// <summary>Lightroom's keyword text format: each keyword on its own line, indented with one tab per level.</summary>
    public string ExportLightroom()
    {
        var builder = new StringBuilder();
        Write(string.Empty, 0);
        return builder.ToString();

        void Write(string parent, int depth)
        {
            foreach (var child in Children(parent))
            {
                builder.Append('\t', depth).Append(KeywordPath.Leaf(child)).Append("\r\n");
                Write(child, depth + 1);
            }
        }
    }
}
