using System.Text.Json;
using DeskVault.Core.Dock;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Core.Storage;

namespace DeskVault.Core.Tests;

/// <summary>1.2 floating dock: wave magnification, placement, smart auto-hide, the merged icon list and storage.</summary>
public class DockMagnificationTests
{
    [Fact]
    public void Scale_IsLargestUnderThePointer_AndFallsMonotonically_ToRestAtTheRadius()
    {
        const double radius = 120, max = 1.45;
        Assert.Equal(max, DockMagnification.Scale(0, radius, max), 10);
        var previous = double.MaxValue;
        for (var d = 0.0; d <= radius + 40; d += 2.5)
        {
            var s = DockMagnification.Scale(d, radius, max);
            Assert.True(s <= previous + 1e-12, $"not monotonic at {d}");
            Assert.InRange(s, 1, max);
            previous = s;
        }
        Assert.Equal(1, DockMagnification.Scale(radius, radius, max));
        Assert.Equal(1, DockMagnification.Scale(500, radius, max));
    }

    [Fact]
    public void Scale_IsSymmetric_AndSmoothAtTheEdgeOfTheWave()
    {
        for (var d = 0.0; d < 150; d += 7.3)
            Assert.Equal(DockMagnification.Scale(d, 150, 1.7), DockMagnification.Scale(-d, 150, 1.7), 12);
        // Cosine falloff: the slope is zero at the pointer and at the radius (no visible kink).
        var nearEdge = DockMagnification.Scale(149.9, 150, 1.7) - 1;
        var nearCentre = 1.7 - DockMagnification.Scale(0.1, 150, 1.7);
        Assert.True(nearEdge < 1e-5 && nearCentre < 1e-5);
    }

    [Theory]
    [InlineData(1.0)]
    [InlineData(0.5)]
    [InlineData(double.NaN)]
    public void NoMagnification_WhenOffOrInvalid(double max)
    {
        Assert.Equal(1, DockMagnification.Scale(0, 100, max));
        Assert.Equal(1, DockMagnification.Scale(double.NaN, 100, 1.5));
        Assert.Equal(1, DockMagnification.Scale(0, 0, 1.5));
    }

    private static (double Start, double Length, double[] Scales, double[] Offsets) Row(int n, double size, double gap, double pointer, double max)
    {
        var sizes = Enumerable.Repeat(size, n).ToArray();
        var grows = Enumerable.Repeat(true, n).ToArray();
        var scales = new double[n];
        var offsets = new double[n];
        var (start, length) = DockMagnification.Layout(sizes, grows, gap, pointer, max, size * DockMagnification.DefaultSpread, scales, offsets);
        return (start, length, scales, offsets);
    }

    [Fact]
    public void Layout_AtRest_IsTheEvenRow()
    {
        var (start, length, scales, offsets) = Row(5, 48, 6, double.NaN, 1.45);
        Assert.Equal(0, start);
        Assert.Equal(5 * 48 + 4 * 6, length);
        Assert.All(scales, s => Assert.Equal(1, s));
        Assert.Equal(new[] { 0d, 54, 108, 162, 216 }, offsets);
    }

    [Fact]
    public void Layout_KeepsTheIconUnderThePointer_UnderThePointer()
    {
        const double size = 48, gap = 6;
        for (var pointer = 1.0; pointer < 5 * 54 - gap; pointer += 3.7)
        {
            var (_, _, scales, offsets) = Row(5, size, gap, pointer, 1.6);
            var k = (int)(pointer / (size + gap));
            var into = pointer - k * (size + gap);
            var mapped = into <= size ? offsets[k] + into / size * size * scales[k] : offsets[k] + size * scales[k] + (into - size);
            Assert.Equal(pointer, mapped, 6);
        }
    }

    [Fact]
    public void Layout_IsSymmetric_AroundTheMiddleIcon_AndGrowsTheRow()
    {
        var (start, length, scales, offsets) = Row(7, 48, 6, 3 * 54 + 24, 1.45);
        for (var i = 0; i < 3; i++) Assert.Equal(scales[i], scales[6 - i], 10);
        Assert.Equal(1.45, scales[3], 10);
        Assert.True(length > 7 * 48 + 6 * 6);
        // The row grows equally on both sides of the middle icon.
        var restEnd = 7 * 48 + 6 * 6.0;
        Assert.Equal(-start, start + length - restEnd, 6);
        // No overlap, offsets increase.
        for (var i = 1; i < 7; i++) Assert.True(offsets[i] >= offsets[i - 1] + 48 * scales[i - 1] + 6 - 1e-9);
    }

    [Fact]
    public void Layout_IsContinuous_AsThePointerSweepsAcrossTheRow()
    {
        double? lastStart = null;
        for (var pointer = -20.0; pointer < 400; pointer += 0.5)
        {
            var (start, _, _, _) = Row(7, 48, 6, pointer, 1.7);
            if (lastStart is { } s) Assert.True(Math.Abs(start - s) < 2, $"jump at {pointer}: {s} -> {start}");
            lastStart = start;
        }
    }

    [Fact]
    public void Layout_LeavesSeparatorsAtRest_AndAllocatesNothing()
    {
        var sizes = new[] { 48d, 48, 12, 48 };
        var grows = new[] { true, true, false, true };
        var scales = new double[4];
        var offsets = new double[4];
        DockMagnification.Layout(sizes, grows, 6, 54 + 30 + 9, 1.7, 125, scales, offsets);
        Assert.Equal(1, scales[2]);
        Assert.True(scales[1] > 1 && scales[3] > 1);

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 1000; i++) DockMagnification.Layout(sizes, grows, 6, i % 200, 1.7, 125, scales, offsets);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
    }

    [Fact]
    public void MaxLength_AndFitIconSize_KeepTheMagnifiedRowOnScreen()
    {
        var rest = 10 * 48 + 9 * 6;
        var max = DockMagnification.MaxLength(10, 48, 6, 1.45, 48 * DockMagnification.DefaultSpread);
        Assert.True(max > rest);
        Assert.Equal(rest, DockMagnification.MaxLength(10, 48, 6, 1.0, 125), 6);

        Assert.Equal(48, DockMagnification.FitIconSize(10, 48, 6, 80, 1920, 1.45));
        var fitted = DockMagnification.FitIconSize(40, 64, 6, 80, 1366, 1.7);
        Assert.True(fitted < 64);
        Assert.True(DockMagnification.MaxLength(40, fitted, 6, 1.7, fitted * DockMagnification.DefaultSpread) + 80 <= 1366);
    }

    [Fact]
    public void ClampStart_KeepsTheRowInside()
    {
        Assert.Equal(0, DockMagnification.ClampStart(-30, 200, 0, 1000));
        Assert.Equal(800, DockMagnification.ClampStart(900, 200, 0, 1000));
        Assert.Equal(100, DockMagnification.ClampStart(100, 200, 0, 1000));
        Assert.Equal(-50, DockMagnification.ClampStart(10, 1100, 0, 1000));
    }

    [Fact]
    public void Approach_FeelsTheSameAtAnyFrameRate_AndSettles()
    {
        double Run(int frames, double fps)
        {
            var v = 1.0;
            for (var i = 0; i < frames; i++) v = DockMagnification.Approach(v, 1.5, 1 / fps, 0.06);
            return v;
        }
        Assert.Equal(Run(6, 60), Run(12, 120), 6);
        Assert.Equal(Run(5, 60), Run(12, 144), 6);
        var x = 1.0;
        for (var i = 0; i < 200; i++) x = DockMagnification.Approach(x, 1.5, 1 / 60.0, 0.06);
        Assert.Equal(1.5, x);
        Assert.Equal(2, DockMagnification.Approach(1, 2, 0.01, 0));
        Assert.Equal(1, DockMagnification.Approach(1, 2, 0, 0.06));
    }
}

public class DockGeometryTests
{
    [Fact]
    public void Bottom_SitsOnTheWorkAreaEdge_WithHeadroomAndMargin()
    {
        var work = new PixelRect(0, 0, 1920, 1040);
        var p = DockGeometry.Place(DockEdge.Bottom, work, 1.0, 600, 800, 66);
        Assert.Equal(new PixelRect(560, 1040 - (8 + 66 + 135), 800, 8 + 66 + 135), p.Window);
        Assert.Equal(new PixelRect(100, 135, 600, 66), p.Capsule);
        Assert.Equal(1040 - 2, p.Trigger.Y);
        Assert.Equal((560 + 100, 600), (p.Trigger.X, p.Trigger.Width));
        Assert.Equal(p.Window.Bottom, work.Bottom);
        Assert.True(p.HiddenOffset >= 8 + 66);
    }

    [Fact]
    public void LeftAndRight_UseTheVerticalAxis_AtHighDpi()
    {
        var work = new PixelRect(1920, 0, 2560, 1400);
        var left = DockGeometry.Place(DockEdge.Left, work, 1.5, 400, 500, 66);
        Assert.Equal(1920, left.Window.X);
        Assert.Equal(Math.Round((8 + 66 + 135) * 1.5), left.Window.Width);
        Assert.Equal(new PixelRect(8, 50, 66, 400), left.Capsule);
        Assert.Equal((1920d, 2d), (left.Trigger.X, left.Trigger.Width));

        var right = DockGeometry.Place(DockEdge.Right, work, 1.5, 400, 500, 66);
        Assert.Equal(work.Right, right.Window.Right, 0);
        Assert.Equal(135, right.Capsule.X);
        Assert.Equal(work.Right - 2, right.Trigger.X);
    }

    [Fact]
    public void Lengths_AreClampedToTheWorkArea()
    {
        var p = DockGeometry.Place(DockEdge.Bottom, new PixelRect(0, 0, 1000, 700), 1, 1400, 1600, 60);
        Assert.Equal(1000, p.Window.Width);
        Assert.Equal(1000, p.Capsule.Width);
    }

    [Fact]
    public void ReservedArea_IsTheCapsule_NotTheTransparentHeadroom()
    {
        var p = DockGeometry.Place(DockEdge.Bottom, new PixelRect(0, 0, 1920, 1040), 1, 600, 800, 66);
        var r = DockGeometry.ReservedArea(p, DockEdge.Bottom, 1);
        Assert.Equal(new PixelRect(660, 1040 - 74, 600, 74), r);
    }
}

public class DockAutoHideTests
{
    private static readonly PixelRect Monitor = new(0, 0, 1920, 1080);
    private static readonly PixelRect Area = new(660, 966, 600, 74);

    private static bool Hide(DockVisibility mode, params DockWindowState[] windows) =>
        DockAutoHidePolicy.ShouldHide(new DockHideInput(mode, false, false, false), Area, Monitor, windows);

    [Fact]
    public void Smart_StaysWhenNothingCoversIt()
    {
        Assert.False(Hide(DockVisibility.SmartHide));
        Assert.False(Hide(DockVisibility.SmartHide, new DockWindowState(new PixelRect(100, 100, 800, 600), false, false)));
    }

    [Fact]
    public void Smart_HidesForAnOverlappingOrMaximisedWindow_ButNotAMinimisedOne()
    {
        Assert.True(Hide(DockVisibility.SmartHide, new DockWindowState(new PixelRect(600, 500, 800, 520), false, false)));
        Assert.True(Hide(DockVisibility.SmartHide, new DockWindowState(new PixelRect(-8, -8, 1936, 1056), false, true)));
        Assert.False(Hide(DockVisibility.SmartHide, new DockWindowState(new PixelRect(600, 500, 800, 520), true, false)));
        // A maximised window on another monitor does not count.
        Assert.False(Hide(DockVisibility.SmartHide, new DockWindowState(new PixelRect(1912, -8, 1936, 1056), false, true)));
    }

    [Fact]
    public void Smart_IgnoresInvisibleBordersTouchingTheDock()
    {
        // The window ends 5 px into the dock area: its invisible resize border, not real overlap.
        Assert.False(Hide(DockVisibility.SmartHide, new DockWindowState(new PixelRect(600, 400, 800, 571), false, false)));
        Assert.True(Hide(DockVisibility.SmartHide, new DockWindowState(new PixelRect(600, 400, 800, 600), false, false)));
    }

    [Fact]
    public void Modes_QuietAndEngagement()
    {
        var covering = new DockWindowState(new PixelRect(600, 500, 800, 520), false, false);
        Assert.False(Hide(DockVisibility.AlwaysShow, covering));
        Assert.True(Hide(DockVisibility.AutoHide));
        Assert.False(DockAutoHidePolicy.ShouldHide(new DockHideInput(DockVisibility.AutoHide, false, false, true), Area, Monitor, Array.Empty<DockWindowState>()));
        Assert.False(DockAutoHidePolicy.ShouldHide(new DockHideInput(DockVisibility.SmartHide, false, true, false), Area, Monitor, new[] { covering }));
        // Quiet wins over everything, even "always show" while the pointer is on it.
        Assert.True(DockAutoHidePolicy.ShouldHide(new DockHideInput(DockVisibility.AlwaysShow, true, true, true), Area, Monitor, Array.Empty<DockWindowState>()));
    }
}

public class DockModelTests
{
    private static DockItem App(long id, string path, int order) => new() { Id = id, Kind = DockItemKind.App, Path = path, SortOrder = order };

    private static DockRunningWindow Win(int handle, string exe, bool minimized = false) => new(new IntPtr(handle), exe, "w" + handle, minimized);

    [Fact]
    public void Merge_PinnedFirst_RunningGroupedByProgram_Deduplicated()
    {
        var pinned = new[]
        {
            App(1, @"C:\Tools\putty.exe", 1), App(2, @"C:\Links\Code.lnk", 2), App(3, @"C:\TOOLS\PUTTY.EXE", 3),
            new DockItem { Id = 9, Kind = DockItemKind.FolderStack, Path = @"C:\Downloads" },
        };
        var running = new[]
        {
            Win(10, @"C:\Apps\notepad.exe"), Win(11, @"C:\Tools\putty.exe"), Win(12, @"C:\Apps\notepad.exe"), Win(13, @"C:\VS\Code.exe"), Win(14, ""),
        };
        var entries = DockModel.Merge(pinned, running, new IntPtr(12), p => p.EndsWith("Code.lnk") ? @"C:\VS\Code.exe" : null, Array.Empty<string>(), true);

        Assert.Equal(new[] { @"C:\Tools\putty.exe", @"C:\Links\Code.lnk", @"C:\Apps\notepad.exe" }, entries.Select(e => e.LaunchPath));
        Assert.Equal(new[] { 11 }, entries[0].Windows.Select(w => (int)w.Handle));
        Assert.Equal(new[] { 13 }, entries[1].Windows.Select(w => (int)w.Handle));
        Assert.Equal(new[] { 10, 12 }, entries[2].Windows.Select(w => (int)w.Handle));
        Assert.True(entries[2].IsActive);
        Assert.False(entries[0].IsActive);
        Assert.Null(entries[2].Pinned);
    }

    [Fact]
    public void Merge_KeepsThePlacesOfRunningIcons_AndCanHideThem()
    {
        var running = new[] { Win(1, @"C:\b.exe"), Win(2, @"C:\a.exe"), Win(3, @"C:\c.exe") };
        var first = DockModel.Merge(Array.Empty<DockItem>(), running, IntPtr.Zero, _ => null, new[] { @"C:\a.exe", @"C:\b.exe" }, true);
        Assert.Equal(new[] { @"C:\a.exe", @"C:\b.exe", @"C:\c.exe" }, first.Select(e => e.ExePath));
        Assert.Equal(new[] { @"C:\a.exe", @"C:\b.exe", @"C:\c.exe" }, DockModel.RunningOrder(first));

        var pinnedOnly = DockModel.Merge(new[] { App(1, @"C:\a.exe", 1) }, running, IntPtr.Zero, _ => null, Array.Empty<string>(), false);
        Assert.Single(pinnedOnly);
        Assert.True(pinnedOnly[0].IsRunning);
    }

    [Fact]
    public void ClickAction_LaunchActivateMinimiseOrCycle()
    {
        var idle = DockModel.Merge(new[] { App(1, @"C:\a.exe", 1) }, Array.Empty<DockRunningWindow>(), IntPtr.Zero, _ => null, Array.Empty<string>(), true)[0];
        Assert.Equal(DockClickAction.Launch, DockModel.ClickAction(idle));

        DockEntry One(IntPtr fg, bool minimized = false) =>
            DockModel.Merge(Array.Empty<DockItem>(), new[] { Win(5, @"C:\a.exe", minimized) }, fg, _ => null, Array.Empty<string>(), true)[0];
        Assert.Equal(DockClickAction.Activate, DockModel.ClickAction(One(IntPtr.Zero)));
        Assert.Equal(DockClickAction.Minimize, DockModel.ClickAction(One(new IntPtr(5))));
        Assert.Equal(DockClickAction.Activate, DockModel.ClickAction(One(new IntPtr(5), minimized: true)));

        var two = DockModel.Merge(Array.Empty<DockItem>(), new[] { Win(5, @"C:\a.exe"), Win(6, @"C:\a.exe") }, new IntPtr(5), _ => null, Array.Empty<string>(), true)[0];
        Assert.Equal(DockClickAction.CycleNext, DockModel.ClickAction(two));
        Assert.Equal(6, (int)DockModel.NextWindow(two.Windows, new IntPtr(5))!.Handle);
        Assert.Equal(5, (int)DockModel.NextWindow(two.Windows, new IntPtr(6))!.Handle);
        Assert.Equal(5, (int)DockModel.NextWindow(two.Windows, new IntPtr(99))!.Handle);
        Assert.Null(DockModel.NextWindow(Array.Empty<DockRunningWindow>(), IntPtr.Zero));
    }

    [Fact]
    public void Reorder_Drop_Unpin_AndPinnable()
    {
        Assert.Equal(new long[] { 2, 3, 1, 4 }, DockModel.Move(new long[] { 1, 2, 3, 4 }, 0, 2));
        Assert.Equal(new long[] { 4, 1, 2, 3 }, DockModel.Move(new long[] { 1, 2, 3, 4 }, 3, -5));
        Assert.Equal(new long[] { 1, 2 }, DockModel.Move(new long[] { 1, 2 }, 7, 0));
        Assert.Equal(0, DockModel.DropIndex(-10, 54, 5));
        Assert.Equal(2, DockModel.DropIndex(120, 54, 5));
        Assert.Equal(4, DockModel.DropIndex(9999, 54, 5));
        Assert.False(DockModel.ShouldUnpin(60));
        Assert.True(DockModel.ShouldUnpin(60.5));
        Assert.True(DockModel.IsPinnable(@"C:\a\b.EXE", false));
        Assert.True(DockModel.IsPinnable(@"C:\a\folder", true));
        Assert.False(DockModel.IsPinnable(@"C:\a\photo.jpg", false));
    }

    [Fact]
    public void Badge_Stack_AndCalendar()
    {
        Assert.Null(DockBadge.Text(0));
        Assert.Equal("7", DockBadge.Text(7));
        Assert.Equal("99+", DockBadge.Text(150));

        var t = new DateTime(2026, 11, 29, 9, 0, 0);
        var newest = DockStack.Newest(Enumerable.Range(0, 30).Select(i => ($"f{i:00}", t.AddMinutes(i))));
        Assert.Equal(DockStack.MaxEntries, newest.Count);
        Assert.Equal("f29", newest[0]);
        Assert.Equal("f06", newest[^1]);

        Assert.Equal("11\u6708", DockCalendar.MonthLabel(t, "zh-TW"));
        Assert.Equal("NOV", DockCalendar.MonthLabel(t, "en"));
        Assert.Equal(TimeSpan.FromHours(15), DockCalendar.UntilMidnight(t));
        Assert.Equal(TimeSpan.FromSeconds(1), DockCalendar.UntilMidnight(t.Date.AddDays(1).AddMilliseconds(-1)));
    }

    [Fact]
    public void StackFolder_ListsNewestVisibleEntries_AndToleratesAMissingFolder()
    {
        using var sb = new Sandbox();
        var a = sb.File("stack\\a.txt");
        var b = sb.File("stack\\b.txt");
        var hidden = sb.File("stack\\secret.txt");
        File.SetAttributes(hidden, FileAttributes.Hidden);
        File.SetLastWriteTime(a, DateTime.Now.AddHours(-2));
        File.SetLastWriteTime(b, DateTime.Now.AddHours(-1));
        Assert.Equal(new[] { b, a }, DockStack.ReadFolder(Path.Combine(sb.Root, "stack")));
        Assert.Empty(DockStack.ReadFolder(Path.Combine(sb.Root, "missing")));
    }
}

public class DockStorageTests : IDisposable
{
    private readonly Sandbox _sb = new();

    public void Dispose() => _sb.Dispose();

    /// <summary>A genuine 1.1.0 database: the full v4 schema with data, without the 1.2 dock table.</summary>
    private string CreateVersion4Database()
    {
        var file = MigrationTests.CreateVersion1Database(_sb.Root);
        _ = new SqliteRepository(file);
        using var c = MigrationTests.Connect(file);
        MigrationTests.Exec(c, "DROP TABLE dock_items");
        MigrationTests.Exec(c, "PRAGMA user_version = 4");
        MigrationTests.Exec(c, "UPDATE notes SET color = 3");
        foreach (var f in Directory.GetFiles(Path.Combine(_sb.Root, "backups"))) File.Delete(f);
        return file;
    }

    [Fact]
    public void Version4Database_UpgradesToVersion5_WithEveryRowKept_AndTheDockOff()
    {
        var file = CreateVersion4Database();
        var repo = new SqliteRepository(file);
        Assert.Equal(5, repo.SchemaVersion);
        Assert.Empty(repo.GetDockItems());
        Assert.Equal(2, repo.GetBoxes().Count);
        Assert.Equal(2, repo.GetAllItems().Count);
        Assert.Equal(NoteColor.Green, repo.GetNotes().Single().Color);
        Assert.Single(repo.GetAllCountdowns());
        Assert.Single(repo.GetBatches());
        var s = repo.LoadSettings();
        Assert.Equal((ThemeMode.Dark, 48), (s.Theme, s.IconSize));
        // Upgraded users start with the dock off and every other dock setting at its default.
        Assert.False(s.DockEnabled);
        Assert.Equal((DockEdge.Bottom, DockVisibility.SmartHide, 1.45, "Alt+L"), (s.DockEdge, s.DockVisibility, s.DockMagnification, s.HotkeyLaunchpad));
        var copy = Assert.Single(Directory.GetFiles(Path.Combine(_sb.Root, "backups"), "deskvault-v4-*.db"));
        using var c = MigrationTests.Connect(copy);
        Assert.Equal(4, Core.Storage.SchemaMigrations.GetVersion(c));
    }

    [Fact]
    public void DockItems_InsertAtIndex_Reorder_Update_Delete()
    {
        var repo = new SqliteRepository(Path.Combine(_sb.Root, "db", "deskvault.db"));
        var changes = 0;
        repo.DockChanged += (_, _) => changes++;
        var a = repo.InsertDockItem(new DockItem { Path = @"C:\a.exe" });
        var stack = repo.InsertDockItem(new DockItem { Kind = DockItemKind.FolderStack, Path = @"C:\Downloads" });
        var b = repo.InsertDockItem(new DockItem { Path = @"C:\b.exe" });
        var first = repo.InsertDockItem(new DockItem { Path = @"C:\first.lnk", RunAsAdmin = true }, 0);
        Assert.Equal(4, changes);

        var apps = repo.GetDockItems().Where(d => !d.IsStack).Select(d => d.Id).ToList();
        Assert.Equal(new[] { first, a, b }, apps);
        Assert.Contains(repo.GetDockItems(), d => d.Id == stack && d.Kind == DockItemKind.FolderStack);
        Assert.True(repo.GetDockItems().Single(d => d.Id == first).RunAsAdmin);
        Assert.True(repo.IsPinnedToDock(@"c:\A.EXE"));
        Assert.False(repo.IsPinnedToDock(@"C:\Downloads"));

        repo.ReorderDockItems(new[] { b, first, a, stack });
        Assert.Equal(new[] { b, first, a, stack }, repo.GetDockItems().Select(d => d.Id));

        var item = repo.GetDockItems().Single(d => d.Id == a);
        item.Alias = "Alpha";
        repo.UpdateDockItem(item);
        repo.DeleteDockItem(b);
        Assert.Equal(new[] { first, a, stack }, repo.GetDockItems().Select(d => d.Id));
        Assert.Equal("Alpha", repo.GetDockItems().Single(d => d.Id == a).Alias);
    }

    [Fact]
    public void DefaultStacks_AreSeededOnce_InOneTransaction()
    {
        var repo = new SqliteRepository(Path.Combine(_sb.Root, "db", "deskvault.db"));
        var defaults = new[]
        {
            new DockItem { Kind = DockItemKind.TabStack, TabId = 3 },
            new DockItem { Kind = DockItemKind.FolderStack, Path = @"C:\Downloads" },
        };
        var commits = repo.CommittedTransactions;
        Assert.True(repo.EnsureDefaultDockItems(defaults));
        Assert.Equal(commits + 1, repo.CommittedTransactions);
        Assert.Equal(2, repo.GetDockItems().Count);
        foreach (var d in repo.GetDockItems()) repo.DeleteDockItem(d.Id);
        Assert.False(repo.EnsureDefaultDockItems(defaults));
        Assert.Empty(repo.GetDockItems());
    }

    [Fact]
    public void DockItems_TravelWithABackup()
    {
        var src = new SqliteRepository(Path.Combine(_sb.Root, "src", "deskvault.db"));
        src.InsertDockItem(new DockItem { Path = @"C:\Tools\putty.exe", Alias = "PuTTY" });
        src.InsertDockItem(new DockItem { Kind = DockItemKind.TabStack, TabId = 12 });
        var file = Path.Combine(_sb.Root, "copy.db");
        src.BackupTo(file);

        var live = new SqliteRepository(Path.Combine(_sb.Root, "live", "deskvault.db"));
        live.InsertDockItem(new DockItem { Path = @"C:\old.exe" });
        var heard = false;
        live.DockChanged += (_, _) => heard = true;
        live.RestoreFrom(file);
        Assert.True(heard);
        Assert.Equal(new[] { @"C:\Tools\putty.exe", "" }, live.GetDockItems().Select(d => d.Path));
        Assert.Equal(12, live.GetDockItems()[1].TabId);
    }

    [Fact]
    public void TabStacks_GoWithTheirTab_OrBox()
    {
        var repo = new SqliteRepository(Path.Combine(_sb.Root, "db", "deskvault.db"));
        var box = repo.InsertBox(new ShelfBox { Name = "Box", Width = 300, Height = 200 });
        var keep = repo.InsertTab(new ShelfTab { BoxId = box, Name = "Keep" });
        var gone = repo.InsertTab(new ShelfTab { BoxId = box, Name = "Gone" });
        var other = repo.InsertBox(new ShelfBox { Name = "Other", Width = 300, Height = 200 });
        var otherTab = repo.InsertTab(new ShelfTab { BoxId = other, Name = "Other tab" });
        var folder = repo.InsertDockItem(new DockItem { Kind = DockItemKind.FolderStack, Path = @"C:\Downloads" });
        repo.InsertDockItem(new DockItem { Kind = DockItemKind.TabStack, TabId = keep });
        repo.InsertDockItem(new DockItem { Kind = DockItemKind.TabStack, TabId = gone });
        repo.InsertDockItem(new DockItem { Kind = DockItemKind.TabStack, TabId = otherTab });
        var dockChanges = 0;
        repo.DockChanged += (_, _) => dockChanges++;

        repo.DeleteTab(gone);
        Assert.Equal(1, dockChanges);
        Assert.DoesNotContain(repo.GetDockItems(), d => d.TabId == gone);

        repo.DeleteBox(other);
        Assert.Equal(2, dockChanges);
        Assert.Equal(new[] { folder, repo.GetDockItems()[1].Id }, repo.GetDockItems().Select(d => d.Id));
        Assert.Equal(keep, repo.GetDockItems()[1].TabId);

        // Deleting a tab that no stack shows does not touch the dock.
        repo.DeleteTab(repo.InsertTab(new ShelfTab { BoxId = box, Name = "Plain" }));
        Assert.Equal(2, dockChanges);
    }

    [Fact]
    public void DockSettings_AreRepairedWhenDamaged()
    {
        var s = JsonSerializer.Deserialize<AppSettings>(
            @"{ ""DockEnabled"": true, ""DockEdge"": 9, ""DockStyle"": -1, ""DockVisibility"": 7, ""DockMonitor"": 5,
                ""DockIconSize"": 500, ""DockMagnification"": ""NaN"", ""DockOpacity"": 0.01, ""HotkeyLaunchpad"": null }",
            new JsonSerializerOptions(JsonDefaults.Options) { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals })!.Normalize();
        Assert.True(s.DockEnabled);
        Assert.Equal((DockEdge.Bottom, DockStyle.Glass, DockVisibility.SmartHide, DockMonitorMode.Primary), (s.DockEdge, s.DockStyle, s.DockVisibility, s.DockMonitor));
        Assert.Equal((64d, 1.45, 0.4, "Alt+L"), (s.DockIconSize, s.DockMagnification, s.DockOpacity, s.HotkeyLaunchpad));
        var clone = s.Clone();
        Assert.Equal(s.DockIconSize, clone.DockIconSize);
    }
}
