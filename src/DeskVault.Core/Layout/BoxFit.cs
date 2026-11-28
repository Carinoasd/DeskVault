using DeskVault.Core.Models;

namespace DeskVault.Core.Layout;

/// <summary>Sizes new shelf boxes to their content instead of a fixed screen-high column.</summary>
public static class BoxFit
{
    public const double MinHeightDip = 140;
    public const double MaxWorkAreaShare = 0.65;

    /// <summary>Clamps a measured content height (physical px) between the minimum and 65 % of the work area.</summary>
    public static double ClampHeight(double contentPx, double workAreaHeightPx, double scale)
    {
        var min = Math.Round(MinHeightDip * scale);
        var max = Math.Max(min, Math.Floor(workAreaHeightPx * MaxWorkAreaShare));
        return Math.Clamp(Math.Ceiling(contentPx), min, max);
    }

    /// <summary>
    /// Re-stacks boxes that share a column (same left edge) top to bottom with <paramref name="gap"/> between
    /// them, so fitted heights leave no holes. The first box of each column keeps its top; a column that would
    /// run past the work area is shrunk proportionally (never below <paramref name="minHeight"/>).
    /// </summary>
    public static IReadOnlyList<PixelRect> Restack(IReadOnlyList<PixelRect> boxes, PixelRect workArea, double gap, double minHeight)
    {
        var result = boxes.ToArray();
        var byLeft = Enumerable.Range(0, boxes.Count).OrderBy(i => boxes[i].X).ToList();
        var columns = new List<List<int>>();
        foreach (var i in byLeft)
        {
            if (columns.Count == 0 || Math.Abs(boxes[columns[^1][0]].X - boxes[i].X) > 4) columns.Add(new List<int>());
            columns[^1].Add(i);
        }

        foreach (var column in columns)
        {
            var order = column.OrderBy(i => boxes[i].Y).ToList();
            var top = boxes[order[0]].Y;
            var available = workArea.Bottom - top - gap * (order.Count - 1);
            var total = order.Sum(i => boxes[i].Height);
            var factor = total > available && available > 0 ? available / total : 1;
            var y = top;
            foreach (var i in order)
            {
                var h = Math.Max(minHeight, Math.Floor(boxes[i].Height * factor));
                result[i] = boxes[i] with { Y = y, Height = h };
                y += h + gap;
            }
        }
        return result;
    }
}
