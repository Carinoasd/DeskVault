using System.Runtime.InteropServices;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;

namespace DeskVault.Win32;

/// <summary>
/// A live DWM thumbnail of another program's window, drawn by the compositor into a region of one of DeskVault's
/// windows (DwmRegisterThumbnail). Read-only: the source window is only looked at, never touched. The destination must
/// be an ordinary, non-layered window (WPF AllowsTransparency="False"): DWM does not draw thumbnails into layered
/// windows. Every handle is registered with <see cref="ExitResources"/>, so it is released on every exit path.
/// </summary>
public sealed class DwmThumbnail : IDisposable
{
    private const int DWM_TNP_RECTDESTINATION = 0x1;
    private const int DWM_TNP_OPACITY = 0x4;
    private const int DWM_TNP_VISIBLE = 0x8;
    private const int DWM_TNP_SOURCECLIENTAREAONLY = 0x10;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx, cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DWM_THUMBNAIL_PROPERTIES
    {
        public int dwFlags;
        public RECT rcDestination;
        public RECT rcSource;
        public byte opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool fVisible;
        [MarshalAs(UnmanagedType.Bool)] public bool fSourceClientAreaOnly;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmRegisterThumbnail(IntPtr destination, IntPtr source, out IntPtr thumbnail);

    [DllImport("dwmapi.dll")]
    private static extern int DwmUnregisterThumbnail(IntPtr thumbnail);

    [DllImport("dwmapi.dll")]
    private static extern int DwmQueryThumbnailSourceSize(IntPtr thumbnail, out SIZE size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail, ref DWM_THUMBNAIL_PROPERTIES properties);

    [DllImport("dwmapi.dll")]
    private static extern int DwmIsCompositionEnabled([MarshalAs(UnmanagedType.Bool)] out bool enabled);

    private IntPtr _handle;
    private readonly IDisposable? _exitToken;

    private static int _live;

    private DwmThumbnail(IntPtr handle, IntPtr source)
    {
        _handle = handle;
        Source = source;
        Interlocked.Increment(ref _live);
        _exitToken = ExitResources.Shared.Register("DwmRegisterThumbnail", Release);
    }

    /// <summary>The window being shown.</summary>
    public IntPtr Source { get; }

    public bool IsRegistered => _handle != IntPtr.Zero;

    /// <summary>Thumbnails registered and not yet released (sandbox leak check).</summary>
    public static int LiveCount => Volatile.Read(ref _live);

    /// <summary>Desktop composition is on (always on Windows 8 and later).</summary>
    public static bool IsCompositionEnabled()
    {
        try
        {
            return DwmIsCompositionEnabled(out var on) == 0 && on;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
    }

    /// <summary>Registers a thumbnail of <paramref name="source"/> inside <paramref name="destination"/>; null when DWM refuses.</summary>
    public static DwmThumbnail? Register(IntPtr destination, IntPtr source)
    {
        if (destination == IntPtr.Zero || source == IntPtr.Zero) return null;
        var hr = DwmRegisterThumbnail(destination, source, out var handle);
        if (hr != 0 || handle == IntPtr.Zero)
        {
            AppLogger.Warn($"DwmRegisterThumbnail failed (0x{hr:X8})");
            return null;
        }
        return new DwmThumbnail(handle, source);
    }

    /// <summary>Size of the source window in pixels (0 × 0 when it is gone).</summary>
    public (int Width, int Height) SourceSize()
    {
        if (_handle == IntPtr.Zero || DwmQueryThumbnailSourceSize(_handle, out var size) != 0) return (0, 0);
        return (size.cx, size.cy);
    }

    /// <summary>
    /// Draws the thumbnail into <paramref name="destination"/> (pixels relative to the destination window's client
    /// area), letterboxed to keep the source's aspect ratio.
    /// </summary>
    public bool Update(PixelRect destination, bool visible = true, byte opacity = 255)
    {
        if (_handle == IntPtr.Zero) return false;
        var (w, h) = SourceSize();
        var fit = Core.Dock.DockPreviewLayout.Fit(destination, w, h);
        var props = new DWM_THUMBNAIL_PROPERTIES
        {
            dwFlags = DWM_TNP_RECTDESTINATION | DWM_TNP_VISIBLE | DWM_TNP_OPACITY | DWM_TNP_SOURCECLIENTAREAONLY,
            rcDestination = new RECT
            {
                Left = (int)Math.Round(fit.Left), Top = (int)Math.Round(fit.Top), Right = (int)Math.Round(fit.Right), Bottom = (int)Math.Round(fit.Bottom),
            },
            opacity = opacity,
            fVisible = visible && fit.Width > 0 && fit.Height > 0,
            fSourceClientAreaOnly = false,
        };
        return DwmUpdateThumbnailProperties(_handle, ref props) == 0;
    }

    private void Release()
    {
        var h = Interlocked.Exchange(ref _handle, IntPtr.Zero);
        if (h == IntPtr.Zero) return;
        DwmUnregisterThumbnail(h);
        Interlocked.Decrement(ref _live);
    }

    /// <summary>Unregisters the thumbnail now (and removes it from the exit list).</summary>
    public void Dispose()
    {
        if (_exitToken != null) _exitToken.Dispose();
        else Release();
    }
}
