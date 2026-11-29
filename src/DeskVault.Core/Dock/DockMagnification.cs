namespace DeskVault.Core.Dock;

/// <summary>
/// The dock's wave magnification: a smooth cosine falloff around the pointer, and the row layout that follows from it.
/// Pure arithmetic on caller-owned spans, so the per-frame animation allocates nothing and queries nothing.
/// </summary>
public static class DockMagnification
{
    /// <summary>Default reach of the wave, in icon sizes, from the pointer to where an icon is back at rest.</summary>
    public const double DefaultSpread = 2.6;

    /// <summary>
    /// Scale of an icon whose centre is <paramref name="distance"/> away from the pointer: <paramref name="maxScale"/>
    /// right under it, easing along half a cosine wave to 1 at <paramref name="radius"/> and beyond.
    /// </summary>
    public static double Scale(double distance, double radius, double maxScale)
    {
        if (!double.IsFinite(distance) || !double.IsFinite(radius) || !double.IsFinite(maxScale) || radius <= 0 || maxScale <= 1) return 1;
        var d = Math.Abs(distance);
        if (d >= radius) return 1;
        return 1 + (maxScale - 1) * 0.5 * (1 + Math.Cos(Math.PI * d / radius));
    }

    /// <summary>
    /// Lays out a row of slots along the dock's main axis. <paramref name="baseSizes"/> are the slot lengths at rest
    /// (icons, and separators that never grow when <paramref name="grows"/> is false); <paramref name="pointer"/> is the
    /// pointer position in the resting layout (NaN: not over the dock). Writes each slot's scale and start offset and
    /// returns the start and length of the row. The slot under the pointer stays under the pointer: the row grows
    /// around it rather than sliding away, so the wave never chases the mouse.
    /// </summary>
    public static (double Start, double Length) Layout(
        ReadOnlySpan<double> baseSizes, ReadOnlySpan<bool> grows, double gap, double pointer, double maxScale, double radius,
        Span<double> scales, Span<double> offsets)
    {
        var n = baseSizes.Length;
        if (grows.Length < n || scales.Length < n || offsets.Length < n) throw new ArgumentException("Every span needs one entry per slot.");
        var restLength = 0.0;
        for (var i = 0; i < n; i++) restLength += baseSizes[i] + (i > 0 ? gap : 0);

        var active = double.IsFinite(pointer) && double.IsFinite(maxScale) && maxScale > 1 && n > 0;
        var position = 0.0;
        var anchorIndex = -1;
        var anchorInto = 0.0;
        var anchorRest = 0.0;
        for (var i = 0; i < n; i++)
        {
            var size = baseSizes[i];
            var scale = 1.0;
            if (active && grows[i]) scale = Scale(pointer - (position + size / 2), radius, maxScale);
            scales[i] = scale;
            if (active && anchorIndex < 0 && (pointer < position + size + gap || i == n - 1))
            {
                anchorIndex = i;
                anchorRest = Math.Clamp(pointer, 0, restLength);
                anchorInto = Math.Clamp(anchorRest - position, 0, size + gap);
            }
            position += size + gap;
        }

        var length = 0.0;
        var anchorNow = 0.0;
        for (var i = 0; i < n; i++)
        {
            offsets[i] = length;
            var grown = baseSizes[i] * scales[i];
            if (i == anchorIndex)
            {
                // Over the icon the point scales with it (its centre stays its centre); over the gap it moves as is.
                var size = baseSizes[i];
                anchorNow = length + (anchorInto <= size && size > 0 ? anchorInto / size * grown : grown + (anchorInto - size));
            }
            length += grown + (i < n - 1 ? gap : 0);
        }
        var shift = active ? anchorRest - anchorNow : 0;
        for (var i = 0; i < n; i++) offsets[i] += shift;
        return (shift, length);
    }

    /// <summary>Length of the row with <paramref name="count"/> icons when it is magnified the most (pointer over its middle).</summary>
    public static double MaxLength(int count, double iconSize, double gap, double maxScale, double radius)
    {
        if (count <= 0) return 0;
        Span<double> sizes = count <= 128 ? stackalloc double[count] : new double[count];
        Span<bool> grows = count <= 128 ? stackalloc bool[count] : new bool[count];
        Span<double> scales = count <= 128 ? stackalloc double[count] : new double[count];
        Span<double> offsets = count <= 128 ? stackalloc double[count] : new double[count];
        sizes.Fill(iconSize);
        grows.Fill(true);
        var rest = count * iconSize + (count - 1) * gap;
        var best = rest;
        // The longest row: pointer on an icon centre or between two icons, whichever grows more.
        foreach (var pointer in new[] { rest / 2, rest / 2 + (iconSize + gap) / 2 })
            best = Math.Max(best, Layout(sizes, grows, gap, Math.Min(pointer, rest), maxScale, radius, scales, offsets).Length);
        return best;
    }

    /// <summary>
    /// Icon size at rest that keeps a row of <paramref name="count"/> icons (plus <paramref name="fixedLength"/> for
    /// separators and padding) inside <paramref name="available"/> even at full magnification; never above the
    /// preferred size and never below 16 DIP.
    /// </summary>
    public static double FitIconSize(int count, double preferred, double gap, double fixedLength, double available, double maxScale, double spread = DefaultSpread)
    {
        if (count <= 0 || available <= 0) return preferred;
        var size = preferred;
        for (var i = 0; i < 40 && size > 16; i++)
        {
            if (MaxLength(count, size, gap, maxScale, size * spread) + fixedLength <= available) return size;
            size = Math.Max(16, size * 0.95);
        }
        return Math.Max(16, size);
    }

    /// <summary>Moves a row starting at <paramref name="start"/> so that it stays inside [min, max] (centred when it cannot fit).</summary>
    public static double ClampStart(double start, double length, double min, double max)
    {
        if (length >= max - min) return min + (max - min - length) / 2;
        if (start < min) return min;
        if (start + length > max) return max - length;
        return start;
    }

    /// <summary>
    /// One frame of exponential smoothing towards <paramref name="target"/>: the same feel at 60, 120 or 144 FPS.
    /// <paramref name="timeConstant"/> is how long it takes to close 63 % of the distance.
    /// </summary>
    public static double Approach(double current, double target, double elapsedSeconds, double timeConstant)
    {
        if (timeConstant <= 0 || elapsedSeconds <= 0) return elapsedSeconds > 0 ? target : current;
        var k = 1 - Math.Exp(-elapsedSeconds / timeConstant);
        var next = current + (target - current) * k;
        return Math.Abs(target - next) < 0.0005 ? target : next;
    }
}
