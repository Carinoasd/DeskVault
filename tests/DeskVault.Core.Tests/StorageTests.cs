using DeskVault.Core.Engine;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Layout;
using DeskVault.Core.Models;
using DeskVault.Core.Rules;
using DeskVault.Core.Storage;

namespace DeskVault.Core.Tests;

public class StorageTests : IDisposable
{
    private readonly Sandbox _sb = new();
    private readonly SqliteRepository _repo;

    public StorageTests() => _repo = new SqliteRepository(Path.Combine(_sb.Root, "s.db"));

    public void Dispose() => _sb.Dispose();

    [Fact]
    public void Schema_IsAtCurrentVersion_AndReopenable()
    {
        var again = new SqliteRepository(_repo.DatabasePath);
        Assert.Empty(again.GetBoxes());
    }

    [Fact]
    public void Settings_RoundTrip()
    {
        var s = _repo.LoadSettings();
        Assert.Equal(TidyMode.Suggest, s.TidyMode);
        Assert.Equal(ThemeMode.Light, s.Theme);
        s.Language = "zh-CN";
        s.TidyMode = TidyMode.Auto;
        s.PinnedPaths.Add(@"C:\x");
        _repo.SaveSettings(s);
        var back = _repo.LoadSettings();
        Assert.Equal("zh-CN", back.Language);
        Assert.Equal(TidyMode.Auto, back.TidyMode);
        Assert.Single(back.PinnedPaths);
    }

    [Fact]
    public void Boxes_Tabs_Items_Crud()
    {
        var changed = 0;
        _repo.ShelvesChanged += (_, _) => changed++;
        var box = new ShelfBox { Name = "工具", Mode = BoxMode.Virtual };
        _repo.InsertBox(box);
        var t1 = new ShelfTab { BoxId = box.Id, Name = "常用" };
        var t2 = new ShelfTab { BoxId = box.Id, Name = "網管" };
        _repo.InsertTab(t1);
        _repo.InsertTab(t2);
        Assert.Equal(2, _repo.AddPathsToTab(t1.Id, new[] { @"C:\a.exe", @"C:\b.lnk", @"c:\A.EXE" }));
        var items = _repo.GetItems(t1.Id);
        Assert.Equal(2, items.Count);
        items[0].RunAsAdmin = true;
        items[0].CustomOpener = @"C:\notepad.exe";
        _repo.UpdateItem(items[0]);
        Assert.True(_repo.GetItem(items[0].Id)!.RunAsAdmin);

        _repo.MoveItemToTab(items[1].Id, t2.Id);
        Assert.Single(_repo.GetItems(t1.Id));
        Assert.Single(_repo.GetItems(t2.Id));
        _repo.ReorderTabs(new[] { t2.Id, t1.Id });
        Assert.Equal(t2.Id, _repo.GetTabs(box.Id)[0].Id);

        _repo.UpdateBoxGeometry(box.Id, new PixelRect(10, 20, 300, 400), collapsed: true);
        var stored = _repo.GetBox(box.Id)!;
        Assert.Equal(10, stored.X);
        Assert.True(stored.IsCollapsed);

        _repo.DeleteBox(box.Id);
        Assert.Empty(_repo.GetBoxes());
        Assert.Empty(_repo.GetAllItems());
        Assert.True(changed > 3);
    }

    [Fact]
    public void Relink_UpdatesExactAndNestedPaths()
    {
        var box = new ShelfBox { Name = "b" };
        _repo.InsertBox(box);
        var tab = new ShelfTab { BoxId = box.Id, Name = "t" };
        _repo.InsertTab(tab);
        _repo.AddPathsToTab(tab.Id, new[] { @"C:\Old", @"C:\Old\in.txt", @"C:\Older\x.txt" });
        _repo.Relink(@"C:\Old", @"D:\New");
        var paths = _repo.GetItems(tab.Id).Select(i => i.Path).OrderBy(p => p).ToList();
        Assert.Equal(new[] { @"C:\Older\x.txt", @"D:\New", @"D:\New\in.txt" }, paths);
    }

    [Fact]
    public void Notes_Checklist_Countdowns_Persist()
    {
        var note = new StickyNote { Title = "伺服器與續費", BodyText = "memo" };
        _repo.InsertNote(note);
        var c = new ChecklistItem { NoteId = note.Id, Text = "備份" };
        _repo.InsertChecklistItem(c);
        c.IsDone = true;
        c.DoneAt = DateTime.Now;
        _repo.UpdateChecklistItem(c);
        _repo.InsertChecklistItem(new ChecklistItem { NoteId = note.Id, Text = "續約" });
        Assert.Equal(1, _repo.DeleteCompletedChecklist(note.Id));
        Assert.Single(_repo.GetChecklist(note.Id));

        var cd = new CountdownItem { NoteId = note.Id, Title = "VPS", TargetDate = new DateTime(2025, 1, 31), Recurrence = Recurrence.Monthly, Memo = "$5" };
        _repo.InsertCountdown(cd);
        Assert.Equal(31, cd.AnchorDay);
        Notes.CountdownCalculator.Complete(cd, new DateTime(2025, 1, 30));
        _repo.UpdateCountdown(cd);
        var back = _repo.GetCountdowns(note.Id).Single();
        Assert.Equal(new DateTime(2025, 2, 28), back.TargetDate);
        Assert.Equal("$5", back.Memo);
        Assert.Single(_repo.GetAllCountdowns());

        _repo.DeleteNote(note.Id);
        Assert.Empty(_repo.GetNotes());
        Assert.Empty(_repo.GetAllCountdowns());
    }

    [Fact]
    public void Rules_SeedOnce_AndReplace()
    {
        _repo.EnsureDefaultRules();
        var rules = _repo.GetRules();
        Assert.Equal(5, rules.Count);
        Assert.Equal(DefaultRulePresets.ImagesKey, rules[0].PresetKey);
        Assert.Equal(2, rules[0].Conditions.Count);
        _repo.DeleteRule(rules[0].Id);
        _repo.EnsureDefaultRules();
        Assert.Equal(4, _repo.GetRules().Count);
        rules[1].Name = "renamed";
        _repo.UpdateRule(rules[1]);
        Assert.Equal("renamed", _repo.GetRules().First(r => r.Id == rules[1].Id).Name);
        _repo.ReplaceRules(DefaultRulePresets.Create("en"));
        Assert.Equal("Screenshots & Images", _repo.GetRules()[0].Name);
    }

    [Fact]
    public void History_And_ArchivedPaths()
    {
        var batch = new HistoryBatch
        {
            Source = HistorySource.ManualTidy, Description = "d",
            Entries =
            {
                new HistoryEntry { Op = HistoryOp.Move, SourcePath = @"C:\a", DestPath = @"D:\a", Status = HistoryEntryStatus.Done },
                new HistoryEntry { Op = HistoryOp.Recycle, SourcePath = @"C:\b", Status = HistoryEntryStatus.Done },
                new HistoryEntry { Op = HistoryOp.Move, SourcePath = @"C:\c", DestPath = @"D:\c", Status = HistoryEntryStatus.Skipped },
            },
        };
        _repo.SaveBatch(batch);
        Assert.True(batch.Id > 0);
        Assert.All(batch.Entries, e => Assert.True(e.Id > 0));
        Assert.Equal(new[] { @"D:\a" }, _repo.GetArchivedPaths());
        var e0 = _repo.GetEntry(batch.Entries[0].Id)!;
        e0.Status = HistoryEntryStatus.Undone;
        _repo.UpdateEntry(e0);
        Assert.Empty(_repo.GetArchivedPaths());
        Assert.Single(_repo.GetBatches());
        _repo.ClearHistory();
        Assert.Empty(_repo.GetBatches());
    }

    [Fact]
    public void Snapshots_Usage_DropShelf()
    {
        var snap = new LayoutSnapshot { Name = "雙螢幕", MonitorSignature = "sig", Placements = { new WindowPlacement { Kind = "box", Id = 3, X = 5 } } };
        _repo.InsertSnapshot(snap);
        Assert.Equal(5, _repo.FindSnapshotForSignature("sig")!.Placements[0].X);
        Assert.Null(_repo.FindSnapshotForSignature("other"));
        _repo.DeleteSnapshot(snap.Id);
        Assert.Empty(_repo.GetSnapshots());

        _repo.RecordUsage(@"C:\x.exe", DateTime.Now);
        _repo.RecordUsage(@"c:\X.EXE", DateTime.Now);
        Assert.Equal(2, _repo.GetAllUsage()[@"C:\x.exe"].Count);

        _repo.SaveDropShelfPaths(new[] { @"C:\1", @"C:\2", @"c:\1" });
        Assert.Equal(new[] { @"C:\1", @"C:\2" }, _repo.GetDropShelfPaths());
    }
}

public class CoordinatorAndArrangementTests : IDisposable
{
    private readonly Sandbox _sb = new();
    private readonly SqliteRepository _repo;
    private readonly AppSettings _settings;
    private readonly TidyCoordinator _coordinator;
    private readonly string _desk;

    public CoordinatorAndArrangementTests()
    {
        _repo = new SqliteRepository(Path.Combine(_sb.Root, "c.db"));
        _desk = _sb.Dir("Desktop");
        _settings = new AppSettings { ArchiveRoot = Path.Combine(_sb.Root, "Archive"), WatchFolders = { _desk } };
        var exec = new TidyExecutor(_repo, new SandboxRecycleBin(_sb.Dir("_bin")), new NeverLocked(), _repo);
        _coordinator = new TidyCoordinator(exec, () => _settings, () => DefaultRulePresets.Create("zh-TW"), () => Array.Empty<string>());
    }

    public void Dispose() => _sb.Dispose();

    [Fact]
    public void SuggestMode_NeverMovesFiles_AndFlagsNewSuggestions()
    {
        var f = _sb.File(@"Desktop\a.pdf", ageDays: 10);
        var r1 = _coordinator.RunCycle();
        Assert.Equal(TidyCycleKind.Suggestion, r1.Kind);
        Assert.True(r1.IsNewSuggestion);
        Assert.True(File.Exists(f));
        var r2 = _coordinator.RunCycle();
        Assert.False(r2.IsNewSuggestion);
        _sb.File(@"Desktop\b.pdf", ageDays: 10);
        Assert.True(_coordinator.RunCycle().IsNewSuggestion);
    }

    [Fact]
    public void AutoMode_ExecutesWithHistory()
    {
        _settings.TidyMode = TidyMode.Auto;
        var f = _sb.File(@"Desktop\a.pdf", ageDays: 10);
        var r = _coordinator.RunCycle();
        Assert.Equal(TidyCycleKind.AutoExecuted, r.Kind);
        Assert.False(File.Exists(f));
        Assert.NotNull(_repo.GetBatch(r.Batch!.Id));
    }

    [Fact]
    public void ManualMode_Paused_Disabled_AreIdle()
    {
        _sb.File(@"Desktop\a.pdf", ageDays: 10);
        _settings.TidyMode = TidyMode.Manual;
        Assert.Equal(TidyCycleKind.Idle, _coordinator.RunCycle().Kind);
        _settings.TidyMode = TidyMode.Auto;
        _settings.TidyPausedUntil = DateTime.Now.AddHours(1);
        Assert.Equal(TidyCycleKind.Idle, _coordinator.RunCycle().Kind);
        _settings.TidyPausedUntil = null;
        _settings.TidyEnabled = false;
        Assert.Equal(TidyCycleKind.Idle, _coordinator.RunCycle().Kind);
        Assert.Single(_coordinator.Preview(applyCooldown: true));
    }

    [Fact]
    public void PublicDesktop_IsNeverAWatchRoot()
    {
        var pub = Environment.GetEnvironmentVariable("DESKVAULT_PUBLIC_DESKTOP")!;
        Directory.CreateDirectory(pub);
        _settings.WatchFolders.Add(pub);
        Assert.DoesNotContain(_coordinator.GetWatchRoots(), r => DataPaths.PathEquals(r, pub));
    }

    [Fact]
    public void Arrangement_MergeAndSplitBoxes()
    {
        var svc = new ShelfArrangementService(_repo);
        var a = svc.CreateBox("A", "常用");
        var b = svc.CreateBox("B", "網管");
        _repo.AddPathsToTab(a.ActiveTabId, new[] { @"C:\1.exe" });
        _repo.AddPathsToTab(b.ActiveTabId, new[] { @"C:\2.exe" });
        var work = new PixelRect(0, 0, 1920, 1040);
        svc.ApplyStyle(ShelfLayoutStyle.LeftTabbed, work, 1);
        var boxes = _repo.GetBoxes();
        Assert.Single(boxes);
        Assert.Equal(2, _repo.GetTabs(boxes[0].Id).Count);
        Assert.Equal(2, _repo.GetAllItems().Count);

        svc.ApplyStyle(ShelfLayoutStyle.Symmetric, work, 1);
        boxes = _repo.GetBoxes();
        Assert.Equal(2, boxes.Count);
        Assert.All(boxes, bx => Assert.Single(_repo.GetTabs(bx.Id)));
        Assert.Contains(boxes, bx => bx.X > 1000);
    }

    [Fact]
    public void Arrangement_AppliesCategorization()
    {
        var svc = new ShelfArrangementService(_repo);
        var entries = new[]
        {
            new CategorizedEntry(@"C:\putty.exe", AutoCategorizer.Remote, true, false),
            new CategorizedEntry(@"C:\rufus.exe", AutoCategorizer.Hardware, true, false),
            new CategorizedEntry(@"C:\other.lnk", AutoCategorizer.Common, true, false),
        };
        var boxes = svc.ApplyCategorization(entries, singleBox: true, new PixelRect(0, 0, 1920, 1040), 1);
        var box = Assert.Single(boxes);
        var tabs = _repo.GetTabs(box.Id);
        Assert.Equal(new[] { "常用", "遠端 & 網管", "硬體 & 系統工具" }, tabs.Select(t => t.Name));
        svc.ApplyCategorization(entries, singleBox: true, new PixelRect(0, 0, 1920, 1040), 1);
        Assert.Equal(3, _repo.GetAllItems().Count);

        var multi = svc.ApplyCategorization(entries, singleBox: false, new PixelRect(0, 0, 1920, 1040), 1);
        Assert.Equal(3, multi.Count);
    }
}
