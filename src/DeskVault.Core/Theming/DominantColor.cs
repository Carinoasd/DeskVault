namespace DeskVault.Core.Theming;

/// <summary>
/// The representative colour of a picture (the wallpaper thumbnail): pixels that are too dark, too bright or nearly grey
/// are ignored, the rest vote into 24 hue buckets of 15°, weighted towards medium saturation and medium lightness, and
/// the strongest bucket (with half of its neighbours) wins. Its average colour is moved into a comfortable range (no
/// neon, no mud). A picture without enough colour (black, white, grey, a tiny coloured corner) gives no colour at all.
/// </summary>
public static class DominantColor
{
    public const int Buckets = 24;

    /// <summary>Pixels darker than this (HSL lightness) are ignored.</summary>
    public const double MinLightness = 0.12;

    /// <summary>Pixels brighter than this are ignored.</summary>
    public const double MaxLightness = 0.90;

    /// <summary>Pixels less saturated than this count as grey.</summary>
    public const double MinSaturation = 0.18;

    /// <summary>At least this share of the pixels must be coloured, otherwise the picture has no colour.</summary>
    public const double MinColouredShare = 0.03;

    /// <summary>Saturation and lightness of the result are kept inside these ranges.</summary>
    public const double MinResultSaturation = 0.35, MaxResultSaturation = 0.78, MinResultLightness = 0.36, MaxResultLightness = 0.62;

    /// <summary>
    /// The dominant colour of 32-bit BGRA pixels (rows of <paramref name="width"/> × 4 bytes, top-down), or null when the
    /// picture is (nearly) black, white or grey. Transparent pixels (alpha below one half) are ignored.
    /// </summary>
    public static Rgb? Extract(ReadOnlySpan<byte> bgra, int width, int height)
    {
        if (width <= 0 || height <= 0 || bgra.Length < (long)width * height * 4) return null;
        Span<double> score = stackalloc double[Buckets];
        Span<double> sumX = stackalloc double[Buckets];
        Span<double> sumY = stackalloc double[Buckets];
        Span<double> sumS = stackalloc double[Buckets];
        Span<double> sumL = stackalloc double[Buckets];
        score.Clear();
        sumX.Clear();
        sumY.Clear();
        sumS.Clear();
        sumL.Clear();
        var visible = 0;
        var coloured = 0;
        for (var i = 0; i < width * height; i++)
        {
            var p = i * 4;
            if (bgra[p + 3] < 128) continue;
            visible++;
            var (h, s, l) = ColorMath.ToHsl(new Rgb(bgra[p + 2], bgra[p + 1], bgra[p]));
            if (l < MinLightness || l > MaxLightness || s < MinSaturation) continue;
            coloured++;
            // Medium saturation and medium lightness count most; vivid and pale colours still count, but less.
            var ws = Math.Max(0.2, 1 - Math.Abs(s - 0.6) / 0.6 * 0.65);
            var wl = Math.Max(0.2, 1 - Math.Abs(l - 0.5) / 0.5 * 0.7);
            var w = ws * wl;
            var bucket = (int)(h / (360.0 / Buckets)) % Buckets;
            var rad = h * Math.PI / 180;
            score[bucket] += w;
            sumX[bucket] += Math.Cos(rad) * w;
            sumY[bucket] += Math.Sin(rad) * w;
            sumS[bucket] += s * w;
            sumL[bucket] += l * w;
        }
        if (visible == 0 || coloured < Math.Max(1, visible * MinColouredShare)) return null;

        var best = 0;
        var bestScore = double.MinValue;
        for (var b = 0; b < Buckets; b++)
        {
            var neighbours = score[(b + Buckets - 1) % Buckets] + score[(b + 1) % Buckets];
            var total = score[b] + 0.5 * neighbours;
            if (total > bestScore)
            {
                bestScore = total;
                best = b;
            }
        }
        // The average of the winning bucket and its neighbours (circular mean for the hue).
        double x = 0, y = 0, sw = 0, ss = 0, sl = 0;
        foreach (var b in new[] { (best + Buckets - 1) % Buckets, best, (best + 1) % Buckets })
        {
            var f = b == best ? 1.0 : 0.5;
            x += sumX[b] * f;
            y += sumY[b] * f;
            ss += sumS[b] * f;
            sl += sumL[b] * f;
            sw += score[b] * f;
        }
        if (sw <= 0) return null;
        var hue = Math.Atan2(y, x) * 180 / Math.PI;
        if (hue < 0) hue += 360;
        var sat = Math.Clamp(ss / sw, MinResultSaturation, MaxResultSaturation);
        var light = Math.Clamp(sl / sw, MinResultLightness, MaxResultLightness);
        return ColorMath.FromHsl(hue, sat, light);
    }

    /// <summary>Size that fits <paramref name="width"/> × <paramref name="height"/> inside <paramref name="maxSide"/> (never upscaled, at least 1 px).</summary>
    public static (int Width, int Height) FitWithin(int width, int height, int maxSide)
    {
        if (width <= 0 || height <= 0) return (0, 0);
        var longer = Math.Max(width, height);
        if (longer <= maxSide) return (width, height);
        var scale = (double)maxSide / longer;
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }
}
