using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Holster.Ui;

/// <summary>The icon a program has in Explorer, so that Venture and RETUBED look here as they do there.</summary>
static class ProgramIcon
{
    const int Size = 48;
    static readonly Dictionary<string, Bitmap?> Known = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Null if the program isn't there or has none.</summary>
    public static Bitmap? Of(string? exe)
    {
        if (exe == null) return null;
        if (!Known.TryGetValue(exe, out var icon) && File.Exists(exe)) Known[exe] = icon = Read(exe);
        return icon;
    }

    static WriteableBitmap? Read(string exe)
    {
        if (PrivateExtractIcons(exe, 0, Size, Size, out var icon, out _, 1, 0) != 1 || icon == 0) return null;
        var info = default(IconInfo);
        var screen = GetDC(0);
        try
        {
            if (!GetIconInfo(icon, out info) || info.Color == 0) return null;
            // Negative height: the top line first.
            var header = new BitmapHeader { Length = Marshal.SizeOf<BitmapHeader>(), Width = Size, Height = -Size, Planes = 1, Bits = 32 };
            var pixels = new byte[Size * Size * 4];
            if (GetDIBits(screen, info.Color, 0, Size, pixels, ref header, 0) != Size) return null;
            var picture = new WriteableBitmap(new PixelSize(Size, Size), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Unpremul);
            using var to = picture.Lock();
            for (var y = 0; y < Size; y++) Marshal.Copy(pixels, y * Size * 4, to.Address + y * to.RowBytes, Size * 4);
            return picture;
        }
        finally
        {
            ReleaseDC(0, screen);
            if (info.Color != 0) DeleteObject(info.Color);
            if (info.Mask != 0) DeleteObject(info.Mask);
            DestroyIcon(icon);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct IconInfo { public int IsIcon, X, Y; public nint Mask, Color; }

    [StructLayout(LayoutKind.Sequential)]
    struct BitmapHeader { public int Length, Width, Height; public short Planes, Bits; public int Compression, ImageSize, XPerMeter, YPerMeter, Used, Important; }

    [DllImport("user32", EntryPoint = "PrivateExtractIconsW", CharSet = CharSet.Unicode)]
    static extern uint PrivateExtractIcons(string file, int index, int width, int height, out nint icon, out uint id, uint count, uint flags);
    [DllImport("user32")] static extern bool GetIconInfo(nint icon, out IconInfo info);
    [DllImport("user32")] static extern bool DestroyIcon(nint icon);
    [DllImport("user32")] static extern nint GetDC(nint window);
    [DllImport("user32")] static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32")] static extern bool DeleteObject(nint handle);
    [DllImport("gdi32")] static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines, byte[] pixels, ref BitmapHeader header, uint usage);
}
