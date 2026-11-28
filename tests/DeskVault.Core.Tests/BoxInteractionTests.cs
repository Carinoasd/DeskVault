using DeskVault.Core.Layout;
using DeskVault.Core.Models;
using DeskVault.Core.Shelves;
using DeskVault.Core.Storage;

namespace DeskVault.Core.Tests;

/// <summary>Arrow keys, marquee hits, colour tags and the names typed for new files in folder boxes.</summary>
public class BoxInteractionTests : IDisposable
{
    private readonly Sandbox _sb = new();

    public void Dispose() => _sb.Dispose();

    /// <summary>Three columns of 80 x 90 tiles: 0 1 2 / 3 4 5 / 6 7 (last row short).</summary>
    private static List<PixelRect> Grid(int count = 8, int columns = 3) =>
        Enumerable.Range(0, count).Select(i => new PixelRect(i % columns * 84, i / columns * 94, 80, 90)).ToList();

    [Fact]
    public void ArrowKeys_FollowTheGrid()
    {
        var g = Grid();
        Assert.Equal(1, GridNavigation.Next(g, 0, NavDirection.Right));
        Assert.Equal(3, GridNavigation.Next(g, 2, NavDirection.Right));
        Assert.Equal(2, GridNavigation.Next(g, 3, NavDirection.Left));
        Assert.Equal(0, GridNavigation.Next(g, 0, NavDirection.Left));
        Assert.Equal(7, GridNavigation.Next(g, 7, NavDirection.Right));
        Assert.Equal(4, GridNavigation.Next(g, 1, NavDirection.Down));
        Assert.Equal(1, GridNavigation.Next(g, 4, NavDirection.Up));
        // Down from the last column into a short row: the nearest tile of that row.
        Assert.Equal(7, GridNavigation.Next(g, 5, NavDirection.Down));
        Assert.Equal(7, GridNavigation.Next(g, 7, NavDirection.Down));
        Assert.Equal(1, GridNavigation.Next(g, 1, NavDirection.Up));
        Assert.Equal((0, 7), (GridNavigation.Next(g, 4, NavDirection.Home), GridNavigation.Next(g, 4, NavDirection.End)));
        // Nothing selected yet.
        Assert.Equal(0, GridNavigation.Next(g, -1, NavDirection.Down));
        Assert.Equal(7, GridNavigation.Next(g, -1, NavDirection.Up));
        Assert.Equal(-1, GridNavigation.Next(Array.Empty<PixelRect>(), -1, NavDirection.Down));
    }

    [Fact]
    public void ArrowKeys_FollowACompactList()
    {
        // Two columns of 150 x 28 cells.
        var list = Enumerable.Range(0, 5).Select(i => new PixelRect(i % 2 * 154, i / 2 * 30, 150, 28)).ToList();
        Assert.Equal(2, GridNavigation.Next(list, 0, NavDirection.Down));
        Assert.Equal(4, GridNavigation.Next(list, 3, NavDirection.Down));
        Assert.Equal(1, GridNavigation.Next(list, 3, NavDirection.Up));
    }

    [Fact]
    public void Marquee_SelectsTheTilesItTouches()
    {
        var g = Grid();
        Assert.Equal(new[] { 0, 1, 3, 4 }, GridNavigation.Hits(g, GridNavigation.Between(150, 150, 10, 10)));
        Assert.Empty(GridNavigation.Hits(g, GridNavigation.Between(300, 300, 400, 400)));
        Assert.Empty(GridNavigation.Hits(g, GridNavigation.Between(10, 10, 10, 10)));
    }

    [Fact]
    public void Selection_SetExactly_AndTheKeyboardCaret()
    {
        var s = new ShelfSelection();
        var changes = 0;
        s.Changed += (_, _) => changes++;
        s.SetExactly(new[] { "a", "b" }, caret: "b");
        Assert.Equal(("b", 2, 1), (s.Caret, s.Count, changes));
        s.SetExactly(new[] { "B", "A" });
        Assert.Equal(1, changes);
        var order = new[] { "a", "b", "c", "d" };
        s.Select("b");
        s.SelectRange(order, "d");
        Assert.Equal(("b", "d"), (s.Anchor, s.Caret));
        Assert.Equal(new[] { "b", "c", "d" }, s.InOrder(order));
        s.Retain(new[] { "a", "b" });
        Assert.Equal("b", s.Caret);
        s.Clear();
        Assert.Null(s.Caret);
    }

    [Theory]
    [InlineData("新資料夾", true)]
    [InlineData("notes.md", true)]
    [InlineData("報告 (2).txt", true)]
    [InlineData(".gitignore", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("a/b", false)]
    [InlineData("a\\b", false)]
    [InlineData("..", false)]
    [InlineData("name.", false)]
    [InlineData("name ", false)]
    [InlineData(" name", false)]
    [InlineData("CON", false)]
    [InlineData("con.txt", false)]
    [InlineData("LPT1.md", false)]
    [InlineData("a:b", false)]
    [InlineData("a*b", false)]
    [InlineData("a\tb", false)]
    public void NewNames_AreValidatedLikeExplorer(string name, bool ok) => Assert.Equal(ok, NewItemNames.IsValidName(name));

    [Fact]
    public void NewItems_NeverReplaceAnExistingOne()
    {
        var folder = _sb.Dir("portal");
        File.WriteAllText(Path.Combine(folder, "新文字文件.txt"), "");
        File.WriteAllText(Path.Combine(folder, "新文字文件 (2).txt"), "");
        bool Exists(string p) => File.Exists(p) || Directory.Exists(p);
        Assert.Equal(Path.Combine(folder, "新文字文件 (3).txt"), NewItemNames.FreePath(folder, "新文字文件.txt", Exists));
        Assert.Equal(Path.Combine(folder, "notes.md"), NewItemNames.FreePath(folder, "notes.md", Exists));
        Assert.Null(NewItemNames.FreePath(folder, "..", Exists));

        var file = Path.Combine(folder, "新文字文件.txt");
        Assert.Null(NewItemNames.RenameTarget(file, "新文字文件 (2).txt", Exists));
        Assert.Null(NewItemNames.RenameTarget(file, "新文字文件.txt", Exists));
        Assert.Null(NewItemNames.RenameTarget(file, "..\\escape.txt", Exists));
        Assert.Equal(Path.Combine(folder, "新文字文件.TXT"), NewItemNames.RenameTarget(file, "新文字文件.TXT", Exists));
        Assert.Equal(Path.Combine(folder, "會議.txt"), NewItemNames.RenameTarget(file, "會議.txt", Exists));
    }

    [Fact]
    public void ColourTags_AreStored_CopiedAndKeptByBackups()
    {
        var repo = new SqliteRepository(Path.Combine(_sb.Dir("db"), "deskvault.db"));
        var box = new ShelfBox { Name = "Box" };
        repo.InsertBox(box);
        var a = new ShelfTab { BoxId = box.Id, Name = "A" };
        var b = new ShelfTab { BoxId = box.Id, Name = "B" };
        repo.InsertTab(a);
        repo.InsertTab(b);
        var red = new ShelfItem { TabId = a.Id, Path = @"C:\x\red.txt", Color = ItemColor.Red };
        repo.InsertItem(red);
        var plain = new ShelfItem { TabId = a.Id, Path = @"C:\x\plain.txt" };
        repo.InsertItem(plain);
        Assert.Equal(new[] { ItemColor.Red, ItemColor.None }, repo.GetItems(a.Id).Select(i => i.Color));

        repo.SetItemsColor(new[] { plain.Id, red.Id }, ItemColor.Purple);
        Assert.All(repo.GetItems(a.Id), i => Assert.Equal(ItemColor.Purple, i.Color));
        repo.PlaceItems(b.Id, new[] { red.Id }, int.MaxValue, copy: true);
        Assert.Equal(ItemColor.Purple, repo.GetItems(b.Id).Single().Color);

        var copy = Path.Combine(_sb.Root, "copy.db");
        repo.BackupTo(copy);
        var other = new SqliteRepository(Path.Combine(_sb.Dir("other"), "deskvault.db"));
        other.RestoreFrom(copy);
        Assert.All(other.GetAllItems(), i => Assert.Equal(ItemColor.Purple, i.Color));
    }

    /// <summary>The 1.1 test builds (schema 2) gain the colour column without losing anything.</summary>
    [Fact]
    public void Version2Database_GainsColourTags_Losslessly()
    {
        var file = Path.Combine(_sb.Dir("v2"), "deskvault.db");
        var repo = new SqliteRepository(file);
        var box = new ShelfBox { Name = "Tools" };
        repo.InsertBox(box);
        var tab = new ShelfTab { BoxId = box.Id, Name = "常用" };
        repo.InsertTab(tab);
        repo.InsertItem(new ShelfItem { TabId = tab.Id, Path = @"C:\Tools\putty.exe", Alias = "PuTTY" });
        using (var c = MigrationTests.Connect(file))
            MigrationTests.Exec(c, "ALTER TABLE items DROP COLUMN color; PRAGMA user_version = 2;");

        var upgraded = new SqliteRepository(file);
        Assert.Equal(SchemaMigrations.CurrentVersion, upgraded.SchemaVersion);
        var item = upgraded.GetAllItems().Single();
        Assert.Equal(("PuTTY", ItemColor.None), (item.Alias, item.Color));
        Assert.Single(Directory.GetFiles(Path.Combine(_sb.Dir("v2"), "backups"), "deskvault-v2-*.db"));
    }
}
