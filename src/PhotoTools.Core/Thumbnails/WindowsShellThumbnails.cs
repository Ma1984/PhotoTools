using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace PhotoTools.Core.Thumbnails;

/// <summary>
/// The thumbnails Windows Explorer shows (IShellItemImageFactory), used for videos so nothing has to be bundled.
/// Returns null when Windows has no thumbnail handler for the format.
/// </summary>
[SupportedOSPlatform("windows")]
public static partial class WindowsShellThumbnails
{
    private static readonly Guid ImageFactoryId = new("bcc18b79-ba16-442f-80c4-8a59c30c463b");

    private const int SiigbfBiggerSizeOk = 0x1;
    private const int SiigbfThumbnailOnly = 0x8;
    private const int CoinitMultithreaded = 0x0;
    private const uint DibRgbColors = 0;

    /// <summary>A thumbnail at most <paramref name="size"/> pixels wide or high, or null.</summary>
    public static unsafe ThumbnailPixels? TryGet(string path, int size)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _ = CoInitializeEx(0, CoinitMultithreaded);
        var iid = ImageFactoryId;
        if (SHCreateItemFromParsingName(path, 0, in iid, out var factory) < 0 || factory == 0)
        {
            return null;
        }

        nint bitmap = 0;
        try
        {
            // IShellItemImageFactory vtable: QueryInterface, AddRef, Release, GetImage.
            var vtable = *(nint**)factory;
            var getImage = (delegate* unmanaged[Stdcall]<nint, NativeSize, int, nint*, int>)vtable[3];
            var hr = getImage(factory, new NativeSize(size, size), SiigbfThumbnailOnly | SiigbfBiggerSizeOk, &bitmap);
            return hr < 0 || bitmap == 0 ? null : ToPixels(bitmap);
        }
        finally
        {
            if (bitmap != 0)
            {
                _ = DeleteObject(bitmap);
            }

            var release = (delegate* unmanaged[Stdcall]<nint, uint>)(*(nint**)factory)[2];
            _ = release(factory);
        }
    }

    private static unsafe ThumbnailPixels? ToPixels(nint bitmap)
    {
        NativeBitmap info;
        if (GetObjectW(bitmap, sizeof(NativeBitmap), &info) == 0 || info.Width <= 0 || info.Height <= 0)
        {
            return null;
        }

        var width = info.Width;
        var height = info.Height;
        var header = new BitmapInfoHeader
        {
            Size = (uint)sizeof(BitmapInfoHeader),
            Width = width,
            Height = -height, // top-down rows
            Planes = 1,
            BitCount = 32,
        };
        var pixels = new byte[width * height * 4];
        var dc = GetDC(0);
        try
        {
            fixed (byte* p = pixels)
            {
                if (GetDIBits(dc, bitmap, 0, (uint)height, p, &header, DibRgbColors) == 0)
                {
                    return null;
                }
            }
        }
        finally
        {
            _ = ReleaseDC(0, dc);
        }

        // Many thumbnails come without alpha (all zero): treat them as opaque.
        var hasAlpha = false;
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 0)
            {
                hasAlpha = true;
                break;
            }
        }

        if (!hasAlpha)
        {
            for (var i = 3; i < pixels.Length; i += 4)
            {
                pixels[i] = 255;
            }
        }

        return new ThumbnailPixels(width, height, pixels);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct NativeSize(int cx, int cy)
    {
        public readonly int Cx = cx;
        public readonly int Cy = cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeBitmap
    {
        public int Type;
        public int Width;
        public int Height;
        public int WidthBytes;
        public ushort Planes;
        public ushort BitsPixel;
        public nint Bits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public uint Compression;
        public uint SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public uint ClrUsed;
        public uint ClrImportant;
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int SHCreateItemFromParsingName(string path, nint bindContext, in Guid riid, out nint item);

    [LibraryImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int CoInitializeEx(nint reserved, int coInit);

    [LibraryImport("gdi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static unsafe partial int GetObjectW(nint handle, int size, void* buffer);

    [LibraryImport("gdi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static unsafe partial int GetDIBits(nint dc, nint bitmap, uint start, uint lines, void* bits, BitmapInfoHeader* info, uint usage);

    [LibraryImport("gdi32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint handle);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial nint GetDC(nint window);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int ReleaseDC(nint window, nint dc);
}
