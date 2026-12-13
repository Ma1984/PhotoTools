using PhotoTools.Core.Files;

namespace PhotoTools.Core.Metadata;

/// <summary>Unsaved rating/label changes per file, on top of what was read from disk. Nothing is written until Save.</summary>
public sealed class MetadataEditSession
{
    private readonly Dictionary<string, MetadataReading> _current = new(PathUtil.Comparer);
    private readonly Dictionary<string, Dictionary<MetadataField, string>> _pending = new(PathUtil.Comparer);

    public event EventHandler? Changed;

    public IReadOnlyCollection<string> PendingFiles => [.. _pending.Keys];

    public int PendingCount => _pending.Count;

    public void SetReadings(IEnumerable<MetadataReading> readings)
    {
        ArgumentNullException.ThrowIfNull(readings);
        foreach (var reading in readings)
        {
            _current[reading.FullPath] = reading;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    public MetadataReading? Reading(string path)
    {
        return _current.GetValueOrDefault(path);
    }

    public bool IsPending(string path)
    {
        return _pending.ContainsKey(path);
    }

    public bool IsPending(string path, MetadataField field)
    {
        return _pending.TryGetValue(path, out var fields) && fields.ContainsKey(field);
    }

    /// <summary>The value the file will have after Save.</summary>
    public string Effective(string path, MetadataField field)
    {
        return _pending.TryGetValue(path, out var fields) && fields.TryGetValue(field, out var value) ? value : Saved(path, field);
    }

    public string Saved(string path, MetadataField field)
    {
        return _current.TryGetValue(path, out var reading) ? reading[field] : string.Empty;
    }

    /// <summary>Sets the field of the files (only files that were read; empty clears it). Returns how many changed.</summary>
    public int Set(IEnumerable<string> paths, MetadataField field, string? value)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var normalized = MetadataValues.Normalize(field, value);
        var changed = 0;
        foreach (var path in paths.Where(_current.ContainsKey).Distinct(PathUtil.Comparer))
        {
            if (Effective(path, field) == normalized)
            {
                continue;
            }

            if (Saved(path, field) == normalized)
            {
                var fields = _pending[path];
                fields.Remove(field);
                if (fields.Count == 0)
                {
                    _pending.Remove(path);
                }
            }
            else
            {
                if (!_pending.TryGetValue(path, out var fields))
                {
                    _pending[path] = fields = [];
                }

                fields[field] = normalized;
            }

            changed++;
        }

        if (changed > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }

        return changed;
    }

    public void Revert(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var changed = paths.Count(_pending.Remove);
        if (changed > 0)
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public void RevertAll()
    {
        _pending.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public MetadataWritePlan BuildPlan(IReadOnlySet<string>? videoExtensions = null, Func<string, bool>? fileExists = null)
    {
        var changes = _pending.Keys.Order(PathUtil.Comparer).Select(path => new MetadataWritePlan.FileChange(
            path,
            _pending[path],
            _current.GetValueOrDefault(path)?.HasExifRating ?? false,
            _current.GetValueOrDefault(path)?.HasIptc ?? false));
        return MetadataWritePlan.Create(changes, videoExtensions, fileExists);
    }

    /// <summary>
    /// After writing: takes the re-read values and drops the pending changes of every file that now has the expected
    /// values. Returns the files that do not.
    /// </summary>
    public IReadOnlyList<string> CompleteSave(IEnumerable<MetadataReading> reread)
    {
        ArgumentNullException.ThrowIfNull(reread);
        var failed = new List<string>();
        foreach (var reading in reread)
        {
            var expected = _pending.GetValueOrDefault(reading.FullPath);
            _current[reading.FullPath] = reading;
            _pending.Remove(reading.FullPath);
            if (expected is not null && expected.Any(e => reading[e.Key] != e.Value))
            {
                failed.Add(reading.FullPath);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
        return failed;
    }
}
