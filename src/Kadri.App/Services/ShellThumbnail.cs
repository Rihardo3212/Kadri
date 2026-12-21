using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Kadri.App.Services;

/// <summary>
/// Previews made by Windows, the same as in Explorer: turned the right way up, for photos, HEIC, RAW and videos when
/// Windows can open them, and quick the second time because Windows keeps them. Only reads the file.
/// </summary>
internal static class ShellThumbnail
{
    private const int BiggerSizeOk = 0x1;
    private const int ThumbnailOnly = 0x8;

    /// <summary>Null when Windows has no preview for the file. Call on an STA thread.</summary>
    public static Bitmap? Load(string path, int size)
    {
        var id = typeof(IShellItemImageFactory).GUID;
        if (SHCreateItemFromParsingName(path, 0, ref id, out var factory) != 0 || factory is null)
        {
            return null;
        }

        try
        {
            if (factory.GetImage(new NativeSize { Width = size, Height = size }, ThumbnailOnly | BiggerSizeOk, out var handle) != 0 || handle == 0)
            {
                return null;
            }

            try
            {
                return Copy(handle);
            }
            finally
            {
                DeleteObject(handle);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(factory);
        }
    }

    private static WriteableBitmap? Copy(nint handle)
    {
        if (GetObject(handle, Marshal.SizeOf<NativeBitmap>(), out var info) == 0 || info.Width <= 0 || info.Height <= 0)
        {
            return null;
        }

        // A negative height asks for the rows from top to bottom.
        var header = new BitmapInfoHeader { Size = Marshal.SizeOf<BitmapInfoHeader>(), Width = info.Width, Height = -info.Height, Planes = 1, BitCount = 32 };
        var screen = GetDC(0);
        try
        {
            var bitmap = new WriteableBitmap(new PixelSize(info.Width, info.Height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
            using var pixels = bitmap.Lock();
            if (pixels.RowBytes == info.Width * 4 && GetDIBits(screen, handle, 0, (uint)info.Height, pixels.Address, ref header, 0) == info.Height)
            {
                return bitmap;
            }
        }
        finally
        {
            _ = ReleaseDC(0, screen);
        }

        return null;
    }

    [ComImport]
    [Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(NativeSize size, int flags, out nint bitmap);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeSize
    {
        public int Width;
        public int Height;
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
        public int Size;
        public int Width;
        public int Height;
        public ushort Planes;
        public ushort BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ColorsUsed;
        public int ColorsImportant;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(string path, nint context, ref Guid id, out IShellItemImageFactory? item);

    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")]
    private static extern int GetObject(nint handle, int size, out NativeBitmap bitmap);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines, nint bits, ref BitmapInfoHeader info, uint usage);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(nint handle);

    [DllImport("user32.dll")]
    private static extern nint GetDC(nint window);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(nint window, nint dc);
}
