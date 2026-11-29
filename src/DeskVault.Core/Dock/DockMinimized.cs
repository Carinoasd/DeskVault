namespace DeskVault.Core.Dock;

/// <summary>
/// The dock's area of minimised windows (right of the stacks, left of the Recycle Bin): which windows it shows and in
/// what order. Windows are numbered in the order they were first seen minimised, so the most recently minimised one
/// sits last, next to the Recycle Bin (as on macOS); at most <see cref="MaxShown"/>, the oldest drop out first. A
/// window that is restored or closed is forgotten, and gets a new place when it is minimised again.
/// </summary>
public sealed class MinimizedWindowOrder
{
    public const int MaxShown = 6;

    private readonly Dictionary<long, long> _seen = new();
    private long _sequence;

    /// <summary>
    /// Records the windows minimised now, in the order the system lists them (top of the z-order first: a window that
    /// was just minimised is listed after the others), and returns the ones to show, oldest first.
    /// </summary>
    public IReadOnlyList<long> Update(IEnumerable<long> minimized)
    {
        var now = new List<long>();
        var set = new HashSet<long>();
        foreach (var handle in minimized)
            if (handle != 0 && set.Add(handle)) now.Add(handle);
        foreach (var gone in _seen.Keys.Where(k => !set.Contains(k)).ToList()) _seen.Remove(gone);
        foreach (var handle in now)
            if (!_seen.ContainsKey(handle)) _seen[handle] = ++_sequence;
        return _seen.OrderBy(kv => kv.Value).Select(kv => kv.Key).TakeLast(MaxShown).ToList();
    }

    /// <summary>A window restored from the dock: forgotten at once (it is no longer minimised).</summary>
    public void Forget(long handle) => _seen.Remove(handle);

    public int Count => _seen.Count;
}

/// <summary>Checks and sizes for the genie animation's in-memory pictures of windows.</summary>
public static class GenieFrameCheck
{
    /// <summary>
    /// Whether 32-bit BGR(A) pixels are (nearly) all black: a window that could not be drawn, or protected content such
    /// as DRM video. About 4096 pixels are sampled; the alpha byte is ignored.
    /// </summary>
    public static bool IsNearlyBlack(ReadOnlySpan<byte> pixels)
    {
        var count = pixels.Length / 4;
        if (count == 0) return true;
        var step = Math.Max(1, count / 4096);
        long sum = 0;
        var samples = 0;
        var brightest = 0;
        for (var p = 0; p < count; p += step)
        {
            var i = p * 4;
            var luma = (pixels[i] + 2 * pixels[i + 1] + pixels[i + 2]) / 4;
            sum += luma;
            samples++;
            if (luma > brightest) brightest = luma;
        }
        return sum / samples < 8 && brightest < 40;
    }

    /// <summary>A width × height scaled down (never up) to fit <paramref name="maxDimension"/>, at least 1 × 1.</summary>
    public static (int Width, int Height) FitWithin(int width, int height, int maxDimension)
    {
        if (width <= 0 || height <= 0) return (1, 1);
        var max = Math.Max(1, maxDimension);
        var scale = Math.Min(1.0, (double)max / Math.Max(width, height));
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }
}
