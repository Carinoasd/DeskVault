using DeskVault.Core.Layout;
using DeskVault.Core.Models;

namespace DeskVault.Core.Tests;

/// <summary>
/// Dragging a box or note: the window follows the pointer pixel for pixel (only the magnet holds it), settles on the
/// grid when released, moves only when its position changes, and a plain move never re-orders the z-order.
/// </summary>
public class DragTests
{
    private static readonly PixelRect Work = new(0, 0, 2560, 1400);

    private static MoveGesture Gesture(PixelRect start, double scale = 1.5, params PixelRect[] others) =>
        new(start, (1000, 600), others, (_, _) => Work, scale);

    [Fact]
    public void TheWindowFollowsThePointer_PixelForPixel_AtHighDpi()
    {
        // At 150 % the 8 px grid is 12 px: live grid snapping moved the window in 12 px steps.
        var gesture = Gesture(new PixelRect(400, 300, 360, 40));
        var positions = new List<(int X, int Y)>();
        for (var i = 1; i <= 30; i++)
            if (gesture.MoveTo((1000 + i, 600 + i)) is { } p) positions.Add(p);
        Assert.Equal(Enumerable.Range(1, 30).Select(i => (400 + i, 300 + i)), positions);

        // What live grid snapping did: the same 30 pointer steps gave only a handful of positions, 12 px apart.
        var stepped = Enumerable.Range(1, 30)
            .Select(i => SnapCalculator.SnapMove(new PixelRect(400 + i, 300 + i, 360, 40), Array.Empty<PixelRect>(), Work, gridSnap: true, scale: 1.5))
            .Select(r => (r.X, r.Y)).Distinct().ToList();
        Assert.True(stepped.Count < 10, $"{stepped.Count} distinct grid positions");
        Assert.All(stepped, s => Assert.Equal(0, s.X % 12));
    }

    [Fact]
    public void AFastMouse_MovesTheWindowOnlyWhenThePositionChanges()
    {
        var gesture = Gesture(new PixelRect(400, 300, 360, 40));
        Assert.NotNull(gesture.MoveTo((1005, 600)));
        // A 1000 Hz mouse reports the same position many times between two pixels.
        for (var i = 0; i < 20; i++) Assert.Null(gesture.MoveTo((1005, 600)));
        Assert.Equal((406, 300), gesture.MoveTo((1006, 600)));
        // Back at the start position counts as a change.
        Assert.Equal((400, 300), gesture.MoveTo((1000, 600)));
    }

    [Fact]
    public void TheMagnet_StillHoldsTheWindow_AtEdgesAndNeighbours()
    {
        var neighbour = new PixelRect(1000, 300, 300, 300);
        var gesture = Gesture(new PixelRect(600, 300, 360, 40), 1.5, neighbour);
        // The right edge comes within 18 px (12 × 1.5) of the neighbour's left edge: it sticks to it.
        Assert.Equal((640, 300), gesture.MoveTo((1030, 600)));
        // Moving on inside the magnet range keeps it there: no move at all.
        Assert.Null(gesture.MoveTo((1035, 600)));
        // Out of range it follows the pointer again.
        Assert.Equal((570, 300), gesture.MoveTo((970, 600)));

        var edge = Gesture(new PixelRect(30, 300, 360, 40));
        Assert.Equal((0, 300), edge.MoveTo((985, 600)));
    }

    [Fact]
    public void Releasing_SettlesOnTheGrid_OnlyWhenGridSnapIsOn()
    {
        var gesture = Gesture(new PixelRect(400, 300, 360, 40));
        Assert.Equal((407, 305), gesture.MoveTo((1007, 605)));
        // The 12 px grid at 150 %: 407 → 408, 305 → 300.
        Assert.Equal((408, 300), gesture.Release(gridSnap: true));
        Assert.Equal((407, 305), gesture.Release(gridSnap: false));

        // Near an edge the magnet still wins over the grid.
        var edge = Gesture(new PixelRect(30, 300, 360, 40));
        edge.MoveTo((985, 600));
        Assert.Equal((0, 300), edge.Release(gridSnap: true));

        // A plain click (no movement) does not move the window.
        var click = Gesture(new PixelRect(403, 297, 360, 40));
        Assert.False(click.HasMoved);
        Assert.Null(click.Release(gridSnap: true));
    }

    // ------------------------------------------------------------------ resizing from an edge or a corner

    /// <summary>A 360 × 400 box at 150 % (grid 12 px, magnet 18 px, minimum 270 × 180 px), the pointer starting at (1000, 600).</summary>
    private static ResizeGesture Resize(bool left, bool top, bool right, bool bottom, PixelRect? start = null, params PixelRect[] others) =>
        new(start ?? new PixelRect(400, 300, 360, 400), (1000, 600), left, top, right, bottom, others, (_, _) => Work, 1.5, 180, 120);

    [Fact]
    public void ResizingFollowsThePointer_PixelForPixel_AtHighDpi()
    {
        var gesture = Resize(left: false, top: false, right: true, bottom: false);
        var widths = new List<double>();
        for (var i = 1; i <= 30; i++)
            if (gesture.ResizeTo((1000 + i, 600)) is { } r) widths.Add(r.Width);
        Assert.Equal(Enumerable.Range(361, 30).Select(w => (double)w), widths);

        // What live grid snapping did: the right edge only landed on 12 px steps.
        var stepped = Enumerable.Range(1, 30)
            .Select(i => SnapCalculator.SnapEdges(new PixelRect(400, 300, 360 + i, 400), false, false, true, false, Array.Empty<PixelRect>(), Work,
                gridSnap: true, scale: 1.5, minWidth: 180, minHeight: 120).Right)
            .Distinct().ToList();
        Assert.True(stepped.Count < 5, $"{stepped.Count} distinct grid positions");
        Assert.All(stepped, right => Assert.Equal(0, right % 12));

        // Both edges of a corner move together, and a fast mouse repeating a position resizes nothing.
        var corner = Resize(left: false, top: false, right: true, bottom: true);
        Assert.Equal(new PixelRect(400, 300, 363, 404), corner.ResizeTo((1003, 604)));
        for (var i = 0; i < 20; i++) Assert.Null(corner.ResizeTo((1003, 604)));
    }

    [Fact]
    public void ResizingKeepsTheMagnet_AndTheMinimumSize()
    {
        var neighbour = new PixelRect(800, 200, 300, 600);
        var gesture = Resize(false, false, true, false, null, neighbour);
        Assert.Equal(370, gesture.ResizeTo((1010, 600))?.Width);
        // Within 18 px of the neighbour's left edge (800) the right edge sticks to it...
        Assert.Equal(new PixelRect(400, 300, 400, 400), gesture.ResizeTo((1025, 600)));
        // ...and stays there without another resize.
        Assert.Null(gesture.ResizeTo((1030, 600)));

        // The left edge dragged past the minimum width stops 270 px (180 × 1.5) from the right edge.
        var shrink = Resize(left: true, top: false, right: false, bottom: false);
        Assert.Equal(new PixelRect(490, 300, 270, 400), shrink.ResizeTo((1200, 600)));
        Assert.Null(shrink.ResizeTo((1150, 600)));
    }

    [Fact]
    public void ReleasingAResize_SettlesTheMovedEdgesOnTheGrid()
    {
        var right = Resize(false, false, true, false);
        Assert.Equal(367, right.ResizeTo((1007, 600))?.Width);
        // Right edge 767 → 768 on the 12 px grid; the other edges stay.
        Assert.Equal(new PixelRect(400, 300, 368, 400), right.Release(gridSnap: true));
        Assert.Equal(new PixelRect(400, 300, 367, 400), right.Release(gridSnap: false));

        // A top-left corner: 393 → 396 and 295 → 300, the right and bottom edges unchanged.
        var corner = Resize(left: true, top: true, right: false, bottom: false);
        Assert.Equal(new PixelRect(393, 295, 367, 405), corner.ResizeTo((993, 595)));
        Assert.Equal(new PixelRect(396, 300, 364, 400), corner.Release(gridSnap: true));

        // Near the screen edge the magnet still wins over the grid.
        var edge = Resize(false, false, true, false, new PixelRect(2180, 300, 360, 400));
        Assert.Equal(2560, edge.ResizeTo((1005, 600))?.Right);
        Assert.Equal(2560, edge.Release(gridSnap: true)?.Right);

        // A plain click on a border changes nothing.
        var click = Resize(true, true, true, true);
        Assert.False(click.HasMoved);
        Assert.Null(click.Release(gridSnap: true));
    }

    [Theory]
    // A plain move or resize: SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE (or without NOSIZE), no insert-after.
    [InlineData(0x0001u | 0x0004u | 0x0010u, 0L, false)]
    [InlineData(0x0004u | 0x0010u, 0L, false)]
    // SWP_NOZORDER wins even with a stale insert-after handle.
    [InlineData(0x0004u, -1L, false)]
    // Real z-order changes: activation / HWND_TOP, HWND_TOPMOST, HWND_NOTOPMOST, after another window.
    [InlineData(0x0010u, 0L, true)]
    [InlineData(0u, -1L, true)]
    [InlineData(0u, -2L, true)]
    [InlineData(0u, 123456L, true)]
    // Already asking for the bottom: left alone.
    [InlineData(0u, 1L, false)]
    public void OnlyRealZOrderChanges_AreSentToTheBottom(uint flags, long insertAfter, bool pin) =>
        Assert.Equal(pin, DesktopZOrder.ShouldPinToBottom(flags, new IntPtr(insertAfter)));
}
