using System.Runtime.InteropServices;

namespace DeskVault.Win32;

/// <summary>Raw 32-bit premultiplied BGRA pixels of a shell icon / thumbnail (top-down rows).</summary>
public sealed record IconPixels(int Width, int Height, byte[] Pixels)
{
    public int Stride => Width * 4;
}

/// <summary>
/// High quality icons via IShellItemImageFactory (any size, includes .lnk overlays and thumbnails),
/// with SHGetFileInfo as a fallback. Must be called from an STA thread.
/// </summary>
public static class ShellIconExtractor
{
    [Flags]
    private enum SIIGBF
    {
        ResizeToFit = 0x00,
        BiggerSizeOk = 0x01,
        MemoryOnly = 0x02,
        IconOnly = 0x04,
        ThumbnailOnly = 0x08,
        InCacheOnly = 0x10,
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, SIIGBF flags, out IntPtr phbm);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx, cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType, bmWidth, bmHeight, bmWidthBytes;
        public ushort bmPlanes, bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO
    {
        [MarshalAs(UnmanagedType.Bool)] public bool fIcon;
        public int xHotspot, yHotspot;
        public IntPtr hbmMask, hbmColor;
    }

    private static readonly Guid IShellItemImageFactoryGuid = new("bcc18b79-ba16-442f-80c4-8a59c30c463b");

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppv);

    [DllImport("gdi32.dll")]
    private static extern int GetObject(IntPtr h, int c, out BITMAP bmp);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr hdc, IntPtr hbmp, uint start, uint lines, [Out] byte[] bits, ref BITMAPINFOHEADER bmi, uint usage);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attrs, ref SHFILEINFO info, uint size, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetIconInfo(IntPtr hIcon, out ICONINFO info);

    private const uint SHGFI_ICON = 0x100;
    private const uint SHGFI_LARGEICON = 0x0;
    private const uint SHGFI_USEFILEATTRIBUTES = 0x10;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x80;
    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x10;

    /// <param name="thumbnail">True returns a picture thumbnail when the file has one (images, videos).</param>
    public static IconPixels? GetIcon(string path, int sizePx, bool thumbnail = false)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        sizePx = Math.Clamp(sizePx, 16, 256);
        var exists = File.Exists(path) || Directory.Exists(path);
        if (exists)
        {
            var px = FromImageFactory(path, sizePx, thumbnail ? SIIGBF.ResizeToFit | SIIGBF.BiggerSizeOk : SIIGBF.IconOnly | SIIGBF.BiggerSizeOk);
            if (px != null) return px;
        }
        return FromFileInfo(path, exists, Directory.Exists(path));
    }

    private static IconPixels? FromImageFactory(string path, int size, SIIGBF flags)
    {
        object? obj = null;
        var hbmp = IntPtr.Zero;
        try
        {
            var iid = IShellItemImageFactoryGuid;
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out obj) != 0 || obj is not IShellItemImageFactory factory) return null;
            if (factory.GetImage(new SIZE { cx = size, cy = size }, flags, out hbmp) != 0 || hbmp == IntPtr.Zero) return null;
            return FromHBitmap(hbmp);
        }
        catch (COMException) { return null; }
        catch (InvalidCastException) { return null; }
        finally
        {
            if (hbmp != IntPtr.Zero) NativeMethods.DeleteObject(hbmp);
            if (obj != null && Marshal.IsComObject(obj)) Marshal.ReleaseComObject(obj);
        }
    }

    private static IconPixels? FromFileInfo(string path, bool exists, bool isDirectory)
    {
        var info = new SHFILEINFO();
        var flags = SHGFI_ICON | SHGFI_LARGEICON;
        if (!exists) flags |= SHGFI_USEFILEATTRIBUTES;
        var attrs = isDirectory || (!exists && string.IsNullOrEmpty(Path.GetExtension(path))) ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL;
        if (SHGetFileInfo(path, attrs, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), flags) == IntPtr.Zero || info.hIcon == IntPtr.Zero) return null;
        try
        {
            return FromIcon(info.hIcon);
        }
        finally
        {
            NativeMethods.DestroyIcon(info.hIcon);
        }
    }

    /// <summary>Pixels of an HICON (the caller still owns and destroys the icon).</summary>
    internal static IconPixels? FromIcon(IntPtr hIcon)
    {
        if (!GetIconInfo(hIcon, out var ii)) return null;
        try
        {
            return ii.hbmColor == IntPtr.Zero ? null : FromHBitmap(ii.hbmColor);
        }
        finally
        {
            if (ii.hbmColor != IntPtr.Zero) NativeMethods.DeleteObject(ii.hbmColor);
            if (ii.hbmMask != IntPtr.Zero) NativeMethods.DeleteObject(ii.hbmMask);
        }
    }

    private const uint SHGFI_TYPENAME = 0x400;

    /// <summary>Explorer's type description ("Text Document", "應用程式"); empty when unknown.</summary>
    public static string GetTypeName(string path)
    {
        var info = new SHFILEINFO();
        var isDir = Directory.Exists(path);
        var flags = SHGFI_TYPENAME;
        if (!isDir && !File.Exists(path)) flags |= SHGFI_USEFILEATTRIBUTES;
        return SHGetFileInfo(path, isDir ? FILE_ATTRIBUTE_DIRECTORY : FILE_ATTRIBUTE_NORMAL, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), flags) == IntPtr.Zero
            ? ""
            : info.szTypeName ?? "";
    }

    private static IconPixels? FromHBitmap(IntPtr hbmp)
    {
        if (GetObject(hbmp, Marshal.SizeOf<BITMAP>(), out var bmp) == 0 || bmp.bmWidth <= 0 || bmp.bmHeight == 0) return null;
        var w = bmp.bmWidth;
        var h = Math.Abs(bmp.bmHeight);
        var header = new BITMAPINFOHEADER
        {
            biSize = Marshal.SizeOf<BITMAPINFOHEADER>(),
            biWidth = w,
            biHeight = -h, // top-down
            biPlanes = 1,
            biBitCount = 32,
            biCompression = 0,
        };
        var pixels = new byte[w * h * 4];
        var hdc = GetDC(IntPtr.Zero);
        try
        {
            if (GetDIBits(hdc, hbmp, 0, (uint)h, pixels, ref header, 0) == 0) return null;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, hdc);
        }

        // Legacy icons without alpha: make them opaque instead of invisible.
        var anyAlpha = false;
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 0) { anyAlpha = true; break; }
        }
        if (!anyAlpha)
            for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
        return new IconPixels(w, h, pixels);
    }
}
