using System.Runtime.InteropServices;
using DeskVault.Core.Dock;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;

namespace DeskVault.Win32;

/// <summary>A window's picture for the genie animation: 32-bit BGR pixels, top-down, in memory only.</summary>
public sealed record GenieFrame(byte[] Pixels, int Width, int Height, PixelRect Bounds);

/// <summary>
/// The genie minimise animation's picture of the window being minimised from the dock: the window as Windows composes
/// it (PrintWindow with PW_RENDERFULLCONTENT) into an in-memory DIB, cropped to its visible frame and scaled down with
/// GDI's halftone filter to at most a given size. It only ever lives in managed memory for the animation (under 300 ms)
/// and the small thumbnail of the dock's minimised area: nothing is written to a file, a stream or the clipboard, and
/// every GDI object is released before returning. Null when the window cannot be drawn, its program is not responding,
/// or the picture is (nearly) black, such as protected video: the animation then shows the program's icon on a glass
/// card. Nothing is injected into the program. (WindowSnapshot, DeskVault's own windows for sandbox checks, is a
/// separate class and stays restricted to them.)
/// </summary>
public static class GenieFrameCapture
{
    private const uint PW_RENDERFULLCONTENT = 0x2;
    private const int HALFTONE = 4;
    private const uint SRCCOPY = 0x00CC0020;
    private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
    private const int MaxSource = 8192;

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
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsHungAppWindow(IntPtr hwnd);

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

    [DllImport("gdi32.dll")]
    private static extern int SetStretchBltMode(IntPtr hdc, int mode);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetBrushOrgEx(IntPtr hdc, int x, int y, IntPtr previous);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StretchBlt(IntPtr dest, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);

    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GdiFlush();

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out NativeMethods.RECT value, int size);

    /// <summary>The visible frame of a window (without the invisible resize borders), physical pixels.</summary>
    public static PixelRect VisibleBounds(IntPtr hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out var r, Marshal.SizeOf<NativeMethods.RECT>()) == 0 && r.Right > r.Left && r.Bottom > r.Top)
            return new PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        return DesktopLayerHelper.GetWindowBounds(hwnd);
    }

    /// <summary>The window's picture, scaled down to fit <paramref name="maxDimension"/>; null when there is none.</summary>
    public static GenieFrame? TryCapture(IntPtr hwnd, int maxDimension)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd) || IsIconic(hwnd) || IsHungAppWindow(hwnd)) return null;
        var window = DesktopLayerHelper.GetWindowBounds(hwnd);
        var visible = VisibleBounds(hwnd);
        var w = (int)window.Width;
        var h = (int)window.Height;
        if (w <= 0 || h <= 0 || w > MaxSource || h > MaxSource) return null;
        // The visible frame inside the window's own rectangle.
        var cx = Math.Clamp((int)(visible.X - window.X), 0, w - 1);
        var cy = Math.Clamp((int)(visible.Y - window.Y), 0, h - 1);
        var cw = Math.Clamp((int)visible.Width, 1, w - cx);
        var ch = Math.Clamp((int)visible.Height, 1, h - cy);
        var (tw, th) = GenieFrameCheck.FitWithin(cw, ch, Math.Clamp(maxDimension, 16, 4096));

        var screen = GetDC(IntPtr.Zero);
        var fullDc = CreateCompatibleDC(screen);
        var smallDc = CreateCompatibleDC(screen);
        var fullHeader = new BITMAPINFOHEADER { biSize = Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
        var smallHeader = new BITMAPINFOHEADER { biSize = Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = tw, biHeight = -th, biPlanes = 1, biBitCount = 32 };
        var full = CreateDIBSection(fullDc, ref fullHeader, 0, out _, IntPtr.Zero, 0);
        var small = CreateDIBSection(smallDc, ref smallHeader, 0, out var smallBits, IntPtr.Zero, 0);
        var oldFull = IntPtr.Zero;
        var oldSmall = IntPtr.Zero;
        try
        {
            if (full == IntPtr.Zero || small == IntPtr.Zero) return null;
            oldFull = SelectObject(fullDc, full);
            oldSmall = SelectObject(smallDc, small);
            if (!PrintWindow(hwnd, fullDc, PW_RENDERFULLCONTENT)) return null;
            SetStretchBltMode(smallDc, HALFTONE);
            SetBrushOrgEx(smallDc, 0, 0, IntPtr.Zero);
            if (!StretchBlt(smallDc, 0, 0, tw, th, fullDc, cx, cy, cw, ch, SRCCOPY)) return null;
            GdiFlush();
            var pixels = new byte[tw * th * 4];
            Marshal.Copy(smallBits, pixels, 0, pixels.Length);
            if (GenieFrameCheck.IsNearlyBlack(pixels)) return null;
            return new GenieFrame(pixels, tw, th, visible);
        }
        finally
        {
            if (oldFull != IntPtr.Zero) SelectObject(fullDc, oldFull);
            if (oldSmall != IntPtr.Zero) SelectObject(smallDc, oldSmall);
            if (full != IntPtr.Zero) NativeMethods.DeleteObject(full);
            if (small != IntPtr.Zero) NativeMethods.DeleteObject(small);
            DeleteDC(fullDc);
            DeleteDC(smallDc);
            ReleaseDC(IntPtr.Zero, screen);
        }
    }

    /// <summary>
    /// <see cref="TryCapture"/> on a worker thread, given up after <paramref name="timeout"/>: a slow program never
    /// holds up the click (the capture still releases everything when it finishes).
    /// </summary>
    public static async Task<GenieFrame?> CaptureAsync(IntPtr hwnd, int maxDimension, TimeSpan timeout)
    {
        var work = Task.Run(() => TryCapture(hwnd, maxDimension));
        try
        {
            return await work.WaitAsync(timeout).ConfigureAwait(true);
        }
        catch (TimeoutException)
        {
            AppLogger.Info("Genie capture took too long; the icon card is shown instead");
            return null;
        }
    }
}
