using PhotoTools.Core.Files;

namespace PhotoTools.Core.Keywords;

/// <summary>Unsaved keyword changes per file, on top of what was read from disk. Nothing is written until Save.</summary>
public sealed class KeywordEditSession
{
    private readonly Dictionary<string, KeywordReading> _current = new(PathUtil.Comparer);
    private readonly Dictionary<string, HashSet<string>> _added = new(PathUtil.Comparer);
    private readonly Dictionary<string, HashSet<string>> _removed = new(PathUtil.Comparer);

    public event EventHandler? Changed;

    public IReadOnlyCollection<string> PendingFiles => [.. _added.Keys.Union(_removed.Keys, PathUtil.Comparer)];

    public int PendingCount => PendingFiles.Count;

    public void SetReadings(IEnumerable<KeywordReading> readings)
    {
        ArgumentNullException.ThrowIfNull(readings);
        foreach (var reading in readings)
        {
            _current[reading.FullPath] = reading;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public KeywordReading? Reading(string path)
    {
        return _current.GetValueOrDefault(path);
    }

    public bool IsPending(string path)
    {
        return _added.ContainsKey(path) || _removed.ContainsKey(path);
    }

    /// <summary>The keywords the file will have after Save.</summary>
    public IReadOnlySet<string> Effective(string path)
    {
        var result = new HashSet<string>(Saved(path), StringComparer.Ordinal);
        if (_added.TryGetValue(path, out var added))
        {
            result.UnionWith(added);
        }

        if (_removed.TryGetValue(path, out var removed))
        {
            result.ExceptWith(removed);
        }

        return result;
    }

    public IReadOnlySet<string> Saved(string path)
    {
        return _current.TryGetValue(path, out var reading) ? reading.Keywords : new HashSet<string>();
    }

    /// <summary>Adds the keyword to the files (only files that were read). Returns how many changed.</summary>
    public int Add(IEnumerable<string> paths, string keyword)
    {
        ArgumentNullException.ThrowIfNull(paths);
        keyword = KeywordPath.Normalize(keyword);
        var changed = 0;
        foreach (var path in paths.Where(_current.ContainsKey))
        {
            if (Effective(path).Contains(keyword))
            {
                continue;
            }

            if (!Take(_removed, path, keyword) && !Saved(path).Contains(keyword))
            {
                Put(_added, path, keyword);
            }

            changed++;
        }

        Raise(changed);
        return changed;
    }

    /// <summary>Removes the keyword from the files. Returns how many changed.</summary>
    public int Remove(IEnumerable<string> paths, string keyword)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var changed = 0;
        foreach (var path in paths.Where(_current.ContainsKey))
        {
            if (!Effective(path).Contains(keyword))
            {
                continue;
            }

            if (!Take(_added, path, keyword))
            {
                Put(_removed, path, keyword);
            }

            changed++;
        }

        Raise(changed);
        return changed;
    }

    public void Revert(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var changed = 0;
        foreach (var path in paths)
        {
            changed += (_added.Remove(path) ? 1 : 0) + (_removed.Remove(path) ? 1 : 0);
        }

        Raise(changed);
    }

    public void RevertAll()
    {
        _added.Clear();
        _removed.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public KeywordWritePlan BuildPlan(IReadOnlySet<string>? videoExtensions = null, Func<string, bool>? fileExists = null)
    {
        var changes = PendingFiles.Order(PathUtil.Comparer).Select(path => new KeywordWritePlan.FileChange(
            path,
            _added.GetValueOrDefault(path) ?? [],
            _removed.GetValueOrDefault(path) ?? [],
            Effective(path),
            _current.GetValueOrDefault(path)?.HasIptc ?? false));
        return KeywordWritePlan.Create(changes, videoExtensions, fileExists);
    }

    /// <summary>
    /// After writing: takes the re-read keywords and drops the pending changes of every file that now has exactly
    /// the expected keywords. Returns the files that do not.
    /// </summary>
    public IReadOnlyList<string> CompleteSave(IEnumerable<KeywordReading> reread)
    {
        ArgumentNullException.ThrowIfNull(reread);
        var failed = new List<string>();
        foreach (var reading in reread)
        {
            var expected = Effective(reading.FullPath);
            _current[reading.FullPath] = reading;
            _added.Remove(reading.FullPath);
            _removed.Remove(reading.FullPath);
            if (!reading.Keywords.SetEquals(expected))
            {
                failed.Add(reading.FullPath);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return failed;
    }

    private static bool Take(Dictionary<string, HashSet<string>> map, string path, string keyword)
    {
        if (!map.TryGetValue(path, out var set) || !set.Remove(keyword))
        {
            return false;
        }

        if (set.Count == 0)
        {
            map.Remove(path);
        }

        return true;
    }

    private static void Put(Dictionary<string, HashSet<string>> map, string path, string keyword)
    {
        if (!map.TryGetValue(path, out var set))
        {
            map[path] = set = new HashSet<string>(StringComparer.Ordinal);
        }

        set.Add(keyword);
    }

    private void Raise(int changed)
    {
        if (changed > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}
