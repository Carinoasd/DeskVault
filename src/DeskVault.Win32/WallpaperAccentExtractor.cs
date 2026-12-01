using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Theming;

namespace DeskVault.Win32;

/// <summary>32-bit straight-alpha BGRA pixels, top-down rows of <see cref="Width"/> × 4 bytes.</summary>
public sealed record PixelSample(int Width, int Height, byte[] Bgra);

/// <summary>
/// The accent colour of the current wallpaper, read from the wallpaper's picture file and never from the screen (no
/// BitBlt, no CopyFromScreen). The file is opened read-only with FileShare.ReadWrite | FileShare.Delete, so Windows and
/// other programs can still replace or delete it, copied into memory and closed at once; WIC then decodes it straight to
/// a thumbnail whose longer side is at most <see cref="SampleSize"/> px, and every COM object and buffer is released
/// before <see cref="DominantColor"/> picks the colour. Nothing is written to disk and the path is never logged.
/// Sandboxed runs read only the picture named by DESKVAULT_WALLPAPER.
/// </summary>
public static class WallpaperAccentExtractor
{
    public const int SampleSize = 96;

    /// <summary>Larger files are not read (a wallpaper picture is a few megabytes).</summary>
    public const long MaxFileBytes = 64L * 1024 * 1024;

    private const uint SPI_GETDESKWALLPAPER = 0x0073;
    private const int WICDecodeMetadataCacheOnDemand = 0;
    private const int WICBitmapInterpolationModeFant = 3;
    private const int WICBitmapDitherTypeNone = 0;
    private const int WICBitmapPaletteTypeCustom = 0;
    private static readonly Guid PixelFormat32bppBGRA = new("6fddc324-4e03-4bfe-b185-3d77768dc90f");

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "SystemParametersInfoW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, [Out] char[] pvParam, uint fWinIni);

    /// <summary>A read-only stream over a copy of the buffer (shlwapi, Windows Vista and later).</summary>
    [DllImport("shlwapi.dll", ExactSpelling = true)]
    private static extern IStream? SHCreateMemStream(byte[] pInit, uint cbInit);

    [ComImport, Guid("cacaf262-9370-4615-a13b-9f5539da4c0a")]
    private class WICImagingFactory
    {
    }

    [ComImport, Guid("ec5ec8a9-c395-4314-9c77-54d7a935ff70"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICImagingFactory
    {
        // Only the slots up to CreateBitmapScaler are declared; the unused ones are never called.
        [PreserveSig] int CreateDecoderFromFilename();
        [PreserveSig] int CreateDecoderFromStream(IStream pIStream, IntPtr pguidVendor, int metadataOptions, out IWICBitmapDecoder ppIDecoder);
        [PreserveSig] int CreateDecoderFromFileHandle();
        [PreserveSig] int CreateComponentInfo();
        [PreserveSig] int CreateDecoder();
        [PreserveSig] int CreateEncoder();
        [PreserveSig] int CreatePalette();
        [PreserveSig] int CreateFormatConverter(out IWICFormatConverter ppIFormatConverter);
        [PreserveSig] int CreateBitmapScaler(out IWICBitmapScaler ppIBitmapScaler);
    }

    [ComImport, Guid("9EDDE9E7-8DEE-47ea-99DF-E6FAF2ED44BF"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICBitmapDecoder
    {
        [PreserveSig] int QueryCapability();
        [PreserveSig] int Initialize();
        [PreserveSig] int GetContainerFormat();
        [PreserveSig] int GetDecoderInfo();
        [PreserveSig] int CopyPalette();
        [PreserveSig] int GetMetadataQueryReader();
        [PreserveSig] int GetPreview();
        [PreserveSig] int GetColorContexts();
        [PreserveSig] int GetThumbnail();
        [PreserveSig] int GetFrameCount(out uint pCount);
        [PreserveSig] int GetFrame(uint index, out IWICBitmapSource ppIBitmapFrame);
    }

    [ComImport, Guid("00000120-a8f2-4877-ba0a-fd2b6645fb94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICBitmapSource
    {
        [PreserveSig] int GetSize(out uint puiWidth, out uint puiHeight);
        [PreserveSig] int GetPixelFormat(out Guid pPixelFormat);
        [PreserveSig] int GetResolution(out double pDpiX, out double pDpiY);
        [PreserveSig] int CopyPalette(IntPtr pIPalette);
        [PreserveSig] int CopyPixels(IntPtr prc, uint cbStride, uint cbBufferSize, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] byte[] pbBuffer);
    }

    [ComImport, Guid("00000302-a8f2-4877-ba0a-fd2b6645fb94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICBitmapScaler
    {
        [PreserveSig] int GetSize(out uint puiWidth, out uint puiHeight);
        [PreserveSig] int GetPixelFormat(out Guid pPixelFormat);
        [PreserveSig] int GetResolution(out double pDpiX, out double pDpiY);
        [PreserveSig] int CopyPalette(IntPtr pIPalette);
        [PreserveSig] int CopyPixels(IntPtr prc, uint cbStride, uint cbBufferSize, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] byte[] pbBuffer);
        [PreserveSig] int Initialize(IWICBitmapSource pISource, uint uiWidth, uint uiHeight, int mode);
    }

    [ComImport, Guid("00000301-a8f2-4877-ba0a-fd2b6645fb94"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IWICFormatConverter
    {
        [PreserveSig] int GetSize(out uint puiWidth, out uint puiHeight);
        [PreserveSig] int GetPixelFormat(out Guid pPixelFormat);
        [PreserveSig] int GetResolution(out double pDpiX, out double pDpiY);
        [PreserveSig] int CopyPalette(IntPtr pIPalette);
        [PreserveSig] int CopyPixels(IntPtr prc, uint cbStride, uint cbBufferSize, [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] byte[] pbBuffer);
        [PreserveSig] int Initialize(IWICBitmapSource pISource, [In] ref Guid dstFormat, int dither, IntPtr pIPalette, double alphaThresholdPercent, int paletteTranslate);
    }

    /// <summary>
    /// The wallpaper picture: the file Windows reports (SPI_GETDESKWALLPAPER), or Windows' own transcoded copy when that
    /// file is gone. Null for a solid-colour background. A sandboxed run only ever uses DESKVAULT_WALLPAPER.
    /// </summary>
    public static string? WallpaperPath()
    {
        if (DataPaths.SandboxWallpaper is { } sandbox) return sandbox.Length > 0 && File.Exists(sandbox) ? sandbox : null;
        var buffer = new char[1024];
        if (!SystemParametersInfo(SPI_GETDESKWALLPAPER, (uint)buffer.Length, buffer, 0)) return null;
        var end = Array.IndexOf(buffer, '\0');
        var path = new string(buffer, 0, end >= 0 ? end : buffer.Length).Trim();
        if (path.Length == 0) return null;
        if (File.Exists(path)) return path;
        var transcoded = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Microsoft", "Windows", "Themes", "TranscodedWallpaper");
        return File.Exists(transcoded) ? transcoded : null;
    }

    /// <summary>The accent "#RRGGBB" of the current wallpaper; null without a picture, for an unreadable one or one without a clear colour.</summary>
    public static string? ExtractAccentHex() => WallpaperPath() is { } path ? ExtractAccentHex(path) : null;

    /// <summary>The accent "#RRGGBB" of the picture at <paramref name="path"/>; null when unreadable or without a clear colour.</summary>
    public static string? ExtractAccentHex(string path)
    {
        var sample = ReadSample(path);
        return sample == null ? null : DominantColor.Extract(sample.Bgra, sample.Width, sample.Height)?.Hex;
    }

    /// <summary>The picture at <paramref name="path"/> as BGRA pixels whose longer side is at most <paramref name="maxSide"/>; null when unreadable.</summary>
    public static PixelSample? ReadSample(string path, int maxSide = SampleSize)
    {
        try
        {
            byte[] data;
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, FileOptions.SequentialScan))
            {
                if (stream.Length <= 0 || stream.Length > MaxFileBytes) return null;
                data = new byte[stream.Length];
                stream.ReadExactly(data);
            }
            // The file is closed here; only the copy in memory is decoded.
            return Decode(data, Math.Clamp(maxSide, 1, SampleSize));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or InvalidCastException
                                       or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            AppLogger.Warn("The wallpaper picture could not be read (" + ex.GetType().Name + ")");
            return null;
        }
    }

    private static PixelSample? Decode(byte[] data, int maxSide)
    {
        IWICImagingFactory? factory = null;
        IStream? stream = null;
        IWICBitmapDecoder? decoder = null;
        IWICBitmapSource? frame = null;
        IWICBitmapScaler? scaler = null;
        IWICFormatConverter? converter = null;
        try
        {
            factory = (IWICImagingFactory)new WICImagingFactory();
            stream = SHCreateMemStream(data, (uint)data.Length);
            if (stream == null) return null;
            if (factory.CreateDecoderFromStream(stream, IntPtr.Zero, WICDecodeMetadataCacheOnDemand, out decoder) < 0 || decoder == null) return null;
            if (decoder.GetFrameCount(out var frames) < 0 || frames == 0) return null;
            if (decoder.GetFrame(0, out frame) < 0 || frame == null) return null;
            if (frame.GetSize(out var w, out var h) < 0 || w == 0 || h == 0) return null;
            var (tw, th) = DominantColor.FitWithin((int)Math.Min(w, int.MaxValue), (int)Math.Min(h, int.MaxValue), maxSide);
            if (factory.CreateBitmapScaler(out scaler) < 0 || scaler == null) return null;
            if (scaler.Initialize(frame, (uint)tw, (uint)th, WICBitmapInterpolationModeFant) < 0) return null;
            if (factory.CreateFormatConverter(out converter) < 0 || converter == null) return null;
            var format = PixelFormat32bppBGRA;
            if (converter.Initialize((IWICBitmapSource)scaler, ref format, WICBitmapDitherTypeNone, IntPtr.Zero, 0, WICBitmapPaletteTypeCustom) < 0) return null;
            var stride = tw * 4;
            var pixels = new byte[stride * th];
            if (converter.CopyPixels(IntPtr.Zero, (uint)stride, (uint)pixels.Length, pixels) < 0) return null;
            return new PixelSample(tw, th, pixels);
        }
        finally
        {
            Release(converter);
            Release(scaler);
            Release(frame);
            Release(decoder);
            Release(stream);
            Release(factory);
        }
    }

    private static void Release(object? com)
    {
        if (com != null && Marshal.IsComObject(com)) Marshal.FinalReleaseComObject(com);
    }
}
