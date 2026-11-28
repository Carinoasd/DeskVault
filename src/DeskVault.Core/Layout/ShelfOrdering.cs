using DeskVault.Core.Models;

namespace DeskVault.Core.Layout;

/// <summary>Pure list re-ordering used by drag &amp; drop inside shelf tabs.</summary>
public static class ItemOrdering
{
    /// <summary>
    /// Places <paramref name="moving"/> at the gap <paramref name="gap"/> of <paramref name="current"/>
    /// (0 = before the first item, Count = after the last). Ids already in the list are moved, other ids are
    /// inserted. The gap refers to the list as it was when the drop position was measured.
    /// </summary>
    public static List<long> Move(IReadOnlyList<long> current, IReadOnlyList<long> moving, int gap)
    {
        var movingSet = new HashSet<long>(moving);
        var clampedGap = Math.Clamp(gap, 0, current.Count);
        var shift = 0;
        for (var i = 0; i < clampedGap; i++)
            if (movingSet.Contains(current[i])) shift++;
        var result = current.Where(id => !movingSet.Contains(id)).ToList();
        result.InsertRange(Math.Clamp(clampedGap - shift, 0, result.Count), moving.Distinct());
        return result;
    }

    /// <summary>
    /// Multi-select drag: moves a whole selection to <paramref name="gap"/>. The moved ids keep the order they have in
    /// <paramref name="current"/> (whatever order they were clicked in); ids from elsewhere follow in the given order.
    /// </summary>
    public static List<long> MoveBlock(IReadOnlyList<long> current, IReadOnlyList<long> moving, int gap) =>
        Move(current, InCurrentOrder(current, moving), gap);

    /// <summary><paramref name="moving"/> sorted by position in <paramref name="current"/>; unknown ids last, in their given order.</summary>
    public static List<long> InCurrentOrder(IReadOnlyList<long> current, IReadOnlyList<long> moving)
    {
        var index = new Dictionary<long, int>();
        for (var i = 0; i < current.Count; i++) index.TryAdd(current[i], i);
        return moving.Distinct()
            .Select((id, i) => (id, key: index.TryGetValue(id, out var at) ? at : current.Count + i))
            .OrderBy(x => x.key)
            .Select(x => x.id)
            .ToList();
    }

    /// <summary>Index an item ends up at after <see cref="Move"/> with a single id (for optimistic UI updates).</summary>
    public static int TargetIndex(int currentIndex, int gap, int count)
    {
        var g = Math.Clamp(gap, 0, count);
        return g > currentIndex ? g - 1 : g;
    }
}

/// <summary>Where a drop lands inside a wrapped grid of tiles.</summary>
/// <param name="Gap">Insertion gap in reading order (0 … tile count).</param>
/// <param name="AnchorIndex">Tile the insertion line is drawn against (-1 when there are no tiles).</param>
/// <param name="AfterAnchor">True: line on the right edge of the anchor (end of a row), else on its left edge.</param>
public readonly record struct InsertionPoint(int Gap, int AnchorIndex, bool AfterAnchor);

public static class InsertionMath
{
    /// <summary>Share of a folder / tool tile on each side that still means "insert next to it" rather than "drop onto it".</summary>
    public const double EdgeShare = 0.22;

    /// <summary>
    /// Finds the insertion gap nearest to (<paramref name="x"/>, <paramref name="y"/>) in tiles laid out
    /// left-to-right, top-to-bottom (WrapPanel order). Tiles of one row share the same top.
    /// </summary>
    public static InsertionPoint GapAt(IReadOnlyList<PixelRect> tiles, double x, double y)
    {
        if (tiles.Count == 0) return new InsertionPoint(0, -1, false);
        var rows = new List<List<int>>();
        for (var i = 0; i < tiles.Count; i++)
        {
            if (rows.Count == 0 || Math.Abs(tiles[rows[^1][0]].Top - tiles[i].Top) > 1) rows.Add(new List<int>());
            rows[^1].Add(i);
        }

        var last = rows[^1];
        if (y >= tiles[last[0]].Bottom) return new InsertionPoint(tiles.Count, tiles.Count - 1, true);

        var row = rows[0];
        var best = double.MaxValue;
        foreach (var r in rows)
        {
            var top = tiles[r[0]].Top;
            var bottom = tiles[r[0]].Bottom;
            var distance = y < top ? top - y : y > bottom ? y - bottom : 0;
            if (distance < best)
            {
                best = distance;
                row = r;
            }
        }

        foreach (var i in row)
            if (x < tiles[i].Left + tiles[i].Width / 2) return new InsertionPoint(i, i, false);
        var end = row[^1];
        return new InsertionPoint(end + 1, end, true);
    }

    /// <summary>Index of the tile under the point, or -1.</summary>
    public static int TileAt(IReadOnlyList<PixelRect> tiles, double x, double y)
    {
        for (var i = 0; i < tiles.Count; i++)
            if (tiles[i].Contains(x, y)) return i;
        return -1;
    }

    /// <summary>True when the point is on the middle part of a tile (drop onto a folder / tool instead of beside it).</summary>
    public static bool IsOnCenter(PixelRect tile, double x, double y) =>
        tile.Contains(x, y) && x >= tile.Left + tile.Width * EdgeShare && x <= tile.Right - tile.Width * EdgeShare;
}
