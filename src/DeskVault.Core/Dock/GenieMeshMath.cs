using DeskVault.Core.Models;

namespace DeskVault.Core.Dock;

/// <summary>
/// The genie minimise curve: a window drawn as a grid of (<see cref="Rows"/>+1) × (<see cref="Columns"/>+1) vertices
/// that first narrows into a funnel towards the dock (phase 1, progress 0 → 0.5) and then slides down that funnel into
/// the target point (phase 2, 0.25 → 1; the side nearest the dock leads, the far side follows, so the window is drawn
/// out and poured through the funnel's neck). Progress 0 is the window as it is; 1 is the window gone into the dock; a
/// restore simply runs the progress backwards. Pure arithmetic on caller-owned spans: no allocation per frame.
/// </summary>
public static class GenieMeshMath
{
    /// <summary>Horizontal subdivisions (across the dock direction).</summary>
    public const int Columns = 12;

    /// <summary>Vertical subdivisions (along the dock direction).</summary>
    public const int Rows = 16;

    /// <summary>Vertices of the default grid.</summary>
    public const int VertexCount = (Rows + 1) * (Columns + 1);

    /// <summary>How wide the funnel's neck is at the dock, in DIP.</summary>
    public const double NeckWidth = 36;

    /// <summary>Smoothstep easing (0 and 1 slopes are zero: no visible jolt at the start or the end).</summary>
    public static double Ease(double x)
    {
        x = Math.Clamp(double.IsFinite(x) ? x : 0, 0, 1);
        return x * x * (3 - 2 * x);
    }

    /// <summary>Phase 1 (the funnel forming): 0 → 1 while the progress goes 0 → 0.5.</summary>
    public static double FunnelProgress(double t) => Ease(t / 0.5);

    /// <summary>How much later the far side of the window starts sliding than the side nearest the dock.</summary>
    public const double Lag = 0.3;

    /// <summary>
    /// Phase 2 (sliding into the dock) for the row at <paramref name="v"/> (0 = the side away from the dock, 1 = the
    /// side nearest it): the nearest side slides while the progress goes 0.25 → 0.7, the far side 0.55 → 1, so the
    /// window is drawn out into the funnel and poured through it rather than moved as one piece.
    /// </summary>
    public static double SlideProgress(double t, double v = 1) =>
        Ease((t - 0.25 - (1 - Math.Clamp(double.IsFinite(v) ? v : 1, 0, 1)) * Lag) / (0.75 - Lag));

    /// <summary>
    /// Writes the vertex positions for progress <paramref name="t"/> into <paramref name="xs"/> / <paramref name="ys"/>
    /// (row by row from the side away from the dock, column by column), each at least (rows+1)×(cols+1) long.
    /// <paramref name="source"/> is the window and <paramref name="targetX"/>/<paramref name="targetY"/> the dock
    /// slot it goes into, in one coordinate space (DIP). Degenerate input (an empty window, a target inside the
    /// window, NaN) never produces NaN: such a window simply shrinks onto the target.
    /// </summary>
    public static void Compute(PixelRect source, double targetX, double targetY, DockEdge edge, double t, Span<double> xs, Span<double> ys,
        int rows = Rows, int columns = Columns)
    {
        rows = Math.Max(1, rows);
        columns = Math.Max(1, columns);
        var count = (rows + 1) * (columns + 1);
        if (xs.Length < count || ys.Length < count) throw new ArgumentException("The vertex spans are too short for the grid.");
        if (!double.IsFinite(t)) t = 0;
        t = Math.Clamp(t, 0, 1);
        if (!double.IsFinite(targetX)) targetX = source.X + source.Width / 2;
        if (!double.IsFinite(targetY)) targetY = source.Y + source.Height / 2;
        var w = double.IsFinite(source.Width) ? Math.Max(0, source.Width) : 0;
        var h = double.IsFinite(source.Height) ? Math.Max(0, source.Height) : 0;
        var sx = double.IsFinite(source.X) ? source.X : targetX;
        var sy = double.IsFinite(source.Y) ? source.Y : targetY;

        // A local frame where the dock lies in the +along direction: along = towards the dock, cross = sideways.
        // Bottom: along = y, cross = x. Left dock: along = -x, cross = y. Right dock: along = x, cross = y.
        double nearAlong, farAlong, crossStart, crossLength, targetAlong, targetCross;
        switch (edge)
        {
            case DockEdge.Left:
                farAlong = -(sx + w);
                nearAlong = -sx;
                crossStart = sy;
                crossLength = h;
                targetAlong = -targetX;
                targetCross = targetY;
                break;
            case DockEdge.Right:
                farAlong = sx;
                nearAlong = sx + w;
                crossStart = sy;
                crossLength = h;
                targetAlong = targetX;
                targetCross = targetY;
                break;
            default:
                farAlong = sy;
                nearAlong = sy + h;
                crossStart = sx;
                crossLength = w;
                targetAlong = targetY;
                targetCross = targetX;
                break;
        }
        // The funnel runs from the far side of the window to the target; a target "behind" the window still works.
        var span = targetAlong - farAlong;
        if (Math.Abs(span) < 1) span = span < 0 ? -1 : 1;
        var funnel = FunnelProgress(t);
        var crossCentre = crossStart + crossLength / 2;
        var neck = Math.Min(NeckWidth, crossLength);

        for (var r = 0; r <= rows; r++)
        {
            var v = (double)r / rows;
            // Where this row starts (the window) and where it ends (the target); the slide moves it along, the rows
            // nearest the dock first.
            var slide = SlideProgress(t, v);
            var rowStart = farAlong + v * (nearAlong - farAlong);
            var along = rowStart + (targetAlong - rowStart) * slide;
            // How far down the funnel this row is (0 at the far side, 1 at the dock), and how much the funnel has formed.
            var depth = Math.Clamp((along - farAlong) / span, 0, 1);
            var pinch = Ease(depth) * funnel;
            // At the very end everything shrinks to nothing (the window is in the dock).
            var shrink = 1 - Ease((t - 0.85) / 0.15);
            var halfWidth = ((crossLength / 2) * (1 - pinch) + (neck / 2) * pinch) * (slide > 0 ? Math.Max(shrink, 0) : 1);
            var centre = crossCentre + (targetCross - crossCentre) * pinch;
            for (var c = 0; c <= columns; c++)
            {
                var u = (double)c / columns;
                var cross = centre + (u - 0.5) * 2 * halfWidth;
                var i = r * (columns + 1) + c;
                switch (edge)
                {
                    case DockEdge.Left:
                        xs[i] = -along;
                        ys[i] = cross;
                        break;
                    case DockEdge.Right:
                        xs[i] = along;
                        ys[i] = cross;
                        break;
                    default:
                        xs[i] = cross;
                        ys[i] = along;
                        break;
                }
            }
        }
    }

    /// <summary>Opacity of the moving picture: fully visible until the last stretch, then fading out at the dock.</summary>
    public static double Opacity(double t) => 1 - Ease((Math.Clamp(double.IsFinite(t) ? t : 0, 0, 1) - 0.8) / 0.2);

    /// <summary>
    /// The plainer "scale" effect in the same grid: the window keeps its shape and shrinks into the dock slot while
    /// sliding there (progress 0 = the window, 1 = a point at the target). Rows run from the top of the picture, columns
    /// from its left, whatever the dock edge.
    /// </summary>
    public static void ComputeScale(PixelRect source, double targetX, double targetY, double t, Span<double> xs, Span<double> ys,
        int rows = Rows, int columns = Columns)
    {
        rows = Math.Max(1, rows);
        columns = Math.Max(1, columns);
        var count = (rows + 1) * (columns + 1);
        if (xs.Length < count || ys.Length < count) throw new ArgumentException("The vertex spans are too short for the grid.");
        if (!double.IsFinite(t)) t = 0;
        var e = Ease(t);
        var w = double.IsFinite(source.Width) ? Math.Max(0, source.Width) : 0;
        var h = double.IsFinite(source.Height) ? Math.Max(0, source.Height) : 0;
        if (!double.IsFinite(targetX)) targetX = double.IsFinite(source.X) ? source.X + w / 2 : 0;
        if (!double.IsFinite(targetY)) targetY = double.IsFinite(source.Y) ? source.Y + h / 2 : 0;
        var cx = double.IsFinite(source.X) ? source.X + w / 2 : targetX;
        var cy = double.IsFinite(source.Y) ? source.Y + h / 2 : targetY;
        cx += (targetX - cx) * e;
        cy += (targetY - cy) * e;
        w *= 1 - e;
        h *= 1 - e;
        for (var r = 0; r <= rows; r++)
        {
            var y = cy - h / 2 + h * r / rows;
            for (var c = 0; c <= columns; c++)
            {
                var i = r * (columns + 1) + c;
                xs[i] = cx - w / 2 + w * c / columns;
                ys[i] = y;
            }
        }
    }

    /// <summary>
    /// Where vertex (<paramref name="row"/>, <paramref name="column"/>) of <see cref="Compute"/> takes its colour from
    /// the window's picture (0–1 from its left / top). The rows start on the side away from the dock: the top for a
    /// bottom dock, the right side for a left dock, the left side for a right dock.
    /// </summary>
    public static (double U, double V) TextureAt(int row, int column, DockEdge edge, int rows = Rows, int columns = Columns)
    {
        var along = (double)row / Math.Max(1, rows);
        var across = (double)column / Math.Max(1, columns);
        return edge switch
        {
            DockEdge.Left => (1 - along, across),
            DockEdge.Right => (along, across),
            _ => (across, along),
        };
    }
}
