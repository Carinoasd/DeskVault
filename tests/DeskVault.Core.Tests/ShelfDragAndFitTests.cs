using System.Text.Json;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Layout;
using DeskVault.Core.Models;
using DeskVault.Core.Storage;

namespace DeskVault.Core.Tests;

/// <summary>Drag &amp; drop re-ordering inside shelf tabs and the content-fitted box height.</summary>
public class ShelfDragAndFitTests : IDisposable
{
    private readonly Sandbox _sb = new();
    private readonly SqliteRepository _repo;

    public ShelfDragAndFitTests() => _repo = new SqliteRepository(Path.Combine(_sb.Root, "drag.db"));

    public void Dispose() => _sb.Dispose();

    // ------------------------------------------------------------------ ItemOrdering

    [Theory]
    [InlineData(1, 0, new long[] { 2, 1, 3, 4 })] // B to the front
    [InlineData(1, 4, new long[] { 1, 3, 4, 2 })] // B to the end
    [InlineData(0, 3, new long[] { 2, 3, 1, 4 })] // A forward: gap counted before removal
    [InlineData(3, 1, new long[] { 1, 4, 2, 3 })] // D backward
    [InlineData(2, 2, new long[] { 1, 2, 3, 4 })] // gap right before itself: unchanged
    [InlineData(2, 3, new long[] { 1, 2, 3, 4 })] // gap right after itself: unchanged
    public void Move_ReordersWithinTheSameList(int from, int gap, long[] expected)
    {
        var current = new long[] { 1, 2, 3, 4 };
        Assert.Equal(expected, ItemOrdering.Move(current, new[] { current[from] }, gap));
        Assert.Equal(Array.IndexOf(expected, current[from]), ItemOrdering.TargetIndex(from, gap, current.Length));
    }

    [Fact]
    public void Move_InsertsForeignIdsAtTheGap_AndClampsTheGap()
    {
        Assert.Equal(new long[] { 1, 9, 2 }, ItemOrdering.Move(new long[] { 1, 2 }, new long[] { 9 }, 1));
        Assert.Equal(new long[] { 1, 2, 9 }, ItemOrdering.Move(new long[] { 1, 2 }, new long[] { 9 }, int.MaxValue));
        Assert.Equal(new long[] { 9, 1, 2 }, ItemOrdering.Move(new long[] { 1, 2 }, new long[] { 9 }, -5));
        Assert.Equal(new long[] { 9 }, ItemOrdering.Move(Array.Empty<long>(), new long[] { 9, 9 }, 0));
    }

    // ------------------------------------------------------------------ InsertionMath

    /// <summary>Three 80×90 tiles per row, seven tiles: rows at y = 0, 90, 180.</summary>
    private static List<PixelRect> Grid()
    {
        var tiles = new List<PixelRect>();
        for (var i = 0; i < 7; i++) tiles.Add(new PixelRect(i % 3 * 80, i / 3 * 90, 80, 90));
        return tiles;
    }

    [Theory]
    [InlineData(10, 40, 0, 0, false)]    // left half of the first tile
    [InlineData(70, 40, 1, 1, false)]    // right half of tile 0 = before tile 1
    [InlineData(230, 40, 3, 2, true)]    // right half of the last tile in row 1: line after tile 2
    [InlineData(5, 130, 3, 3, false)]    // start of row 2
    [InlineData(100, 200, 7, 6, true)]   // right half of the last tile (row 3)
    [InlineData(200, 200, 7, 6, true)]   // empty space after the last tile
    [InlineData(10, 400, 7, 6, true)]    // below every row
    [InlineData(10, -30, 0, 0, false)]   // above the first row (scrolled)
    public void GapAt_FollowsReadingOrder(double x, double y, int gap, int anchor, bool after)
    {
        Assert.Equal(new InsertionPoint(gap, anchor, after), InsertionMath.GapAt(Grid(), x, y));
    }

    [Fact]
    public void GapAt_EmptyList_InsertsAtZeroWithoutLine()
    {
        Assert.Equal(new InsertionPoint(0, -1, false), InsertionMath.GapAt(Array.Empty<PixelRect>(), 10, 10));
    }

    [Fact]
    public void TileAt_AndCenter_SeparateDropOntoFromDropBeside()
    {
        var tiles = Grid();
        Assert.Equal(4, InsertionMath.TileAt(tiles, 120, 120));
        Assert.Equal(-1, InsertionMath.TileAt(tiles, 239.5, 250)); // empty slot after tile 6
        Assert.True(InsertionMath.IsOnCenter(tiles[4], 120, 120));
        Assert.False(InsertionMath.IsOnCenter(tiles[4], 82, 120));  // left edge: insert before it
        Assert.False(InsertionMath.IsOnCenter(tiles[4], 158, 120)); // right edge: insert after it
    }

    // ------------------------------------------------------------------ BoxFit

    [Fact]
    public void ClampHeight_KeepsContentHeight_BetweenMinimumAnd65Percent()
    {
        Assert.Equal(300, BoxFit.ClampHeight(299.2, 1040, 1));
        Assert.Equal(140, BoxFit.ClampHeight(60, 1040, 1));          // minimum
        Assert.Equal(210, BoxFit.ClampHeight(60, 1040, 1.5));        // minimum scales with DPI
        Assert.Equal(676, BoxFit.ClampHeight(5000, 1040, 1));        // 65 % of the work area
        Assert.True(BoxFit.ClampHeight(5000, 1040, 1) <= 1040 * BoxFit.MaxWorkAreaShare);
    }

    [Fact]
    public void Restack_ClosesGapsPerColumn_AndShrinksColumnsThatWouldOverflow()
    {
        var work = new PixelRect(0, 0, 1920, 1000);
        var boxes = new List<PixelRect>
        {
            new(16, 16, 320, 200),   // column 1
            new(16, 436, 320, 150),  // column 1, was placed for a taller first box
            new(352, 16, 320, 300),  // column 2 (single box keeps its geometry)
        };
        var result = BoxFit.Restack(boxes, work, 16, 140);
        Assert.Equal(new PixelRect(16, 16, 320, 200), result[0]);
        Assert.Equal(new PixelRect(16, 232, 320, 150), result[1]);
        Assert.Equal(boxes[2], result[2]);

        var tall = new List<PixelRect> { new(16, 16, 320, 600), new(16, 700, 320, 600) };
        var shrunk = BoxFit.Restack(tall, work, 16, 140);
        Assert.True(shrunk[1].Bottom <= work.Bottom);
        Assert.Equal(shrunk[0].Bottom + 16, shrunk[1].Top);
    }

    [Fact]
    public void LeftTabbedGeometry_NeverStartsTallerThan65Percent()
    {
        var work = new PixelRect(0, 0, 1920, 1040);
        var first = LayoutStyleGeometry.Compute(ShelfLayoutStyle.LeftTabbed, 1, work, 1)[0].Bounds;
        Assert.True(first.Height <= work.Height * BoxFit.MaxWorkAreaShare);
    }

    // ------------------------------------------------------------------ repository

    private (ShelfTab A, ShelfTab B) TwoTabs()
    {
        var box = new ShelfBox { Name = "Box" };
        _repo.InsertBox(box);
        var a = new ShelfTab { BoxId = box.Id, Name = "A" };
        var b = new ShelfTab { BoxId = box.Id, Name = "B" };
        _repo.InsertTab(a);
        _repo.InsertTab(b);
        return (a, b);
    }

    private List<string> Names(long tabId) => _repo.GetItems(tabId).Select(i => Path.GetFileName(i.Path)).ToList();

    [Fact]
    public void PlaceItems_ReordersInsideATab_AndPersistsTheOrder()
    {
        var (a, _) = TwoTabs();
        _repo.AddPathsToTab(a.Id, new[] { @"C:\t\1.exe", @"C:\t\2.exe", @"C:\t\3.exe", @"C:\t\4.exe" });
        var ids = _repo.GetItems(a.Id).Select(i => i.Id).ToList();
        var changes = 0;
        _repo.ShelvesChanged += (_, _) => changes++;

        _repo.PlaceItems(a.Id, new[] { ids[3] }, 1);
        Assert.Equal(new[] { "1.exe", "4.exe", "2.exe", "3.exe" }, Names(a.Id));
        Assert.Equal(1, changes);

        // A fresh connection sees the same order (sort_order is stored, not just the in-memory list).
        var reopened = new SqliteRepository(_repo.DatabasePath);
        Assert.Equal(new[] { "1.exe", "4.exe", "2.exe", "3.exe" }, reopened.GetItems(a.Id).Select(i => Path.GetFileName(i.Path)));
        Assert.Equal(new[] { 1, 2, 3, 4 }, reopened.GetItems(a.Id).Select(i => i.SortOrder));
    }

    [Fact]
    public void PlaceItems_MovesOrCopiesFromAnotherTab_AtTheGap()
    {
        var (a, b) = TwoTabs();
        _repo.AddPathsToTab(a.Id, new[] { @"C:\t\x.exe", @"C:\t\y.exe" });
        _repo.AddPathsToTab(b.Id, new[] { @"C:\t\1.exe", @"C:\t\2.exe" });
        var x = _repo.GetItems(a.Id)[0];
        x.Alias = "X tool";
        x.RunAsAdmin = true;
        _repo.UpdateItem(x);

        _repo.PlaceItems(b.Id, new[] { x.Id }, 1);
        Assert.Equal(new[] { "y.exe" }, Names(a.Id));
        Assert.Equal(new[] { "1.exe", "x.exe", "2.exe" }, Names(b.Id));
        var moved = _repo.GetItems(b.Id)[1];
        Assert.Equal(x.Id, moved.Id);
        Assert.Equal("X tool", moved.Alias);

        var y = _repo.GetItems(a.Id)[0];
        _repo.PlaceItems(b.Id, new[] { y.Id }, 0, copy: true);
        Assert.Equal(new[] { "y.exe" }, Names(a.Id));
        Assert.Equal(new[] { "y.exe", "1.exe", "x.exe", "2.exe" }, Names(b.Id));
    }

    [Fact]
    public void PlaceItems_SamePathAlreadyInTarget_IsRepositionedNotDuplicated()
    {
        var (a, b) = TwoTabs();
        _repo.AddPathsToTab(a.Id, new[] { @"C:\t\dup.exe" });
        _repo.AddPathsToTab(b.Id, new[] { @"C:\t\1.exe", @"c:\T\DUP.EXE", @"C:\t\2.exe" });
        var source = _repo.GetItems(a.Id)[0];

        _repo.PlaceItems(b.Id, new[] { source.Id }, 0);
        Assert.Empty(_repo.GetItems(a.Id));
        Assert.Equal(new[] { "DUP.EXE", "1.exe", "2.exe" }, Names(b.Id));
    }

    [Fact]
    public void AddPathsToTabAt_InsertsNewReferencesAndMovesExistingOnes()
    {
        var (a, _) = TwoTabs();
        _repo.AddPathsToTab(a.Id, new[] { @"C:\t\1.exe", @"C:\t\2.exe", @"C:\t\3.exe" });

        Assert.Equal(2, _repo.AddPathsToTabAt(a.Id, new[] { @"C:\t\new.txt", @"C:\t\3.exe", @"C:\t\more.txt", @"C:\t\new.txt" }, 1));
        Assert.Equal(new[] { "1.exe", "new.txt", "3.exe", "more.txt", "2.exe" }, Names(a.Id));
        Assert.Equal(0, _repo.AddPathsToTabAt(a.Id, new[] { "  " }, 0));
    }

    // ------------------------------------------------------------------ settings

    [Fact]
    public void Settings_NewInstallsAreFitted_SettingsFromVersion1AreNot()
    {
        Assert.True(_repo.LoadSettings().BoxHeightsFitted);
        var legacy = JsonSerializer.Deserialize<AppSettings>("""{"Language":"zh-TW","OnboardingCompleted":true}""", JsonDefaults.Options)!;
        Assert.False(legacy.BoxHeightsFitted);
        Assert.False(legacy.HideNativeIcons);

        var s = _repo.LoadSettings();
        s.HideNativeIcons = true;
        _repo.SaveSettings(s);
        Assert.True(_repo.LoadSettings().HideNativeIcons);
    }
}
