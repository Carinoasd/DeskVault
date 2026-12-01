using System.Globalization;

namespace DeskVault.Core.Theming;

/// <summary>An opaque sRGB colour.</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    public string Hex => $"#{R:X2}{G:X2}{B:X2}";

    public override string ToString() => Hex;

    /// <summary>"#RRGGBB", "RRGGBB" or "#RGB" (case-insensitive, surrounding spaces ignored); anything else fails.</summary>
    public static bool TryParse(string? text, out Rgb rgb)
    {
        rgb = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim();
        if (t.StartsWith('#')) t = t[1..];
        if (t.Length == 3) t = string.Concat(t.Select(c => new string(c, 2)));
        if (t.Length != 6 || !t.All(Uri.IsHexDigit)) return false;
        var v = int.Parse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        rgb = new Rgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    public static Rgb Parse(string text) => TryParse(text, out var c) ? c : throw new FormatException("Not a #RRGGBB colour: " + text);
}

/// <summary>
/// Colour arithmetic shared by the accent palette, the wallpaper colour and the audits: HSL conversion, WCAG relative
/// luminance and contrast (the 0.03928 threshold of WCAG 2.0, like the source audits), and translucent surfaces
/// composited over a black and a white desktop.
/// </summary>
public static class ColorMath
{
    public static double Luminance(Rgb c) => Luminance(c.R / 255.0, c.G / 255.0, c.B / 255.0);

    public static double Luminance(double r, double g, double b)
    {
        static double Channel(double v) => v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        return 0.2126 * Channel(r) + 0.7152 * Channel(g) + 0.0722 * Channel(b);
    }

    public static double Contrast(double luminanceA, double luminanceB) =>
        (Math.Max(luminanceA, luminanceB) + 0.05) / (Math.Min(luminanceA, luminanceB) + 0.05);

    public static double Contrast(Rgb a, Rgb b) => Contrast(Luminance(a), Luminance(b));

    /// <summary>Hue in degrees [0, 360), saturation and lightness in [0, 1].</summary>
    public static (double H, double S, double L) ToHsl(Rgb c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        var d = max - min;
        if (d < 1e-9) return (0, 0, l);
        var s = d / (1 - Math.Abs(2 * l - 1));
        double h;
        if (max == r) h = (g - b) / d % 6;
        else if (max == g) h = (b - r) / d + 2;
        else h = (r - g) / d + 4;
        h *= 60;
        if (h < 0) h += 360;
        return (h, Math.Clamp(s, 0, 1), l);
    }

    public static Rgb FromHsl(double h, double s, double l)
    {
        h = (h % 360 + 360) % 360;
        s = Math.Clamp(s, 0, 1);
        l = Math.Clamp(l, 0, 1);
        var c = (1 - Math.Abs(2 * l - 1)) * s;
        var x = c * (1 - Math.Abs(h / 60 % 2 - 1));
        var m = l - c / 2;
        var (r, g, b) = (int)(h / 60) switch
        {
            0 => (c, x, 0.0),
            1 => (x, c, 0.0),
            2 => (0.0, c, x),
            3 => (0.0, x, c),
            4 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        static byte Byte(double v) => (byte)Math.Clamp(Math.Round(v * 255), 0, 255);
        return new Rgb(Byte(r + m), Byte(g + m), Byte(b + m));
    }

    /// <summary>"#AA" + the colour's "RRGGBB": a translucent brush value.</summary>
    public static string WithAlpha(byte alpha, Rgb c) => $"#{alpha:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
}

/// <summary>
/// A surface text is drawn on, written "#RRGGBB" or "#AARRGGBB". A translucent one is judged over a black and a white
/// desktop (in double precision, as the source audits do), so text on it is readable whatever shows through.
/// </summary>
public sealed class Surface
{
    public Surface(string hex)
    {
        Hex = hex;
        var t = hex.TrimStart('#');
        if (t.Length is not (6 or 8) || !t.All(Uri.IsHexDigit)) throw new FormatException("Not a #RRGGBB / #AARRGGBB colour: " + hex);
        var argb = t.Length == 8 ? t : "FF" + t;
        double Byte(int i) => int.Parse(argb.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
        var (a, r, g, b) = (Byte(0), Byte(1), Byte(2), Byte(3));
        Luminances = a >= 1
            ? new[] { ColorMath.Luminance(r, g, b) }
            : new[] { 0.0, 1.0 }.Select(d => ColorMath.Luminance(r * a + d * (1 - a), g * a + d * (1 - a), b * a + d * (1 - a))).ToArray();
    }

    public string Hex { get; }

    /// <summary>One luminance for an opaque surface; over black and over white for a translucent one.</summary>
    public IReadOnlyList<double> Luminances { get; }

    /// <summary>The lowest contrast of <paramref name="text"/> on this surface.</summary>
    public double WorstContrast(Rgb text)
    {
        var lt = ColorMath.Luminance(text);
        return Luminances.Min(ls => ColorMath.Contrast(lt, ls));
    }

    public override string ToString() => Hex;
}
