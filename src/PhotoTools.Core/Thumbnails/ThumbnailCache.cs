using System.Security.Cryptography;
using System.Text;

namespace PhotoTools.Core.Thumbnails;

/// <summary>
/// Disk cache of finished thumbnails (…/PhotoTools/Thumbnails). The key covers path, size and modification time, so a
/// changed file gets a new thumbnail and stale entries simply age out.
/// </summary>
public sealed class ThumbnailCache
{
    public ThumbnailCache(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        Folder = folder;
    }

    public string Folder { get; }

    /// <summary>Cache key of the file as it is on disk now, or null when it cannot be read.</summary>
    public static string? Key(string path, int size)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return null;
            }

            var text = $"{info.FullName}|{info.Length}|{info.LastWriteTimeUtc.Ticks}|{size}";
            return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..32];
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public byte[]? TryGet(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        try
        {
            var file = FileFor(key);
            return File.Exists(file) ? File.ReadAllBytes(file) : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public void Put(string key, byte[] data)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(data);
        try
        {
            var file = FileFor(key);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var temp = file + ".tmp";
            File.WriteAllBytes(temp, data);
            File.Move(temp, file, overwrite: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>Deletes the oldest entries until the cache is below <paramref name="maxBytes"/>. Returns how many were deleted.</summary>
    public int Prune(long maxBytes)
    {
        try
        {
            if (!Directory.Exists(Folder))
            {
                return 0;
            }

            var files = new DirectoryInfo(Folder).EnumerateFiles("*.png", SearchOption.AllDirectories).OrderBy(f => f.LastWriteTimeUtc).ToList();
            var total = files.Sum(f => f.Length);
            var deleted = 0;
            foreach (var file in files)
            {
                if (total <= maxBytes)
                {
                    break;
                }

                total -= file.Length;
                file.Delete();
                deleted++;
            }

            return deleted;
        }
        catch (IOException) { return 0; }
        catch (UnauthorizedAccessException) { return 0; }
    }

    private string FileFor(string key)
    {
        return Path.Combine(Folder, key[..2], key + ".png");
    }
}
