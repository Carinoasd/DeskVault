using DeskVault.Core.Models;

namespace DeskVault.Core.Layout;

/// <summary>
/// One resize of a box or note from an edge or a corner (physical pixels). While the mouse is down the moving edges
/// follow the pointer pixel for pixel, held only by the magnet (screen edges, neighbouring windows) and the minimum
/// size; the 8 px grid applies once, where the edges settle when the mouse is released. Pure arithmetic on what was
/// measured when the resize started: a mouse move never queries a monitor or a window.
/// </summary>
public sealed class ResizeGesture
{
    private readonly PixelRect _start;
    private readonly (int X, int Y) _startCursor;
    private readonly bool _left, _top, _right, _bottom;
    private readonly IReadOnlyList<PixelRect> _others;
    private readonly Func<int, int, PixelRect> _workAreaAt;
    private readonly double _scale, _minWidth, _minHeight;
    private (int X, int Y) _lastCursor;
    private PixelRect? _proposed;
    private PixelRect? _lastBounds;

    /// <param name="start">The window's bounds when the resize started.</param>
    /// <param name="startCursor">The pointer position when the resize started.</param>
    /// <param name="left">The left edge moves (likewise <paramref name="top"/>, <paramref name="right"/>, <paramref name="bottom"/>).</param>
    /// <param name="others">The other windows' bounds (magnet edges).</param>
    /// <param name="workAreaAt">Work area of the monitor under a point (from monitors measured at the start).</param>
    /// <param name="scale">DPI scale of the monitor the resize started on.</param>
    /// <param name="minWidth">Minimum width in DIP (multiplied by <paramref name="scale"/>).</param>
    /// <param name="minHeight">Minimum height in DIP (multiplied by <paramref name="scale"/>).</param>
    public ResizeGesture(PixelRect start, (int X, int Y) startCursor, bool left, bool top, bool right, bool bottom,
        IReadOnlyList<PixelRect> others, Func<int, int, PixelRect> workAreaAt, double scale, double minWidth, double minHeight)
    {
        _start = start;
        _startCursor = startCursor;
        _lastCursor = startCursor;
        (_left, _top, _right, _bottom) = (left, top, right, bottom);
        _others = others;
        _workAreaAt = workAreaAt;
        _scale = scale;
        _minWidth = minWidth;
        _minHeight = minHeight;
    }

    /// <summary>True once the pointer has moved during this resize.</summary>
    public bool HasMoved => _proposed != null;

    /// <summary>
    /// The window bounds for the pointer at <paramref name="cursor"/>: the moving edges travel with the pointer, held
    /// only by the magnet and the minimum size. Null when nothing changes (the same pointer position, or the magnet or
    /// the minimum size keeps the edges where they are), so the window is resized only then.
    /// </summary>
    public PixelRect? ResizeTo((int X, int Y) cursor)
    {
        if (cursor == _lastCursor) return null;
        _lastCursor = cursor;
        var dx = cursor.X - _startCursor.X;
        var dy = cursor.Y - _startCursor.Y;
        var l = _start.Left + (_left ? dx : 0);
        var t = _start.Top + (_top ? dy : 0);
        var r = _start.Right + (_right ? dx : 0);
        var b = _start.Bottom + (_bottom ? dy : 0);
        var proposed = new PixelRect(l, t, r - l, b - t);
        _proposed = proposed;
        var bounds = Round(Snap(proposed, cursor, gridSnap: false));
        if (bounds == _lastBounds) return null;
        _lastBounds = bounds;
        return bounds;
    }

    /// <summary>
    /// Where the edges settle when the mouse is released: on the grid when <paramref name="gridSnap"/> is on (the
    /// magnet still wins near an edge), otherwise where they are. Null when the pointer never moved (a plain click).
    /// </summary>
    public PixelRect? Release(bool gridSnap) =>
        _proposed is { } proposed ? Round(Snap(proposed, _lastCursor, gridSnap)) : null;

    private PixelRect Snap(PixelRect proposed, (int X, int Y) cursor, bool gridSnap) =>
        SnapCalculator.SnapEdges(proposed, _left, _top, _right, _bottom, _others, _workAreaAt(cursor.X, cursor.Y), gridSnap, _scale,
            _minWidth, _minHeight);

    private static PixelRect Round(PixelRect r)
    {
        var x = Math.Round(r.Left);
        var y = Math.Round(r.Top);
        return new PixelRect(x, y, Math.Round(r.Right) - x, Math.Round(r.Bottom) - y);
    }
}
