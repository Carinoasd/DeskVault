using DeskVault.Core.Models;

namespace DeskVault.Core.Layout;

/// <summary>
/// One move of a box or note window (physical pixels). While the mouse is down the window follows the pointer pixel
/// for pixel; only the magnet holds it at a screen edge or a neighbouring window. The 8 px grid applies once, where the
/// window settles when the mouse is released. Pure arithmetic on what was measured when the move started (the other
/// windows, the work areas, the DPI scale): a mouse move never queries a monitor or a window.
/// </summary>
public sealed class MoveGesture
{
    private readonly PixelRect _start;
    private readonly (int X, int Y) _startCursor;
    private readonly IReadOnlyList<PixelRect> _others;
    private readonly Func<int, int, PixelRect> _workAreaAt;
    private readonly double _scale;
    private (int X, int Y) _lastCursor;
    private PixelRect? _proposed;
    private (int X, int Y)? _lastPosition;

    /// <param name="start">The window's visible bounds when the move started.</param>
    /// <param name="startCursor">The pointer position when the move started.</param>
    /// <param name="others">The other windows' bounds (magnet edges).</param>
    /// <param name="workAreaAt">Work area of the monitor under a point (from monitors measured at the start).</param>
    /// <param name="scale">DPI scale of the monitor the move started on.</param>
    public MoveGesture(PixelRect start, (int X, int Y) startCursor, IReadOnlyList<PixelRect> others, Func<int, int, PixelRect> workAreaAt, double scale)
    {
        _start = start;
        _startCursor = startCursor;
        _lastCursor = startCursor;
        _others = others;
        _workAreaAt = workAreaAt;
        _scale = scale;
    }

    /// <summary>True once the pointer has moved during this gesture.</summary>
    public bool HasMoved => _proposed != null;

    /// <summary>
    /// The window position for the pointer at <paramref name="cursor"/>: the start position plus the pointer's
    /// travel, held only by the magnet. Null when nothing changes (the same pointer position, however many mouse
    /// events a fast mouse sends, or the magnet keeps the window where it is), so the window is moved only then.
    /// </summary>
    public (int X, int Y)? MoveTo((int X, int Y) cursor)
    {
        if (cursor == _lastCursor) return null;
        _lastCursor = cursor;
        var proposed = _start with { X = _start.X + cursor.X - _startCursor.X, Y = _start.Y + cursor.Y - _startCursor.Y };
        _proposed = proposed;
        var position = Round(SnapCalculator.SnapMove(proposed, _others, _workAreaAt(cursor.X, cursor.Y), gridSnap: false, _scale));
        if (position == _lastPosition) return null;
        _lastPosition = position;
        return position;
    }

    /// <summary>
    /// Where the window settles when the mouse is released: on the grid when <paramref name="gridSnap"/> is on (the
    /// magnet still wins near an edge), otherwise where it is. Null when the pointer never moved (a plain click).
    /// </summary>
    public (int X, int Y)? Release(bool gridSnap) =>
        _proposed is { } proposed
            ? Round(SnapCalculator.SnapMove(proposed, _others, _workAreaAt(_lastCursor.X, _lastCursor.Y), gridSnap, _scale))
            : null;

    private static (int X, int Y) Round(PixelRect r) => ((int)Math.Round(r.X), (int)Math.Round(r.Y));
}

/// <summary>
/// Which window position changes keep a desktop-layer window at the bottom of the z-order. A plain move or resize
/// (SWP_NOZORDER) does not touch the z-order and is left alone; only a real z-order change (activation, a click, a
/// program bringing it forward) is rewritten to HWND_BOTTOM, unless it already asks for the bottom.
/// </summary>
public static class DesktopZOrder
{
    public const uint SWP_NOZORDER = 0x0004;
    public static readonly IntPtr HWND_BOTTOM = new(1);

    public static bool ShouldPinToBottom(uint flags, IntPtr insertAfter) =>
        (flags & SWP_NOZORDER) == 0 && insertAfter != HWND_BOTTOM;
}
