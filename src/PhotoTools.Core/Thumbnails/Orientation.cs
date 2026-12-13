namespace PhotoTools.Core.Thumbnails;

/// <summary>Applies an EXIF orientation (1–8) to pixels, so thumbnails are cached upright.</summary>
public static class Orientation
{
    /// <summary>True for the orientations that swap width and height (5–8).</summary>
    public static bool SwapsAxes(int orientation)
    {
        return orientation is >= 5 and <= 8;
    }

    /// <summary>Returns upright pixels. 1 or an unknown value returns the input unchanged.</summary>
    public static ThumbnailPixels Apply(ThumbnailPixels source, int orientation)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (orientation is < 2 or > 8)
        {
            return source;
        }

        var w = source.Width;
        var h = source.Height;
        var swap = SwapsAxes(orientation);
        var outW = swap ? h : w;
        var outH = swap ? w : h;
        var result = new byte[source.Bgra.Length];
        for (var y = 0; y < h; y++)
        {
            for (var x = 0; x < w; x++)
            {
                // Where the stored pixel (x, y) lands in the upright image (EXIF 2.32, tag 0x0112).
                var (nx, ny) = orientation switch
                {
                    2 => (w - 1 - x, y),
                    3 => (w - 1 - x, h - 1 - y),
                    4 => (x, h - 1 - y),
                    5 => (y, x),
                    6 => (h - 1 - y, x),
                    7 => (h - 1 - y, w - 1 - x),
                    _ => (y, w - 1 - x), // 8
                };
                Buffer.BlockCopy(source.Bgra, ((y * w) + x) * 4, result, ((ny * outW) + nx) * 4, 4);
            }
        }

        return new ThumbnailPixels(outW, outH, result);
    }
}
