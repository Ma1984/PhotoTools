using ExifOffsetTool.Core.Files;
using ExifOffsetTool.Core.Model;

namespace ExifOffsetTool.Core.Planning;

/// <summary>
/// Resolves the time zone for a file: the nearest ancestor folder with an explicit zone, else the default zone.
/// No guessing of any kind (no GPS, no heuristics).
/// </summary>
public sealed class ZoneResolver
{
    private readonly Dictionary<string, string> _folderZones;

    public ZoneResolver(string defaultZoneId, IReadOnlyDictionary<string, string>? folderZones = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(defaultZoneId);
        DefaultZoneId = defaultZoneId;
        _folderZones = new Dictionary<string, string>(PathUtil.Comparer);
        if (folderZones is not null)
        {
            foreach (var (folder, zone) in folderZones)
            {
                if (!string.IsNullOrWhiteSpace(folder) && !string.IsNullOrWhiteSpace(zone))
                {
                    _folderZones[PathUtil.Normalize(folder)] = zone;
                }
            }
        }
    }

    public string DefaultZoneId { get; }

    /// <summary>Resolution for a file (uses the file's directory).</summary>
    public ZoneResolution ResolveForFile(string filePath)
    {
        var directory = Path.GetDirectoryName(PathUtil.Normalize(filePath));
        return directory is null ? Default() : ResolveForFolder(directory);
    }

    /// <summary>Resolution for a folder: its own explicit zone, the nearest ancestor's, or the default.</summary>
    public ZoneResolution ResolveForFolder(string folderPath)
    {
        string? current = PathUtil.Normalize(folderPath);
        while (current is not null)
        {
            if (_folderZones.TryGetValue(current, out var zone))
            {
                return new ZoneResolution(zone, ZoneSource.Folder, current);
            }

            current = Path.GetDirectoryName(current);
        }

        return Default();
    }

    private ZoneResolution Default()
    {
        return new ZoneResolution(DefaultZoneId, ZoneSource.Default, null);
    }
}
