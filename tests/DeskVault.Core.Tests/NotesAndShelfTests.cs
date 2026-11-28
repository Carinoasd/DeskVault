using System.IO.Compression;
using DeskVault.Core.DropShelf;
using DeskVault.Core.Layout;
using DeskVault.Core.Models;
using DeskVault.Core.Notes;
using DeskVault.Core.Rules;

namespace DeskVault.Core.Tests;

public class CountdownTests
{
    private static readonly DateTime Today = new(2025, 1, 10);

    [Theory]
    [InlineData(30, CountdownSeverity.Normal)]
    [InlineData(7, CountdownSeverity.Warning)]
    [InlineData(4, CountdownSeverity.Warning)]
    [InlineData(3, CountdownSeverity.Critical)]
    [InlineData(0, CountdownSeverity.Critical)]
    [InlineData(-5, CountdownSeverity.Critical)]
    public void Severity_Thresholds(int days, CountdownSeverity expected)
    {
        var item = new CountdownItem { TargetDate = Today.AddDays(days) };
        Assert.Equal(days, CountdownCalculator.DaysRemaining(item, Today));
        Assert.Equal(expected, CountdownCalculator.Severity(item, Today));
    }

    [Fact]
    public void Monthly_KeepsAnchorDayAcrossShortMonths()
    {
        var item = new CountdownItem { TargetDate = new DateTime(2025, 1, 31), Recurrence = Recurrence.Monthly, AnchorDay = 31 };
        CountdownCalculator.Complete(item, new DateTime(2025, 1, 30));
        Assert.Equal(new DateTime(2025, 2, 28), item.TargetDate);
        CountdownCalculator.Complete(item, new DateTime(2025, 2, 27));
        Assert.Equal(new DateTime(2025, 3, 31), item.TargetDate);
        Assert.False(item.IsCompleted);
    }

    [Fact]
    public void Yearly_HandlesLeapDay()
    {
        var item = new CountdownItem { TargetDate = new DateTime(2024, 2, 29), Recurrence = Recurrence.Yearly };
        CountdownCalculator.Complete(item, new DateTime(2024, 2, 28));
        Assert.Equal(new DateTime(2025, 2, 28), item.TargetDate);
        Assert.Equal(29, item.AnchorDay);
        CountdownCalculator.Complete(item, new DateTime(2025, 2, 1));
        Assert.Equal(new DateTime(2026, 2, 28), item.TargetDate);
    }

    [Fact]
    public void Complete_OverdueRecurringItem_RollsPastToday()
    {
        var item = new CountdownItem { TargetDate = new DateTime(2024, 10, 5), Recurrence = Recurrence.Monthly };
        CountdownCalculator.Complete(item, Today);
        Assert.Equal(new DateTime(2025, 2, 5), item.TargetDate);
    }

    [Fact]
    public void Complete_OnceItem_IsMarkedDone()
    {
        var item = new CountdownItem { TargetDate = Today.AddDays(2), Recurrence = Recurrence.Once };
        CountdownCalculator.Complete(item, Today);
        Assert.True(item.IsCompleted);
        Assert.Equal(Today, item.LastCompletedAt);
    }

    [Fact]
    public void Progress_ForMonthlyPeriod()
    {
        var item = new CountdownItem { TargetDate = new DateTime(2025, 2, 1), Recurrence = Recurrence.Monthly };
        Assert.Equal(0, CountdownCalculator.Progress(item, new DateTime(2025, 1, 1)), 3);
        Assert.InRange(CountdownCalculator.Progress(item, new DateTime(2025, 1, 16)), 0.45, 0.55);
        Assert.Equal(1, CountdownCalculator.Progress(item, new DateTime(2025, 3, 1)), 3);
    }

    [Fact]
    public void DueSoon_ListsWarningAndOverdueOnly()
    {
        var items = new[]
        {
            new CountdownItem { Title = "far", TargetDate = Today.AddDays(40) },
            new CountdownItem { Title = "soon", TargetDate = Today.AddDays(5) },
            new CountdownItem { Title = "late", TargetDate = Today.AddDays(-1) },
            new CountdownItem { Title = "done", TargetDate = Today, IsCompleted = true },
        };
        Assert.Equal(new[] { "late", "soon" }, CountdownCalculator.DueSoon(items, Today).Select(i => i.Title));
    }

    [Fact]
    public void Checklist_ToggleAndCleanup()
    {
        var items = new List<ChecklistItem> { new() { Id = 1, Text = "a" }, new() { Id = 2, Text = "b" } };
        ChecklistOps.Toggle(items[0], true, Today);
        Assert.Equal(Today, items[0].DoneAt);
        Assert.Equal(new long[] { 1 }, ChecklistOps.CompletedIds(items));
        ChecklistOps.Toggle(items[0], false, Today);
        Assert.Null(items[0].DoneAt);
    }
}

public class DropShelfTests : IDisposable
{
    private readonly Sandbox _sb = new();
    public void Dispose() => _sb.Dispose();

    [Fact]
    public void Queue_KeepsReferencesOnly_AndDedupes()
    {
        var a = _sb.File(@"x\a.txt", "12345");
        var b = _sb.File(@"y\b.png", "123");
        var dir = _sb.Dir("folder");
        _sb.File(@"folder\in.txt", "1234567890");
        var q = new DropShelfQueue();
        var changes = 0;
        q.Changed += (_, _) => changes++;
        Assert.Equal(3, q.Add(new[] { a, b, dir, a.ToUpperInvariant(), Path.Combine(_sb.Root, "missing.txt") }));
        Assert.Equal(3, q.Count);
        Assert.Equal(18, q.TotalSize);
        Assert.True(File.Exists(a));
        Assert.True(q.Remove(b));
        Assert.Equal(2, q.Count);
        File.Delete(a);
        Assert.Equal(1, q.Prune());
        q.Clear();
        Assert.Equal(0, q.Count);
        Assert.True(changes >= 4);
    }

    [Fact]
    public void ZipPackager_PacksFilesAndFolders_WithUniqueNames()
    {
        var a1 = _sb.File(@"one\同名.txt", "first");
        var a2 = _sb.File(@"two\同名.txt", "second");
        var dir = _sb.Dir("proj");
        _sb.File(@"proj\sub\deep.cfg", "cfg");
        var outDir = _sb.Dir("out");
        var zip = ZipPackager.CreateZip(new[] { a1, a2, dir }, outDir, "pack.zip");
        Assert.True(File.Exists(a1) && File.Exists(a2));
        using var archive = ZipFile.OpenRead(zip);
        var names = archive.Entries.Select(e => e.FullName).OrderBy(n => n).ToList();
        Assert.Contains("同名.txt", names);
        Assert.Contains("同名 (2).txt", names);
        Assert.Contains("proj/sub/deep.cfg", names);
        using var reader = new StreamReader(archive.GetEntry("同名 (2).txt")!.Open());
        Assert.Equal("second", reader.ReadToEnd());

        var second = ZipPackager.CreateZip(new[] { a1 }, outDir, "pack.zip");
        Assert.EndsWith("pack (2).zip", second);
    }
}

public class LayoutTests
{
    private static readonly PixelRect Work = new(0, 0, 1920, 1040);

    [Fact]
    public void SnapMove_RoundsToGrid()
    {
        var r = SnapCalculator.SnapMove(new PixelRect(203, 117, 300, 300), Array.Empty<PixelRect>(), Work);
        Assert.Equal(200, r.X);
        Assert.Equal(120, r.Y);
    }

    [Fact]
    public void SnapMove_MagnetsToNeighbourEdges()
    {
        var other = new PixelRect(500, 100, 300, 300);
        var r = SnapCalculator.SnapMove(new PixelRect(806, 105, 200, 200), new[] { other }, Work);
        Assert.Equal(800, r.X);
        Assert.Equal(100, r.Y);
        var edge = SnapCalculator.SnapMove(new PixelRect(5, 1040 - 205, 200, 200), Array.Empty<PixelRect>(), Work);
        Assert.Equal(0, edge.X);
        Assert.Equal(840, edge.Y);
    }

    [Fact]
    public void SnapResize_RespectsMinimumAndGrid()
    {
        var r = SnapCalculator.SnapResize(new PixelRect(0, 0, 50, 10), Array.Empty<PixelRect>(), Work);
        Assert.Equal(160, r.Width);
        Assert.Equal(32, r.Height);
        var g = SnapCalculator.SnapResize(new PixelRect(100, 100, 333, 333), Array.Empty<PixelRect>(), Work);
        Assert.Equal(336, g.Width);
    }

    [Fact]
    public void SnapEdges_ResizeFromLeftAndTop_KeepsOppositeEdges()
    {
        var neighbour = new PixelRect(100, 100, 200, 200);
        var r = SnapCalculator.SnapEdges(new PixelRect(306, 213, 400, 300), left: true, top: true, right: false, bottom: false,
            new[] { neighbour }, Work);
        Assert.Equal(300, r.Left);
        Assert.Equal(216, r.Top);
        Assert.Equal(706, r.Right);
        Assert.Equal(513, r.Bottom);
        var min = SnapCalculator.SnapEdges(new PixelRect(500, 500, 20, 20), left: true, top: false, right: false, bottom: true,
            Array.Empty<PixelRect>(), Work, minWidth: 180, minHeight: 120);
        Assert.Equal(180, min.Width);
        Assert.Equal(520, min.Right);
        Assert.Equal(120, min.Height);
    }

    [Fact]
    public void Clamp_PullsWindowsFromUnpluggedMonitorToPrimary()
    {
        var primary = new MonitorDescriptor("P", new PixelRect(0, 0, 1920, 1080), Work, true, 1);
        var onSecond = new PixelRect(2500, 300, 400, 500);
        var r = ScreenClamp.Clamp(onSecond, new[] { primary });
        Assert.Equal(1520, r.X);
        Assert.Equal(300, r.Y);
        Assert.True(ScreenClamp.IsFullyInside(r, new[] { primary }));
        var huge = ScreenClamp.FitInto(new PixelRect(-50, -50, 5000, 5000), Work);
        Assert.Equal(Work, huge);
    }

    [Fact]
    public void Clamp_KeepsWindowOnMonitorItMostlyCovers()
    {
        var p = new MonitorDescriptor("P", new PixelRect(0, 0, 1920, 1080), Work, true, 1);
        var s = new MonitorDescriptor("S", new PixelRect(1920, 0, 2560, 1440), new PixelRect(1920, 0, 2560, 1400), false, 1.5);
        var r = ScreenClamp.Clamp(new PixelRect(4200, 100, 400, 400), new[] { p, s });
        Assert.Equal(4080, r.X);
        Assert.NotEqual(ScreenClamp.Signature(new[] { p }), ScreenClamp.Signature(new[] { p, s }));
        Assert.Equal(ScreenClamp.Signature(new[] { s, p }), ScreenClamp.Signature(new[] { p, s }));
    }

    [Theory]
    [InlineData(ShelfLayoutStyle.LeftTabbed, 1)]
    [InlineData(ShelfLayoutStyle.TwoColumn, 4)]
    [InlineData(ShelfLayoutStyle.SlimStrip, 3)]
    [InlineData(ShelfLayoutStyle.Symmetric, 4)]
    [InlineData(ShelfLayoutStyle.Free, 2)]
    public void StyleGeometry_StaysInsideWorkArea(ShelfLayoutStyle style, int count)
    {
        var rects = LayoutStyleGeometry.Compute(style, count, Work, 1);
        Assert.Equal(count, rects.Count);
        Assert.All(rects, r => Assert.True(r.Bounds.Left >= Work.Left && r.Bounds.Right <= Work.Right && r.Bounds.Top >= Work.Top));
        if (style == ShelfLayoutStyle.SlimStrip) Assert.All(rects, r => Assert.True(r.Collapsed && r.AutoCollapse));
        if (style == ShelfLayoutStyle.Symmetric) Assert.Contains(rects, r => r.Bounds.Right > 1800);
    }
}

public class CategorizerTests : IDisposable
{
    private readonly Sandbox _sb = new();
    public void Dispose() => _sb.Dispose();

    [Theory]
    [InlineData("PuTTY.lnk", AutoCategorizer.Remote)]
    [InlineData("WinSCP.lnk", AutoCategorizer.Remote)]
    [InlineData("office-server.rdp", AutoCategorizer.Remote)]
    [InlineData("Best Trace.lnk", AutoCategorizer.Remote)]
    [InlineData("Rufus 4.5.exe", AutoCategorizer.Hardware)]
    [InlineData("Dism++x64.exe", AutoCategorizer.Hardware)]
    [InlineData("AS SSD Benchmark.lnk", AutoCategorizer.Hardware)]
    [InlineData("Visual Studio Code.lnk", AutoCategorizer.Dev)]
    [InlineData("Adobe Photoshop 2024.lnk", AutoCategorizer.Dev)]
    [InlineData("微信.lnk", AutoCategorizer.Daily)]
    [InlineData("Microsoft Edge.lnk", AutoCategorizer.Daily)]
    [InlineData("QQ.lnk", AutoCategorizer.Daily)]
    public void Keywords_MapToCategories(string name, string expected) => Assert.Equal(expected, AutoCategorizer.MatchCategory(name));

    [Theory]
    [InlineData("Knowledge Base.lnk")]
    [InlineData("Unicode Table.lnk")]
    public void ShortKeywords_NeedWordStart(string name) => Assert.Null(AutoCategorizer.MatchCategory(name));

    [Fact]
    public void Categorize_SplitsToolsFoldersAndLooseFiles()
    {
        var desk = _sb.Dir("Desktop");
        var putty = _sb.File(@"Desktop\putty.exe");
        var unknown = _sb.File(@"Desktop\MyTool.lnk");
        var doc = _sb.File(@"Desktop\draft.docx");
        var dir = _sb.Dir("Desktop", "Projects");
        _sb.File(@"Desktop\desktop.ini");
        _sb.File(@"Desktop\dl.crdownload");
        var entries = AutoCategorizer.Categorize(AutoCategorizer.ScanDesktopEntries(new[] { desk }));
        Assert.Equal(4, entries.Count);
        Assert.Equal(AutoCategorizer.Remote, entries.Single(e => e.Path == putty).CategoryKey);
        Assert.Equal(AutoCategorizer.Common, entries.Single(e => e.Path == unknown).CategoryKey);
        Assert.Equal(AutoCategorizer.Inbox, entries.Single(e => e.Path == doc).CategoryKey);
        Assert.True(entries.Single(e => e.Path == dir).IsDirectory);
    }
}
