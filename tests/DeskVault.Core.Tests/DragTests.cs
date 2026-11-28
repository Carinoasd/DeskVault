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
