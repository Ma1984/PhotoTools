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

    /// <summary>Raised after any change to pending positions or readings.</summary>
    public event EventHandler? Changed;

    public int PendingCount => _pending.Count;

    public IReadOnlyCollection<string> PendingFiles => _pending.Keys;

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
        return Pending(path) ?? Saved(path);
    }

    public bool IsPending(string path)
    {
        return _pending.ContainsKey(path);
    }

    /// <summary>Records a position for the files. A file that already has exactly this position on disk is not marked.</summary>
    public int Assign(IEnumerable<string> paths, GeoPoint point)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var count = 0;
        foreach (var path in paths)
        {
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
        }
        else
        {
            foreach (var path in paths)
            {
                _pending.Remove(path);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>How many pending files already have a (different) position on disk – the confirmation says they will be replaced.</summary>
    public int PendingOverwriteCount => _pending.Keys.Count(p => Saved(p) is not null);

    public GpsWritePlan BuildPlan(IReadOnlySet<string>? videoExtensions = null, Func<string, bool>? fileExists = null)
    {
        return GpsWritePlan.Create(_pending, videoExtensions, fileExists);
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

        Changed?.Invoke(this, EventArgs.Empty);
        return failed;
    }
}
