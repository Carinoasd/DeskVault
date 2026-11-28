using System.Globalization;
using DeskVault.Core.Models;

namespace DeskVault.Core.Layout;

/// <summary>8 px grid + edge magnet snapping for box/note windows (physical pixels).</summary>
public static class SnapCalculator
{
    public const double DefaultGrid = 8;
    public const double DefaultMagnet = 12;

    public static PixelRect SnapMove(PixelRect proposed, IEnumerable<PixelRect> others, PixelRect workArea,
        bool gridSnap = true, double scale = 1, double grid = DefaultGrid, double magnet = DefaultMagnet)
    {
        var g = grid * scale;
        var m = magnet * scale;
        var xs = new List<double> { workArea.Left, workArea.Right };
        var ys = new List<double> { workArea.Top, workArea.Bottom };
        var otherList = others.ToList();
        foreach (var o in otherList)
        {
            xs.Add(o.Left); xs.Add(o.Right);
            ys.Add(o.Top); ys.Add(o.Bottom);
        }

        var x = proposed.X;
        var y = proposed.Y;
        var snappedX = TrySnapEdge(proposed.Left, proposed.Right, xs, m, out var dx);
        var snappedY = TrySnapEdge(proposed.Top, proposed.Bottom, ys, m, out var dy);
        if (snappedX) x += dx;
        else if (gridSnap && g > 0) x = workArea.Left + Math.Round((x - workArea.Left) / g) * g;
        if (snappedY) y += dy;
        else if (gridSnap && g > 0) y = workArea.Top + Math.Round((y - workArea.Top) / g) * g;
        return proposed with { X = x, Y = y };
    }

    public static PixelRect SnapResize(PixelRect proposed, IEnumerable<PixelRect> others, PixelRect workArea,
        bool gridSnap = true, double scale = 1, double minWidth = 160, double minHeight = 32,
        double grid = DefaultGrid, double magnet = DefaultMagnet)
    {
        var g = grid * scale;
        var m = magnet * scale;
        var right = proposed.Right;
        var bottom = proposed.Bottom;
        var xs = new List<double> { workArea.Right };
        var ys = new List<double> { workArea.Bottom };
        foreach (var o in others)
        {
            xs.Add(o.Left); xs.Add(o.Right);
            ys.Add(o.Top); ys.Add(o.Bottom);
        }
        var nx = xs.OrderBy(v => Math.Abs(v - right)).First();
        var ny = ys.OrderBy(v => Math.Abs(v - bottom)).First();
        if (Math.Abs(nx - right) <= m) right = nx;
        else if (gridSnap && g > 0) right = proposed.Left + Math.Round(proposed.Width / g) * g;
        if (Math.Abs(ny - bottom) <= m) bottom = ny;
        else if (gridSnap && g > 0) bottom = proposed.Top + Math.Round(proposed.Height / g) * g;
        var w = Math.Max(minWidth * scale, right - proposed.Left);
        var h = Math.Max(minHeight * scale, bottom - proposed.Top);
        return proposed with { Width = w, Height = h };
    }

    /// <summary>Resize from any edge/corner: each moving edge snaps to neighbours/work area, else to the grid.</summary>
    public static PixelRect SnapEdges(PixelRect proposed, bool left, bool top, bool right, bool bottom,
        IEnumerable<PixelRect> others, PixelRect workArea, bool gridSnap = true, double scale = 1,
        double minWidth = 160, double minHeight = 32, double grid = DefaultGrid, double magnet = DefaultMagnet)
    {
        var g = grid * scale;
        var m = magnet * scale;
        var list = others.ToList();
        var xs = new List<double> { workArea.Left, workArea.Right };
        var ys = new List<double> { workArea.Top, workArea.Bottom };
        foreach (var o in list)
        {
            xs.Add(o.Left); xs.Add(o.Right);
            ys.Add(o.Top); ys.Add(o.Bottom);
        }
        double Snap(double v, List<double> targets, double origin)
        {
            var nearest = targets.OrderBy(t => Math.Abs(t - v)).First();
            if (Math.Abs(nearest - v) <= m) return nearest;
            return gridSnap && g > 0 ? origin + Math.Round((v - origin) / g) * g : v;
        }
        var l = proposed.Left;
        var t = proposed.Top;
        var r = proposed.Right;
        var b = proposed.Bottom;
        if (left) l = Snap(l, xs, workArea.Left);
        if (right) r = Snap(r, xs, workArea.Left);
        if (top) t = Snap(t, ys, workArea.Top);
        if (bottom) b = Snap(b, ys, workArea.Top);
        var minW = minWidth * scale;
        var minH = minHeight * scale;
        if (r - l < minW)
        {
            if (left && !right) l = r - minW;
            else r = l + minW;
        }
        if (b - t < minH)
        {
            if (top && !bottom) t = b - minH;
            else b = t + minH;
        }
        return new PixelRect(l, t, r - l, b - t);
    }

    private static bool TrySnapEdge(double start, double end, IEnumerable<double> targets, double magnet, out double delta)
    {
        delta = 0;
        var best = double.MaxValue;
        foreach (var t in targets)
        {
            var d1 = t - start;
            var d2 = t - end;
            if (Math.Abs(d1) < Math.Abs(best)) best = d1;
            if (Math.Abs(d2) < Math.Abs(best)) best = d2;
        }
        if (Math.Abs(best) <= magnet)
        {
            delta = best;
            return true;
        }
        return false;
    }
}

/// <summary>Keeps windows reachable when monitors are unplugged or resolutions change.</summary>
public static class ScreenClamp
{
    public static PixelRect Clamp(PixelRect rect, IReadOnlyList<MonitorDescriptor> monitors)
    {
        if (monitors.Count == 0) return rect;
        var best = monitors.OrderByDescending(m => rect.Intersect(m.WorkArea).Area).First();
        var visible = rect.Intersect(best.WorkArea).Area;
        var target = visible > 0 ? best : monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
        return FitInto(rect, target.WorkArea);
    }

    public static PixelRect FitInto(PixelRect rect, PixelRect area)
    {
        var w = Math.Min(rect.Width, area.Width);
        var h = Math.Min(rect.Height, area.Height);
        var x = Math.Clamp(rect.X, area.Left, area.Right - w);
        var y = Math.Clamp(rect.Y, area.Top, area.Bottom - h);
        return new PixelRect(x, y, w, h);
    }

    public static bool IsFullyInside(PixelRect rect, IReadOnlyList<MonitorDescriptor> monitors) =>
        monitors.Any(m => Math.Abs(rect.Intersect(m.WorkArea).Area - rect.Area) < 0.5);

    /// <summary>Stable signature of the monitor arrangement, used to pick layout snapshots.</summary>
    public static string Signature(IEnumerable<MonitorDescriptor> monitors) =>
        string.Join("|", monitors
            .OrderBy(m => m.Bounds.X).ThenBy(m => m.Bounds.Y)
            .Select(m => string.Create(CultureInfo.InvariantCulture,
                $"{m.Bounds.X:0},{m.Bounds.Y:0},{m.Bounds.Width:0}x{m.Bounds.Height:0}@{m.DpiScale * 100:0}{(m.IsPrimary ? "P" : "")}")));
}

/// <summary>Geometry for the visual shelf layout styles.</summary>
public static class LayoutStyleGeometry
{
    public const double Margin = 16;

    /// <param name="count">Number of boxes to place.</param>
    /// <param name="workArea">Primary monitor work area (physical pixels).</param>
    /// <param name="scale">DPI scale of that monitor.</param>
    public static IReadOnlyList<(PixelRect Bounds, bool Collapsed, bool AutoCollapse)> Compute(
        ShelfLayoutStyle style, int count, PixelRect workArea, double scale = 1)
    {
        var result = new List<(PixelRect, bool, bool)>();
        if (count <= 0) return result;
        var m = Margin * scale;
        switch (style)
        {
            case ShelfLayoutStyle.LeftTabbed:
            {
                // Upper bound only: the app shrinks it to the content once the box is measured (BoxFit).
                var h = Math.Floor(workArea.Height * BoxFit.MaxWorkAreaShare);
                result.Add((new PixelRect(workArea.Left + m, workArea.Top + m, 360 * scale, h), false, false));
                for (var i = 1; i < count; i++)
                    result.Add((new PixelRect(workArea.Left + m + 376 * scale, workArea.Top + m + (i - 1) * 48 * scale, 320 * scale, 360 * scale), false, false));
                break;
            }
            case ShelfLayoutStyle.TwoColumn:
            {
                var w = 320 * scale;
                var rows = (int)Math.Ceiling(count / 2.0);
                var h = Math.Max(200 * scale, (workArea.Height - m * (rows + 1)) / rows);
                h = Math.Min(h, 420 * scale);
                for (var i = 0; i < count; i++)
                {
                    var col = i % 2;
                    var row = i / 2;
                    result.Add((new PixelRect(workArea.Left + m + col * (w + m), workArea.Top + m + row * (h + m), w, h), false, false));
                }
                break;
            }
            case ShelfLayoutStyle.SlimStrip:
            {
                var w = 300 * scale;
                var h = 380 * scale;
                var perRow = Math.Max(1, (int)((workArea.Width - m) / (w + m)));
                for (var i = 0; i < count; i++)
                {
                    var col = i % perRow;
                    var row = i / perRow;
                    result.Add((new PixelRect(workArea.Left + m + col * (w + m), workArea.Top + m + row * (40 * scale + m), w, h), true, true));
                }
                break;
            }
            case ShelfLayoutStyle.Symmetric:
            {
                var w = 320 * scale;
                var leftCount = (count + 1) / 2;
                var rightCount = count - leftCount;
                Stack(leftCount, workArea.Left + m);
                Stack(rightCount, workArea.Right - m - w);
                void Stack(int n, double x)
                {
                    if (n == 0) return;
                    var h = Math.Min(460 * scale, (workArea.Height - m * (n + 1)) / n);
                    for (var i = 0; i < n; i++)
                        result.Add((new PixelRect(x, workArea.Top + m + i * (h + m), w, h), false, false));
                }
                break;
            }
            case ShelfLayoutStyle.Free:
            default:
            {
                for (var i = 0; i < count; i++)
                    result.Add((new PixelRect(workArea.Left + m + i * 40 * scale, workArea.Top + m + i * 40 * scale, 340 * scale, 400 * scale), false, false));
                break;
            }
        }
        return result;
    }
}
