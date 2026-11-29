using DeskVault.Core.Models;

namespace DeskVault.Core.Dock;

/// <summary>One icon of a fan: its centre (DIP, screen coordinates) and the tilt that follows the arc.</summary>
public readonly record struct FanSlot(double X, double Y, double AngleDeg);

/// <summary>
/// A laid-out fan: the entries from the dock outwards, the "open the folder" button at the far end, which way the arc
/// bends (+1 towards larger coordinates, -1 the other way), on which side of the icons the name capsules sit, the
/// spacing used and the bounds of everything (icons and capsules). <see cref="Fits"/> is false when even the tightest
/// spacing does not fit the work area: the caller shows the grid instead.
/// </summary>
public sealed record FanLayout(IReadOnlyList<FanSlot> Items, FanSlot Button, int BendSign, bool LabelsBefore, double Spacing, PixelRect Bounds, bool Fits);

/// <summary>
/// The arc of a fan stack (macOS style): entries rise from the dock icon one above the other along a gentle parabola,
/// each tilted a little more (0° to ±10°), and the arc bends away from the nearer screen edge so the icons and their
/// name capsules always stay inside the work area. Pure arithmetic, all in DIP.
/// </summary>
public static class DockFanLayout
{
    /// <summary>Entries an arc shows; more go to the grid (in Auto).</summary>
    public const int MaxItems = 8;
    public const double IconSize = 48;
    public const double DefaultSpacing = 58;
    public const double MinSpacing = 44;
    public const double MaxAngleDeg = 10;
    /// <summary>From the top of the dock icon to the centre of the first entry.</summary>
    public const double FirstOffset = 44;
    /// <summary>Between an icon and its name capsule.</summary>
    public const double LabelGap = 10;

    /// <summary>
    /// Whether a stack of <paramref name="count"/> entries opens as an arc: Fan always (bottom dock), Grid never, Auto
    /// for up to <see cref="MaxItems"/> entries. Docks on the left or right always use the grid.
    /// </summary>
    public static bool UseFan(DockStackStyle style, int count, DockEdge edge)
    {
        if (edge != DockEdge.Bottom) return false;
        return style switch
        {
            DockStackStyle.Fan => true,
            DockStackStyle.Grid => false,
            _ => count <= MaxItems,
        };
    }

    /// <summary>
    /// Lays out <paramref name="count"/> entries (at most <see cref="MaxItems"/>) from <paramref name="anchor"/>: the
    /// middle of the dock icon's inner edge (its top for a bottom dock). <paramref name="labelWidth"/> is the widest
    /// name capsule; <paramref name="work"/> the monitor's work area, all in DIP.
    /// </summary>
    public static FanLayout Layout(int count, double anchorX, double anchorY, DockEdge edge, PixelRect work, double labelWidth)
    {
        count = Math.Clamp(count, 0, MaxItems);
        var slots = count + 1; // the entries and the button above them
        // Room outwards from the dock (up for a bottom dock, inwards for a side dock).
        var room = edge switch
        {
            DockEdge.Left => work.Right - anchorX,
            DockEdge.Right => anchorX - work.Left,
            _ => anchorY - work.Top,
        } - FirstOffset - IconSize;
        var spacing = DefaultSpacing;
        if (slots > 1 && room < spacing * (slots - 1)) spacing = Math.Max(MinSpacing, room / (slots - 1));
        var fits = room >= spacing * (slots - 1) - 0.5;

        // The arc's sideways reach grows with the square of the distance (a gentle parabola).
        var reach = spacing * 0.42 * Math.Max(1, slots) / 3.0;
        double Cross(int i) => reach * Math.Pow((i + 1.0) / slots, 2);
        double Angle(int i) => MaxAngleDeg * (i + 1.0) / slots;

        // The name capsules are the wide part: they go to the roomier side of the dock icon, and the arc bends the
        // other way (as on macOS: capsules on the left, arc to the right), so everything stays in the work area.
        var (crossAnchor, crossMin, crossMax) = edge == DockEdge.Bottom ? (anchorX, work.Left, work.Right) : (anchorY, work.Top, work.Bottom);
        var half = IconSize / 2;
        var labelsBefore = crossAnchor - crossMin >= crossMax - crossAnchor;
        var bendSign = labelsBefore ? 1 : -1;
        double Low(int sign, bool before) => crossAnchor + Math.Min(0, sign * reach) - half - (before ? LabelGap + labelWidth : 0);
        double High(int sign, bool before) => crossAnchor + Math.Max(0, sign * reach) + half + (before ? 0 : LabelGap + labelWidth);
        if (Low(bendSign, labelsBefore) < crossMin || High(bendSign, labelsBefore) > crossMax)
        {
            // The other way round fits better: flip both.
            var otherFits = Low(-bendSign, !labelsBefore) >= crossMin && High(-bendSign, !labelsBefore) <= crossMax;
            if (otherFits)
            {
                bendSign = -bendSign;
                labelsBefore = !labelsBefore;
            }
        }
        // Still too wide (a narrow screen): slide the whole fan back inside.
        var shift = 0.0;
        var low = Low(bendSign, labelsBefore);
        var high = High(bendSign, labelsBefore);
        if (high > crossMax) shift = crossMax - high;
        if (low + shift < crossMin) shift = crossMin - low;

        FanSlot Slot(int i)
        {
            var along = FirstOffset + half + i * spacing;
            var cross = crossAnchor + shift + bendSign * Cross(i);
            var angle = bendSign * Angle(i);
            return edge switch
            {
                DockEdge.Left => new FanSlot(anchorX + along, cross, angle),
                DockEdge.Right => new FanSlot(anchorX - along, cross, angle),
                _ => new FanSlot(cross, anchorY - along, angle),
            };
        }

        var items = new List<FanSlot>(count);
        for (var i = 0; i < count; i++) items.Add(Slot(i));
        var button = Slot(count);

        // Bounds of icons and capsules.
        var all = items.Append(button).ToList();
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var s in all)
        {
            var left = s.X - half;
            var right = s.X + half;
            var top = s.Y - half;
            var bottom = s.Y + half;
            if (edge == DockEdge.Bottom)
            {
                if (labelsBefore) left -= LabelGap + labelWidth;
                else right += LabelGap + labelWidth;
            }
            else
            {
                if (labelsBefore) top -= LabelGap + 28;
                else bottom += LabelGap + 28;
            }
            minX = Math.Min(minX, left);
            minY = Math.Min(minY, top);
            maxX = Math.Max(maxX, right);
            maxY = Math.Max(maxY, bottom);
        }
        return new FanLayout(items, button, bendSign, labelsBefore, spacing, new PixelRect(minX, minY, maxX - minX, maxY - minY), fits);
    }
}
