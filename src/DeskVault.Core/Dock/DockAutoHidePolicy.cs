using DeskVault.Core.Models;

namespace DeskVault.Core.Dock;

/// <summary>A window the smart auto-hide looks at (physical pixels).</summary>
public readonly record struct DockWindowState(PixelRect Bounds, bool IsMinimized, bool IsMaximized);

/// <summary>What the dock needs to know to decide whether it stays on screen.</summary>
/// <param name="Quiet">Full-screen quiet (game, video, presentation) or quiet turned on by hand.</param>
/// <param name="Engaged">The pointer is on the dock, its preview or stack, a menu is open or a drag is in progress.</param>
/// <param name="Revealed">The pointer rested on the edge strip and the dock slid out (until the pointer leaves).</param>
public readonly record struct DockHideInput(DockVisibility Mode, bool Quiet, bool Engaged, bool Revealed);

public static class DockAutoHidePolicy
{
    /// <summary>
    /// Pixels a window may reach into the dock area without counting (invisible resize borders and drop shadows).
    /// </summary>
    public const double OverlapTolerance = 8;

    /// <summary>
    /// Whether the dock should be tucked away. Quiet always wins (a full-screen game never gets the dock or its edge
    /// strip); then anything the user is doing with the dock keeps it; "always show" stays; "auto-hide" waits for the
    /// edge; "smart" hides only while an ordinary window covers its area or is maximised on its monitor.
    /// </summary>
    public static bool ShouldHide(DockHideInput input, PixelRect reservedArea, PixelRect monitor, IEnumerable<DockWindowState> windows)
    {
        if (input.Quiet) return true;
        if (input.Engaged || input.Revealed) return false;
        return input.Mode switch
        {
            DockVisibility.AlwaysShow => false,
            DockVisibility.AutoHide => true,
            _ => windows.Any(w => Covers(w, reservedArea, monitor)),
        };
    }

    /// <summary>A visible window that overlaps the dock area, or a maximised window on the dock's monitor.</summary>
    public static bool Covers(DockWindowState window, PixelRect reservedArea, PixelRect monitor)
    {
        if (window.IsMinimized || window.Bounds.Width <= 0 || window.Bounds.Height <= 0) return false;
        if (window.IsMaximized && Overlaps(window.Bounds, monitor, OverlapTolerance)) return true;
        return Overlaps(window.Bounds, reservedArea, OverlapTolerance);
    }

    private static bool Overlaps(PixelRect a, PixelRect b, double tolerance)
    {
        var shrunk = new PixelRect(a.X + tolerance, a.Y + tolerance, a.Width - 2 * tolerance, a.Height - 2 * tolerance);
        if (shrunk.Width <= 0 || shrunk.Height <= 0) return false;
        var i = shrunk.Intersect(b);
        return i.Width > 0 && i.Height > 0;
    }
}
