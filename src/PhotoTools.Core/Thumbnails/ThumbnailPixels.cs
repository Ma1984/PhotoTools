namespace PhotoTools.Core.Thumbnails;

/// <summary>An uncompressed thumbnail: 32-bit BGRA, top-down rows, premultiplied alpha.</summary>
public sealed record ThumbnailPixels(int Width, int Height, byte[] Bgra)
{
    public int Stride => Width * 4;
}
