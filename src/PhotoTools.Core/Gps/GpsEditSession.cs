using PhotoTools.Core.Files;

namespace PhotoTools.Core.Gps;

/// <summary>
/// Unsaved position changes. Dropping files on the map only records them here; nothing is written until Save
/// (Martin's decision 2026-12-13: Save button with confirmation instead of immediate writes).
/// </summary>
public sealed class GpsEditSession
{
    private readonly Dictionary<string, GeoPoint> _pending = new(PathUtil.Comparer);
    private readonly Dictionary<string, GpsReading> _current = new(PathUtil.Comparer);
    private readonly HashSet<string> _removals = new(PathUtil.Comparer);

    /// <summary>Raised after any change to pending positions or readings.</summary>
    public event EventHandler? Changed;

    public int PendingCount => _pending.Count + _removals.Count;

    public IReadOnlyCollection<string> PendingFiles => [.. _pending.Keys, .. _removals];

    /// <summary>Stores what ExifTool read from disk.</summary>
    public void SetReadings(IEnumerable<GpsReading> readings)
    {
        ArgumentNullException.ThrowIfNull(readings);
        foreach (var reading in readings)
        {
            _current[reading.FullPath] = reading;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public GpsReading? Reading(string path)
    {
        return _current.GetValueOrDefault(path);
    }

    /// <summary>The position on disk, ignoring unsaved changes.</summary>
    public GeoPoint? Saved(string path)
    {
        return _current.GetValueOrDefault(path)?.Point;
    }

    public GeoPoint? Pending(string path)
    {
        return _pending.TryGetValue(path, out var point) ? point : null;
    }

    /// <summary>What the file will have after Save: the pending position, else the saved one.</summary>
    public GeoPoint? Effective(string path)
    {
        return _removals.Contains(path) ? null : Pending(path) ?? Saved(path);
    }

    public bool IsPending(string path)
    {
        return _pending.ContainsKey(path) || _removals.Contains(path);
    }

    /// <summary>True when the file's position is to be removed on save.</summary>
    public bool IsRemoval(string path)
    {
        return _removals.Contains(path);
    }

    /// <summary>Marks the position of the files for removal (files without a saved position only lose a pending one).</summary>
    /// <returns>How many files will lose a saved position.</returns>
    public int Remove(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var count = 0;
        foreach (var path in paths)
        {
            _pending.Remove(path);
            if (Saved(path) is not null && _removals.Add(path))
            {
                count++;
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return count;
    }

    /// <summary>Records a position for the files. A file that already has exactly this position on disk is not marked.</summary>
    public int Assign(IEnumerable<string> paths, GeoPoint point)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var count = 0;
        foreach (var path in paths)
        {
            _removals.Remove(path);
            if (Saved(path) == point)
            {
                _pending.Remove(path);
            }
            else
            {
                _pending[path] = point;
                count++;
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return count;
    }

    /// <summary>Drops unsaved changes for the files, or for all files when <paramref name="paths"/> is null.</summary>
    public void Revert(IEnumerable<string>? paths = null)
    {
        if (paths is null)
        {
            _pending.Clear();
            _removals.Clear();
        }
        else
        {
            foreach (var path in paths)
            {
                _pending.Remove(path);
                _removals.Remove(path);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>How many pending files already have a (different) position on disk – the confirmation says they will be replaced.</summary>
    public int PendingOverwriteCount => _pending.Keys.Count(p => Saved(p) is not null);

    /// <summary>Files whose saved position is to be removed.</summary>
    public int PendingRemovalCount => _removals.Count;

    public GpsWritePlan BuildPlan(IReadOnlySet<string>? videoExtensions = null, Func<string, bool>? fileExists = null)
    {
        return GpsWritePlan.Create(_pending, videoExtensions, fileExists, _removals, p => Reading(p)?.Source ?? GpsSource.None);
    }

    /// <summary>After a save: forget pending entries whose file now reads back with the pending position. Returns the files that did not verify.</summary>
    public IReadOnlyList<string> CompleteSave(IEnumerable<GpsReading> reread)
    {
        ArgumentNullException.ThrowIfNull(reread);
        foreach (var reading in reread)
        {
            _current[reading.FullPath] = reading;
        }

        var failed = new List<string>();
        foreach (var (path, point) in _pending.ToList())
        {
            if (Saved(path) == point)
            {
                _pending.Remove(path);
            }
            else
            {
                failed.Add(path);
            }
        }

        foreach (var path in _removals.ToList())
        {
            if (Saved(path) is null)
            {
                _removals.Remove(path);
            }
            else
            {
                failed.Add(path);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return failed;
    }
}
