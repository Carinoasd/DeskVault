using System.Runtime.InteropServices;

namespace DeskVault.Win32;

/// <summary>
/// Sandbox diagnostics: the pixels of one of DeskVault's own windows as Windows composes them (PrintWindow with
/// PW_RENDERFULLCONTENT), so a check can see exactly what is on screen for that window — and nothing else: this is
/// never a screen capture, other windows and the desktop cannot appear in it.
/// </summary>
public static class WindowSnapshot
{
    private const uint PW_RENDERFULLCONTENT = 0x2;

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight;
        public short biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PrintWindow(IntPtr hwnd, IntPtr hdc, uint flags);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER header, uint usage, out IntPtr bits, IntPtr section, uint offset);

    /// <summary>BGRA pixels (top-down) of <paramref name="hwnd"/>; null when it cannot be read.</summary>
    public static (byte[] Pixels, int Width, int Height)? Capture(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return null;
        // Only DeskVault's own windows: never another program's.
        GetWindowThreadProcessId(hwnd, out var processId);
        if (processId != (uint)Environment.ProcessId) return null;
        var bounds = DesktopLayerHelper.GetWindowBounds(hwnd);
        var w = (int)bounds.Width;
        var h = (int)bounds.Height;
        if (w <= 0 || h <= 0) return null;
        var screen = GetDC(IntPtr.Zero);
        var dc = CreateCompatibleDC(screen);
        var header = new BITMAPINFOHEADER { biSize = Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        var bitmap = CreateDIBSection(dc, ref header, 0, out var bits, IntPtr.Zero, 0);
        try
        {
            if (bitmap == IntPtr.Zero) return null;
            var old = SelectObject(dc, bitmap);
            var ok = PrintWindow(hwnd, dc, PW_RENDERFULLCONTENT);
            SelectObject(dc, old);
            if (!ok) return null;
            var pixels = new byte[w * h * 4];
            Marshal.Copy(bits, pixels, 0, pixels.Length);
            return (pixels, w, h);
        }
        finally
        {
            if (bitmap != IntPtr.Zero) NativeMethods.DeleteObject(bitmap);
            DeleteDC(dc);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }
}
