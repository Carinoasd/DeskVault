using DeskVault.Core.Models;

namespace DeskVault.Core.Dock;

/// <summary>Where the dock window, its capsule and its edge strip go on a monitor.</summary>
/// <param name="Window">Dock window in physical pixels (transparent headroom included).</param>
/// <param name="Capsule">The capsule at rest in DIP, relative to the window.</param>
/// <param name="Trigger">The 2 px edge strip in physical pixels, as long as the capsule.</param>
/// <param name="HiddenOffset">How far (DIP) the content slides towards the edge to leave the window when hidden.</param>
public readonly record struct DockPlacement(PixelRect Window, PixelRect Capsule, PixelRect Trigger, double HiddenOffset);

public static class DockGeometry
{
    /// <summary>Breathing room between the capsule and the screen edge (DIP).</summary>
    public const double EdgeMargin = 8;

    /// <summary>Transparent room above the capsule for the magnified icons and the name bubble (DIP).</summary>
    public const double Headroom = 135;

    /// <summary>Capsule thickness across the dock for an icon size (icon plus padding and the running dot).</summary>
    public static double CapsuleThickness(double iconSize) => Math.Round(iconSize + 18);

    /// <summary>Whether the main axis of the dock runs horizontally.</summary>
    public static bool IsHorizontal(DockEdge edge) => edge == DockEdge.Bottom;

    /// <summary>
    /// Places a dock with a resting capsule of <paramref name="capsuleLength"/> DIP and a window of
    /// <paramref name="windowLength"/> DIP along the edge (room for the magnified row), centred on the work area.
    /// Lengths are clamped to the work area.
    /// </summary>
    public static DockPlacement Place(DockEdge edge, PixelRect workArea, double scale, double capsuleLength, double windowLength, double thickness,
        double headroom = Headroom, double margin = EdgeMargin)
    {
        if (scale <= 0 || !double.IsFinite(scale)) scale = 1;
        var horizontal = IsHorizontal(edge);
        var available = (horizontal ? workArea.Width : workArea.Height) / scale;
        windowLength = Math.Min(Math.Max(windowLength, capsuleLength), available);
        capsuleLength = Math.Min(capsuleLength, windowLength);
        var cross = margin + thickness + headroom;

        // Window (DIP) relative to the work area.
        var along = (available - windowLength) / 2;
        var capsuleAlong = (windowLength - capsuleLength) / 2;
        PixelRect windowDip, capsule;
        switch (edge)
        {
            case DockEdge.Left:
                windowDip = new PixelRect(0, along, cross, windowLength);
                capsule = new PixelRect(margin, capsuleAlong, thickness, capsuleLength);
                break;
            case DockEdge.Right:
                windowDip = new PixelRect(workArea.Width / scale - cross, along, cross, windowLength);
                capsule = new PixelRect(headroom, capsuleAlong, thickness, capsuleLength);
                break;
            default:
                windowDip = new PixelRect(along, workArea.Height / scale - cross, windowLength, cross);
                capsule = new PixelRect(capsuleAlong, headroom, capsuleLength, thickness);
                break;
        }
        var window = new PixelRect(
            Math.Round(workArea.X + windowDip.X * scale), Math.Round(workArea.Y + windowDip.Y * scale),
            Math.Round(windowDip.Width * scale), Math.Round(windowDip.Height * scale));

        const double strip = 2;
        var trigger = edge switch
        {
            DockEdge.Left => new PixelRect(workArea.Left, window.Y + capsule.Y * scale, strip, capsule.Height * scale),
            DockEdge.Right => new PixelRect(workArea.Right - strip, window.Y + capsule.Y * scale, strip, capsule.Height * scale),
            _ => new PixelRect(window.X + capsule.X * scale, workArea.Bottom - strip, capsule.Width * scale, strip),
        };
        trigger = new PixelRect(Math.Round(trigger.X), Math.Round(trigger.Y), Math.Round(trigger.Width), Math.Round(trigger.Height));
        return new DockPlacement(window, capsule, trigger, margin + thickness + 4);
    }

    /// <summary>
    /// The area a window has to overlap for the smart auto-hide (physical pixels): the capsule at rest and its edge
    /// margin, not the transparent headroom above it.
    /// </summary>
    public static PixelRect ReservedArea(DockPlacement placement, DockEdge edge, double scale)
    {
        var w = placement.Window;
        var c = placement.Capsule;
        return edge switch
        {
            DockEdge.Left => new PixelRect(w.X, w.Y + c.Y * scale, (c.X + c.Width) * scale, c.Height * scale),
            DockEdge.Right => new PixelRect(w.X + c.X * scale, w.Y + c.Y * scale, w.Width - c.X * scale, c.Height * scale),
            _ => new PixelRect(w.X + c.X * scale, w.Y + c.Y * scale, c.Width * scale, w.Height - c.Y * scale),
        };
    }
}
