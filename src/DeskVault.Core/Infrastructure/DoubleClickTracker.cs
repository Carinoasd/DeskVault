namespace DeskVault.Core.Infrastructure;

/// <summary>
/// Recognises a double click from raw button-down events (low-level mouse hook): two presses within the system
/// double-click time and a few pixels of each other. Pure and allocation free, so the hook callback stays trivial.
/// </summary>
public sealed class DoubleClickTracker
{
    private readonly uint _maxIntervalMs;
    private readonly int _maxDistance;
    private bool _hasFirst;
    private int _x;
    private int _y;
    private uint _time;

    /// <param name="maxIntervalMs">GetDoubleClickTime().</param>
    /// <param name="maxDistance">Largest movement between the two presses, in pixels (the spec allows 4).</param>
    public DoubleClickTracker(uint maxIntervalMs, int maxDistance = 4)
    {
        _maxIntervalMs = maxIntervalMs == 0 ? 500 : maxIntervalMs;
        _maxDistance = Math.Max(0, maxDistance);
    }

    /// <param name="time">Event time in milliseconds (wraps around after 49.7 days; the difference still works).</param>
    /// <returns>True when this press completes a double click (the next press starts over).</returns>
    public bool OnButtonDown(int x, int y, uint time)
    {
        if (_hasFirst && unchecked(time - _time) <= _maxIntervalMs && Math.Abs(x - _x) <= _maxDistance && Math.Abs(y - _y) <= _maxDistance)
        {
            _hasFirst = false;
            return true;
        }
        _hasFirst = true;
        _x = x;
        _y = y;
        _time = time;
        return false;
    }

    /// <summary>Another button or a drag in between cancels a pending first click.</summary>
    public void Reset() => _hasFirst = false;
}
