using System.Text.Json;
using PhotoTools.Core.Gps;

namespace PhotoTools.Core.Address;

/// <summary>
/// Addresses already looked up, reused for any position within <see cref="RadiusMeters"/> (photos taken at the same
/// place make one request). Stored as JSON so the next start does not ask again.
/// </summary>
public sealed class AddressCache
{
    public const double RadiusMeters = 100;

    private readonly List<Entry> _entries = [];
    private readonly string? _file;

    public AddressCache(string? file = null)
    {
        _file = file;
        if (file is not null && File.Exists(file))
        {
            try
            {
                _entries.AddRange(JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(file)) ?? []);
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                // A broken cache is simply rebuilt.
            }
        }
    }

    public int Count => _entries.Count;

    /// <summary>A cached address for a position within the radius, for this language.</summary>
    public AddressInfo? Find(GeoPoint point, string language)
    {
        return _entries.FirstOrDefault(e => e.Language == language && DistanceMeters(point, new GeoPoint(e.Latitude, e.Longitude)) <= RadiusMeters)?.Address;
    }

    public void Add(GeoPoint point, string language, AddressInfo address)
    {
        _entries.Add(new Entry(point.Latitude, point.Longitude, language, address));
    }

    public void Save()
    {
        if (_file is null)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllText(_file, JsonSerializer.Serialize(_entries));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not saving the cache only costs requests next time.
        }
    }

    /// <summary>Great-circle distance (haversine).</summary>
    public static double DistanceMeters(GeoPoint a, GeoPoint b)
    {
        const double earth = 6371000;
        var dLat = (b.Latitude - a.Latitude) * Math.PI / 180;
        var dLon = (b.Longitude - a.Longitude) * Math.PI / 180;
        var h = Math.Pow(Math.Sin(dLat / 2), 2) + Math.Cos(a.Latitude * Math.PI / 180) * Math.Cos(b.Latitude * Math.PI / 180) * Math.Pow(Math.Sin(dLon / 2), 2);
        return 2 * earth * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    public sealed record Entry(double Latitude, double Longitude, string Language, AddressInfo Address);
}
