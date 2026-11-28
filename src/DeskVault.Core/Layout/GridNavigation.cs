using DeskVault.Core.Models;

namespace DeskVault.Core.Layout;

public enum NavDirection { Left, Right, Up, Down, Home, End }

/// <summary>
/// Keyboard navigation and marquee hit-testing over the tiles of a box, laid out in reading order (grid or compact
/// list). Works on the tile bounds alone, so it does not matter how many columns fit or how tall a row is.
/// </summary>
public static class GridNavigation
{
    /// <summary>
    /// The tile an arrow key moves to from <paramref name="current"/>: Left / Right step through the reading order,
    /// Up / Down go to the nearest tile (by centre) in the row above or below. Without a current tile Right, Down
    /// and Home start at the first tile, Left, Up and End at the last. Returns <paramref name="current"/> when there
    /// is nowhere to go, -1 when there are no tiles.
    /// </summary>
    public static int Next(IReadOnlyList<PixelRect> tiles, int current, NavDirection direction)
    {
        if (tiles.Count == 0) return -1;
        if (current < 0 || current >= tiles.Count)
            return direction is NavDirection.Left or NavDirection.Up or NavDirection.End ? tiles.Count - 1 : 0;
        switch (direction)
        {
            case NavDirection.Home: return 0;
            case NavDirection.End: return tiles.Count - 1;
            case NavDirection.Left: return Math.Max(0, current - 1);
            case NavDirection.Right: return Math.Min(tiles.Count - 1, current + 1);
        }
        var from = tiles[current];
        var fromX = from.X + from.Width / 2;
        var fromY = from.Y + from.Height / 2;
        var half = Math.Max(1, from.Height / 2);
        var up = direction == NavDirection.Up;
        // The nearest row in that direction: the closest centre line beyond half a tile.
        double? rowY = null;
        foreach (var t in tiles)
        {
            var y = t.Y + t.Height / 2;
            if (up ? y >= fromY - half : y <= fromY + half) continue;
            if (rowY == null || (up ? y > rowY : y < rowY)) rowY = y;
        }
        if (rowY == null) return current;
        var best = current;
        var bestDistance = double.MaxValue;
        for (var i = 0; i < tiles.Count; i++)
        {
            var t = tiles[i];
            if (Math.Abs(t.Y + t.Height / 2 - rowY.Value) >= half) continue;
            var distance = Math.Abs(t.X + t.Width / 2 - fromX);
            if (distance >= bestDistance) continue;
            bestDistance = distance;
            best = i;
        }
        return best;
    }

    /// <summary>Indices of the tiles a marquee rectangle touches (any overlap), in reading order.</summary>
    public static List<int> Hits(IReadOnlyList<PixelRect> tiles, PixelRect area)
    {
        var hits = new List<int>();
        if (area.Width <= 0 || area.Height <= 0) return hits;
        for (var i = 0; i < tiles.Count; i++)
            if (tiles[i].Intersect(area).Area > 0) hits.Add(i);
        return hits;
    }

    /// <summary>The rectangle between two points (any drag direction).</summary>
    public static PixelRect Between(double x1, double y1, double x2, double y2) =>
        new(Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1));
}
