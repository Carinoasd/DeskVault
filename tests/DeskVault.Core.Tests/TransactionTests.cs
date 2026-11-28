using DeskVault.Core.Engine;
using DeskVault.Core.Layout;
using DeskVault.Core.Models;
using DeskVault.Core.Rules;
using DeskVault.Core.Shelves;
using DeskVault.Core.Storage;

namespace DeskVault.Core.Tests;

/// <summary>
/// Multi-row writes are one SQLite transaction (one disk sync, all or nothing, one change notification): dropping
/// many files on a box, desktop intake bursts, colouring / removing / moving selections, smart categorisation,
/// layout styles, folder renames, history clean-up, the clipboard, and the tidy engine's shelf references.
/// </summary>
public class TransactionTests : IDisposable
{
    private readonly Sandbox _sb = new();
    private readonly SqliteRepository _repo;
    private int _shelvesChanged;

    public TransactionTests()
    {
        _repo = new SqliteRepository(Path.Combine(_sb.Dir("db"), "tx.db"));
        _repo.ShelvesChanged += (_, _) => _shelvesChanged++;
    }

    public void Dispose() => _sb.Dispose();

    private (ShelfBox Box, ShelfTab Tab) NewBox(string name = "Tools")
    {
        var box = new ShelfBox { Name = name };
        _repo.InsertBox(box);
        var tab = new ShelfTab { BoxId = box.Id, Name = "All" };
        _repo.InsertTab(tab);
        box.ActiveTabId = tab.Id;
        _repo.UpdateBox(box);
        return (box, tab);
    }

    /// <summary>Runs <paramref name="action"/> and returns the transactions it committed and the reloads it caused.</summary>
    private (long Commits, int Reloads) Measure(Action action)
    {
        var commits = _repo.CommittedTransactions;
        var reloads = _shelvesChanged;
        action();
        return (_repo.CommittedTransactions - commits, _shelvesChanged - reloads);
    }

    private static List<string> Paths(int n, string folder = @"C:\Desk") => Enumerable.Range(0, n).Select(i => Path.Combine(folder, $"file {i:D3}.pdf")).ToList();

    [Fact]
    public void DroppingManyFiles_IsOneTransaction_WithContiguousOrder()
    {
        var (_, tab) = NewBox();
        var (commits, reloads) = Measure(() => Assert.Equal(500, _repo.AddPathsToTab(tab.Id, Paths(500))));
        Assert.Equal((1L, 1), (commits, reloads));
        var items = _repo.GetItems(tab.Id);
        // Each row read the rows written before it inside the transaction: 1..500, no duplicates.
        Assert.Equal(Enumerable.Range(1, 500), items.Select(i => i.SortOrder));
        Assert.Equal(Paths(500), items.Select(i => i.Path));

        // A second drop with duplicates: only the new paths are added, still one transaction.
        (commits, reloads) = Measure(() => Assert.Equal(10, _repo.AddPathsToTab(tab.Id, Paths(510).Skip(495))));
        Assert.Equal((1L, 1), (commits, reloads));
        Assert.Equal(510, _repo.GetItems(tab.Id).Count);
    }

    [Fact]
    public void DroppingAtAPosition_IsOneTransaction_AndKeepsTheGap()
    {
        var (_, tab) = NewBox();
        _repo.AddPathsToTab(tab.Id, new[] { @"C:\a.exe", @"C:\b.exe", @"C:\c.exe" });
        var dropped = Paths(100).Append(@"C:\c.exe").ToList();
        var (commits, reloads) = Measure(() => Assert.Equal(100, _repo.AddPathsToTabAt(tab.Id, dropped, gap: 1)));
        Assert.Equal((1L, 1), (commits, reloads));
        var order = _repo.GetItems(tab.Id).Select(i => i.Path).ToList();
        Assert.Equal(@"C:\a.exe", order[0]);
        Assert.Equal(Paths(100), order.Skip(1).Take(100));
        Assert.Equal(new[] { @"C:\c.exe", @"C:\b.exe" }, order.Skip(101));
    }

    [Fact]
    public void Selections_AreColouredMovedCopiedAndRemoved_InOneTransactionEach()
    {
        var (_, source) = NewBox("Source");
        var (_, target) = NewBox("Target");
        _repo.AddPathsToTab(source.Id, Paths(60));
        var ids = _repo.GetItems(source.Id).Select(i => i.Id).ToList();

        Assert.Equal((1L, 1), Measure(() => _repo.SetItemsColor(ids.Take(30).ToList(), ItemColor.Green)));
        Assert.Equal((1L, 1), Measure(() => _repo.PlaceItems(target.Id, ids.Take(20).ToList(), 0)));
        Assert.Equal((1L, 1), Measure(() => _repo.PlaceItems(target.Id, ids.Skip(20).Take(20).ToList(), 0, copy: true)));
        Assert.Equal((1L, 1), Measure(() => _repo.DeleteItems(ids.Skip(40).ToList())));

        Assert.Equal(40, _repo.GetItems(target.Id).Count);
        Assert.Equal(20, _repo.GetItems(source.Id).Count);
        // Moved items keep their colour, and so do copies.
        Assert.Equal(30, _repo.GetItems(target.Id).Count(i => i.Color == ItemColor.Green));
        Assert.Equal((1L, 1), Measure(() => _repo.MoveItemToTab(_repo.GetItems(source.Id)[0].Id, target.Id)));
    }

    [Fact]
    public void DesktopIntakeBurst_IsOneTransaction_WithBadges()
    {
        NewBox("Desktop");
        var categories = AutoCategorizer.CategoryOrder.Take(4).ToList();
        var decisions = Enumerable.Range(0, 40).Select(i => new IntakeDecision($@"C:\Desk\new {i}.lnk", categories[i % categories.Count])).ToList();
        Dictionary<long, int> added = new();
        var (commits, reloads) = Measure(() => added = _repo.IntakeIntoShelves(decisions));
        Assert.Equal((1L, 1), (commits, reloads));
        Assert.Equal(40, added.Values.Sum());
        Assert.All(added, kv => Assert.Equal(kv.Value, _repo.GetAllTabs().Single(t => t.Id == kv.Key).UnreadCount));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SmartCategorisation_IsOneTransaction(bool singleBox)
    {
        var categories = AutoCategorizer.CategoryOrder.Take(5).ToList();
        var entries = Enumerable.Range(0, 50).Select(i => new CategorizedEntry($@"C:\Desk\tool {i}.lnk", categories[i % 5], true, false)).ToList();
        IReadOnlyList<ShelfBox> boxes = Array.Empty<ShelfBox>();
        var (commits, reloads) = Measure(() => boxes = new ShelfArrangementService(_repo).ApplyCategorization(entries, singleBox, new PixelRect(0, 0, 1920, 1040), 1));
        Assert.Equal((1L, 1), (commits, reloads));
        Assert.Equal(singleBox ? 1 : 5, boxes.Count);
        Assert.Equal(50, _repo.GetAllItems().Count);
    }

    [Fact]
    public void LayoutStyles_AreOneTransaction()
    {
        var (box, _) = NewBox();
        for (var i = 0; i < 4; i++) _repo.InsertTab(new ShelfTab { BoxId = box.Id, Name = "Tab " + i });
        var service = new ShelfArrangementService(_repo);
        var area = new PixelRect(0, 0, 1920, 1040);
        Assert.Equal((1L, 1), Measure(() => service.ApplyStyle(ShelfLayoutStyle.TwoColumn, area, 1)));
        Assert.Equal(5, _repo.GetBoxes().Count);
        Assert.Equal((1L, 1), Measure(() => service.ApplyStyle(ShelfLayoutStyle.LeftTabbed, area, 1)));
        Assert.Single(_repo.GetBoxes());
    }

    [Fact]
    public void RenamedFolder_RelinksEveryReference_InOneTransaction()
    {
        var (_, tab) = NewBox();
        _repo.AddPathsToTab(tab.Id, Paths(80, @"C:\Projects\Old"));
        var (commits, reloads) = Measure(() => _repo.Relink(@"C:\Projects\Old", @"C:\Projects\New"));
        Assert.Equal((1L, 1), (commits, reloads));
        Assert.All(_repo.GetItems(tab.Id), i => Assert.StartsWith(@"C:\Projects\New\", i.Path));
        // Nothing to relink: no transaction at all.
        Assert.Equal((0L, 0), Measure(() => _repo.Relink(@"C:\Elsewhere", @"C:\Other")));
    }

    [Fact]
    public void Deletions_AreOneTransactionEach()
    {
        var (box, tab) = NewBox();
        _repo.AddPathsToTab(tab.Id, Paths(30));
        var second = new ShelfTab { BoxId = box.Id, Name = "Two" };
        _repo.InsertTab(second);
        _repo.AddPathsToTab(second.Id, Paths(30, @"D:\x"));
        Assert.Equal((1L, 1), Measure(() => _repo.DeleteTab(second.Id)));
        Assert.Equal((1L, 1), Measure(() => _repo.DeleteBox(box.Id)));
        Assert.Empty(_repo.GetAllItems());

        var note = new StickyNote { Title = "n" };
        _repo.InsertNote(note);
        for (var i = 0; i < 10; i++) _repo.InsertChecklistItem(new ChecklistItem { NoteId = note.Id, Text = "t" + i });
        Assert.Equal(1, Measure(() => _repo.DeleteNote(note.Id)).Commits);
        Assert.Empty(_repo.GetChecklist(note.Id));
    }

    [Fact]
    public void AFailure_RollsEverythingBack_AndNothingIsAnnounced()
    {
        var (_, tab) = NewBox();
        var before = _repo.CommittedTransactions;
        var reloads = _shelvesChanged;
        Assert.Throws<InvalidOperationException>(() => _repo.RunInTransaction(() =>
        {
            _repo.AddPathsToTab(tab.Id, Paths(20));
            _repo.InsertItem(new ShelfItem { TabId = tab.Id, Path = @"C:\one more.exe" });
            throw new InvalidOperationException("boom");
        }));
        Assert.Empty(_repo.GetItems(tab.Id));
        Assert.Equal(before, _repo.CommittedTransactions);
        Assert.Equal(reloads, _shelvesChanged);
        // The repository is usable right away.
        Assert.Equal(2, _repo.AddPathsToTab(tab.Id, new[] { @"C:\a", @"C:\b" }));
    }

    [Fact]
    public void NestedTransactions_JoinTheOuterOne()
    {
        var (_, tab) = NewBox();
        var (commits, reloads) = Measure(() => _repo.RunInTransaction(() =>
        {
            _repo.AddPathsToTab(tab.Id, Paths(5));
            _repo.RunInTransaction(() => _repo.AddPathsToTabAt(tab.Id, Paths(5, @"D:\more"), 0));
            _repo.SetItemsColor(_repo.GetItems(tab.Id).Select(i => i.Id).ToList(), ItemColor.Red);
        }));
        Assert.Equal((1L, 1), (commits, reloads));
        Assert.Equal(10, _repo.GetItems(tab.Id).Count(i => i.Color == ItemColor.Red));
    }

    [Fact]
    public void AnotherRepository_InsideATransaction_WritesOnItsOwn()
    {
        var other = new SqliteRepository(Path.Combine(_sb.Dir("db2"), "other.db"));
        var (_, tab) = NewBox();
        var otherBox = new ShelfBox { Name = "Other" };
        _repo.RunInTransaction(() =>
        {
            _repo.AddPathsToTab(tab.Id, Paths(3));
            other.InsertBox(otherBox);
        });
        Assert.Single(other.GetBoxes());
        Assert.Equal(3, _repo.GetItems(tab.Id).Count);
    }

    [Fact]
    public async Task OtherThreads_SeeOnlyCommittedRows_AndWriteAfterTheCommit()
    {
        var (_, tab) = NewBox();
        using var inserted = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var writer = Task.Run(() => _repo.RunInTransaction(() =>
        {
            _repo.AddPathsToTab(tab.Id, Paths(10));
            inserted.Set();
            Assert.True(release.Wait(TimeSpan.FromSeconds(10)));
        }));
        Assert.True(inserted.Wait(TimeSpan.FromSeconds(10)));
        // Another thread reads the last committed state (WAL), not the open transaction.
        Assert.Equal(0, await Task.Run(() => _repo.GetItems(tab.Id).Count));
        // A writer on another thread waits for the commit instead of failing, and then numbers after it.
        var late = Task.Run(() => _repo.InsertItem(new ShelfItem { TabId = tab.Id, Path = @"C:\late.exe" }));
        Assert.NotSame(late, await Task.WhenAny(late, Task.Delay(200)));
        release.Set();
        await writer.WaitAsync(TimeSpan.FromSeconds(10));
        await late.WaitAsync(TimeSpan.FromSeconds(10));
        var items = _repo.GetItems(tab.Id);
        Assert.Equal(11, items.Count);
        Assert.Equal(Enumerable.Range(1, 11), items.Select(i => i.SortOrder));
    }

    [Fact]
    public void ClipboardRecording_AndClearingHistory_AreOneTransactionEach()
    {
        var clipboardChanged = 0;
        _repo.ClipboardChanged += (_, _) => clipboardChanged++;
        for (var i = 0; i < 12; i++) _repo.AddClip(new ClipEntry { Kind = ClipKind.Text, Text = "t" + i, Hash = "t:" + i }, 50);
        var commits = _repo.CommittedTransactions;
        clipboardChanged = 0;
        _repo.AddClip(new ClipEntry { Kind = ClipKind.Text, Text = "new", Hash = "t:new" }, maxUnpinned: 5);
        Assert.Equal(1, _repo.CommittedTransactions - commits);
        Assert.Equal(1, clipboardChanged);
        Assert.Equal(5, _repo.GetClips().Count);

        var executor = new TidyExecutor(_repo, new SandboxRecycleBin(_sb.Dir("_bin")), new ManagedFileLockChecker(), _repo);
        var desk = _sb.Dir("desk");
        for (var i = 0; i < 5; i++) File.WriteAllText(Path.Combine(desk, $"f{i}.txt"), "x");
        executor.MovePathsToFolder(Directory.GetFiles(desk), _sb.Dir("moved"), HistorySource.DragDrop, "move");
        commits = _repo.CommittedTransactions;
        _repo.ClearHistory();
        Assert.Equal(1, _repo.CommittedTransactions - commits);
        Assert.Empty(_repo.GetBatches());
    }

    [Fact]
    public void TidyEngine_WritesReferencesAndHistory_InOneTransaction_AfterTheFiles()
    {
        var desk = _sb.Dir("TidyDesk");
        var (box, tab) = NewBox();
        var files = Enumerable.Range(0, 25).Select(i => Path.Combine(desk, $"報價單 {i}.pdf")).ToList();
        foreach (var f in files) File.WriteAllText(f, f);
        _repo.AddPathsToTab(tab.Id, files.Take(10));
        var executor = new TidyExecutor(_repo, new SandboxRecycleBin(_sb.Dir("_bin2")), new ManagedFileLockChecker(), _repo);

        // Moving: ten references follow their files, and the history is stored with them.
        var target = _sb.Dir("Moved");
        HistoryBatch batch = new();
        var (commits, reloads) = Measure(() => batch = executor.MovePathsToFolder(files, target, HistorySource.DragDrop, "move"));
        Assert.Equal((1L, 1), (commits, reloads));
        Assert.Equal(25, batch.DoneCount);
        Assert.All(_repo.GetItems(tab.Id), i => Assert.StartsWith(target, i.Path));

        // An add-to-box rule over 25 files: every reference and the history together.
        var rules = new List<TidyRule>
        {
            new()
            {
                Name = "Into the box", Priority = 1, CooldownDays = 0, Conditions = { new RuleCondition(ConditionField.ExtensionIn, "pdf") },
                Action = new RuleAction { Type = RuleActionType.AddToBox, Target = box.Id.ToString() },
            },
        };
        var plan = executor.BuildPlan(new[] { target }, rules, new AppSettings { ArchiveRoot = _sb.Dir("Archive") }, new TidyPlanOptions { ApplyCooldown = false });
        Assert.Equal(25, plan.Count);
        (commits, reloads) = Measure(() => batch = executor.Execute(plan, HistorySource.ManualTidy));
        Assert.Equal((1L, 1), (commits, reloads));
        Assert.Equal(25, batch.Entries.Count(e => e.Op == HistoryOp.AddToBox && e.Status == HistoryEntryStatus.Done));
        Assert.Equal(25, _repo.GetItems(tab.Id).Count);
        Assert.Equal(25, _repo.GetBatch(batch.Id)!.Entries.Count);
    }

    /// <summary>Undo stays one transaction per entry, written right after its file is back (a crash never leaves the history wrong).</summary>
    [Fact]
    public void Undo_CommitsEachEntryWithItsReferences()
    {
        var desk = _sb.Dir("UndoDesk");
        var (_, tab) = NewBox();
        var files = Enumerable.Range(0, 6).Select(i => Path.Combine(desk, $"a{i}.txt")).ToList();
        foreach (var f in files) File.WriteAllText(f, "x");
        _repo.AddPathsToTab(tab.Id, files);
        var executor = new TidyExecutor(_repo, new SandboxRecycleBin(_sb.Dir("_bin3")), new ManagedFileLockChecker(), _repo);
        var batch = executor.MovePathsToFolder(files, _sb.Dir("UndoTarget"), HistorySource.DragDrop, "move");

        var commits = _repo.CommittedTransactions;
        var result = executor.UndoBatch(batch.Id);
        Assert.Equal(6, result.Restored);
        // One per entry (its relink and history row together) and one for the batch flag.
        Assert.Equal(7, _repo.CommittedTransactions - commits);
        Assert.Equal(files, _repo.GetItems(tab.Id).Select(i => i.Path));
        Assert.All(files, f => Assert.True(File.Exists(f)));
    }

    [Fact]
    public void BackupAndRestore_RefuseToRunInsideATransaction()
    {
        var copy = Path.Combine(_sb.Root, "copy.db");
        Assert.Throws<InvalidOperationException>(() => _repo.RunInTransaction(() => _repo.BackupTo(copy)));
        _repo.BackupTo(copy);
        Assert.Throws<InvalidOperationException>(() => _repo.RunInTransaction(() => _repo.RestoreFrom(copy)));
    }
}
