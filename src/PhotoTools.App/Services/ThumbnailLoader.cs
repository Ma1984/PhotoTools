using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using PhotoTools.Core.ExifTool;
using PhotoTools.Core.Media;
using PhotoTools.Core.Settings;
using PhotoTools.Core.Thumbnails;
using PhotoTools.App.ViewModels;

namespace PhotoTools.App.Services;

/// <summary>
/// Fills filmstrip thumbnails in the background: disk cache first, then the images embedded in photos and raw files
/// (ExifTool, many files per call), then decoding JPEG/PNG directly. Videos use the Windows shell thumbnail or ffmpeg when it
/// is installed. Every thumbnail is stored upright in the cache.
/// </summary>
public sealed class ThumbnailLoader
{
    /// <summary>Longest side of a cached thumbnail.</summary>
    public const int Size = 256;

    private const long MaxCacheBytes = 300L * 1024 * 1024;

    private readonly ThumbnailCache _cache;
    private Func<string> _exifToolPath = () => "exiftool";
    private readonly Lazy<VideoFrames?> _ffmpeg = new(VideoFrames.TryCreate);

    public ThumbnailLoader(string? cacheFolder = null)
    {
        _cache = new ThumbnailCache(cacheFolder ?? Path.Combine(Path.GetDirectoryName(SettingsStore.DefaultPath())!, "Thumbnails"));
        _ = Task.Run(() => _cache.Prune(MaxCacheBytes));
    }

    /// <summary>Where ExifTool is (read at each load, so a changed setting applies).</summary>
    public void UseExifTool(Func<string> exifToolPath)
    {
        ArgumentNullException.ThrowIfNull(exifToolPath);
        _exifToolPath = exifToolPath;
    }

    /// <summary>True when videos can get thumbnails on this machine.</summary>
    public bool CanThumbnailVideos => OperatingSystem.IsWindows() || _ffmpeg.Value is not null;

    /// <summary>Loads thumbnails for the items in order. Cancelled when the folder changes.</summary>
    public async Task LoadAsync(IReadOnlyList<MediaItemViewModel> items, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        var pending = new List<(MediaItemViewModel Item, string Key)>();
        foreach (var item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var key = ThumbnailCache.Key(item.FullPath, Size);
            var cached = key is null ? null : await Task.Run(() => _cache.TryGet(key), cancellationToken).ConfigureAwait(false);
            if (cached is not null && Decode(cached, Size) is { } bitmap)
            {
                await SetAsync(item, bitmap).ConfigureAwait(false);
            }
            else if (key is not null)
            {
                pending.Add((item, key));
            }
            else
            {
                await SetAsync(item, null).ConfigureAwait(false);
            }
        }

        var photos = pending.Where(p => !p.Item.IsVideo).ToList();
        var videos = pending.Where(p => p.Item.IsVideo).ToList();

        // In chunks, so the first thumbnails show after one short ExifTool call even in a folder of thousands of files.
        foreach (var chunk in Chunks(photos))
        {
            cancellationToken.ThrowIfCancellationRequested();
            IReadOnlyDictionary<string, EmbeddedImage> embedded = new Dictionary<string, EmbeddedImage>();
            try
            {
                embedded = await new EmbeddedThumbnails(new ExifToolRunner(_exifToolPath()))
                    .ExtractAsync([.. chunk.Select(p => p.Item.FullPath)], cancellationToken).ConfigureAwait(false);
            }
            catch (ExifToolNotFoundException) { }
            catch (InvalidOperationException) { }
            catch (IOException) { }

            await Parallel.ForEachAsync(
                chunk,
                new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4), CancellationToken = cancellationToken },
                async (entry, ct) =>
                {
                    var pixels = embedded.TryGetValue(entry.Item.FullPath, out var image)
                        ? Upright(image.Data, image.Orientation)
                        : DecodeFile(entry.Item);
                    await StoreAsync(entry.Item, entry.Key, pixels).ConfigureAwait(false);
                }).ConfigureAwait(false);
        }

        foreach (var entry in videos)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var pixels = await VideoAsync(entry.Item.FullPath, cancellationToken).ConfigureAwait(false);
            await StoreAsync(entry.Item, entry.Key, pixels).ConfigureAwait(false);
        }
    }

    /// <summary>Size of the first chunk (about one screen of thumbnails) and of the following ones.</summary>
    public const int FirstChunk = 40;

    public const int NextChunk = 300;

    /// <summary>Splits the work: a small first chunk, then bigger ones (fewer ExifTool starts).</summary>
    public static IEnumerable<IReadOnlyList<T>> Chunks<T>(IReadOnlyList<T> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var start = 0;
        var size = FirstChunk;
        while (start < items.Count)
        {
            var count = Math.Min(size, items.Count - start);
            yield return [.. items.Skip(start).Take(count)];
            start += count;
            size = NextChunk;
        }
    }

    private async Task<ThumbnailPixels?> VideoAsync(string path, CancellationToken cancellationToken)
    {
        if (OperatingSystem.IsWindows())
        {
            var shell = await Task.Run(() => OperatingSystem.IsWindows() ? WindowsShellThumbnails.TryGet(path, Size) : null, cancellationToken).ConfigureAwait(false);
            if (shell is not null)
            {
                return shell;
            }
        }

        if (_ffmpeg.Value is { } ffmpeg && await ffmpeg.ExtractAsync(path, Size, cancellationToken).ConfigureAwait(false) is { } jpeg)
        {
            return Upright(jpeg, 1);
        }

        return null;
    }

    private async Task StoreAsync(MediaItemViewModel item, string key, ThumbnailPixels? pixels)
    {
        var bitmap = pixels is null ? null : ToBitmap(pixels);
        if (bitmap is not null)
        {
            using var stream = new MemoryStream();
            bitmap.Save(stream, new PngBitmapEncoderOptions());
            _cache.Put(key, stream.ToArray());
        }

        await SetAsync(item, bitmap).ConfigureAwait(false);
    }

    private static async Task SetAsync(MediaItemViewModel item, Bitmap? bitmap)
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            item.Thumbnail = bitmap;
            item.ThumbnailDone = true;
        });
    }

    /// <summary>JPEG/PNG files without an embedded thumbnail: decode the file itself at thumbnail size.</summary>
    private static ThumbnailPixels? DecodeFile(MediaItemViewModel item)
    {
        if (!EmbeddedThumbnails.IsDirectlyDecodable(item.FullPath))
        {
            // A raw file without preview: try its JPEG companion.
            var jpeg = item.Paths.Skip(1).FirstOrDefault(EmbeddedThumbnails.IsDirectlyDecodable);
            if (jpeg is null)
            {
                return null;
            }

            return DecodePath(jpeg);
        }

        return DecodePath(item.FullPath);
    }

    private static ThumbnailPixels? DecodePath(string path)
    {
        try
        {
            return Upright(File.ReadAllBytes(path), 1);
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    /// <summary>Decodes at thumbnail size and applies the EXIF orientation.</summary>
    public static ThumbnailPixels? Upright(byte[] data, int orientation)
    {
        ArgumentNullException.ThrowIfNull(data);
        using var bitmap = Decode(data, Size);
        if (bitmap is null)
        {
            return null;
        }

        var size = bitmap.PixelSize;
        var stride = size.Width * 4;
        var buffer = new byte[stride * size.Height];
        var handle = GCHandle.Alloc(buffer, GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(new PixelRect(size), handle.AddrOfPinnedObject(), buffer.Length, stride);
        }
        finally
        {
            handle.Free();
        }

        // Decoded bitmaps are RGBA or BGRA depending on the platform; ToBitmap uses the same order, rotation does not care.
        var pixels = new ThumbnailPixels(size.Width, size.Height, buffer);
        if (bitmap.Format is { } format && format == PixelFormat.Rgba8888)
        {
            SwapRedBlue(buffer);
        }

        return Orientation.Apply(pixels, orientation);
    }

    /// <summary>BGRA pixels to a bitmap.</summary>
    public static Bitmap ToBitmap(ThumbnailPixels pixels)
    {
        ArgumentNullException.ThrowIfNull(pixels);
        var bitmap = new WriteableBitmap(new PixelSize(pixels.Width, pixels.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var locked = bitmap.Lock();
        for (var y = 0; y < pixels.Height; y++)
        {
            Marshal.Copy(pixels.Bgra, y * pixels.Stride, locked.Address + (y * locked.RowBytes), pixels.Stride);
        }

        return bitmap;
    }

    private static Bitmap? Decode(byte[] data, int size)
    {
        try
        {
            using var stream = new MemoryStream(data);
            using var probe = new Bitmap(stream);
            stream.Position = 0;
            var landscape = probe.PixelSize.Width >= probe.PixelSize.Height;
            if (Math.Max(probe.PixelSize.Width, probe.PixelSize.Height) <= size)
            {
                stream.Position = 0;
                return new Bitmap(stream);
            }

            return landscape ? Bitmap.DecodeToWidth(stream, size) : Bitmap.DecodeToHeight(stream, size);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or NotSupportedException) { return null; }
    }

    private static void SwapRedBlue(byte[] buffer)
    {
        for (var i = 0; i < buffer.Length; i += 4)
        {
            (buffer[i], buffer[i + 2]) = (buffer[i + 2], buffer[i]);
        }
    }

    /// <summary>For the item views: which media kinds get real thumbnails.</summary>
    public static bool IsPhoto(MediaKind kind)
    {
        return kind is MediaKind.Photo or MediaKind.Raw;
    }
}
