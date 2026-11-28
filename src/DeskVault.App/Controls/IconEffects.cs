using System.Runtime.CompilerServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DeskVault.App.Controls;

/// <summary>
/// The grey look of an offline shelf entry. It is made once per icon and only for entries that are offline, and it
/// keeps the icon's own transparency, so a tile never needs a second image or an opacity mask.
/// </summary>
public static class IconEffects
{
    private static readonly ConditionalWeakTable<ImageSource, ImageSource> Gray = new();

    public static ImageSource? Grayscale(ImageSource? icon)
    {
        if (icon is not BitmapSource source) return icon;
        if (Gray.TryGetValue(source, out var cached)) return cached;
        var gray = ToGrayscale(source);
        Gray.AddOrUpdate(source, gray);
        return gray;
    }

    /// <summary>Luma of every pixel with the alpha channel untouched (premultiplied pixels stay premultiplied).</summary>
    internal static BitmapSource ToGrayscale(BitmapSource source)
    {
        var format = source.Format == PixelFormats.Bgra32 ? PixelFormats.Bgra32 : PixelFormats.Pbgra32;
        BitmapSource pixels = source.Format == format ? source : new FormatConvertedBitmap(source, format, null, 0);
        var width = pixels.PixelWidth;
        var height = pixels.PixelHeight;
        var stride = width * 4;
        var data = new byte[stride * height];
        pixels.CopyPixels(data, stride, 0);
        for (var i = 0; i < data.Length; i += 4)
        {
            var luma = (byte)((data[i] * 29 + data[i + 1] * 150 + data[i + 2] * 77) >> 8);
            data[i] = luma;
            data[i + 1] = luma;
            data[i + 2] = luma;
        }
        var dpiX = pixels.DpiX > 0 ? pixels.DpiX : 96;
        var dpiY = pixels.DpiY > 0 ? pixels.DpiY : 96;
        var result = BitmapSource.Create(width, height, dpiX, dpiY, format, null, data, stride);
        result.Freeze();
        return result;
    }
}
