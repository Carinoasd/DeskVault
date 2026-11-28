using DeskVault.Core.Engine;
using DeskVault.Core.Models;
using DeskVault.Core.Rules;
using DeskVault.Core.Storage;

namespace DeskVault.Core.Tests;

public class TidyExecutorTests : IDisposable
{
    private readonly Sandbox _sb = new();
    private readonly SqliteRepository _repo;
    private readonly SandboxRecycleBin _bin;
    private readonly string _desk;
    private readonly string _archive;
    private readonly AppSettings _settings;

    public TidyExecutorTests()
    {
        _repo = new SqliteRepository(Path.Combine(_sb.Root, "db", "t.db"));
        _bin = new SandboxRecycleBin(_sb.Dir("_bin"));
        _desk = _sb.Dir("Desktop");
        _archive = Path.Combine(_sb.Root, "Archive");
        _settings = new AppSettings { ArchiveRoot = _archive, WatchFolders = { _desk } };
    }

    public void Dispose() => _sb.Dispose();

    private TidyExecutor Exec(IFileLockChecker? locks = null) => new(_repo, _bin, locks ?? new ManagedFileLockChecker(), _repo);

    private List<TidyRule> Rules => DefaultRulePresets.Create("zh-TW");

    [Fact]
    public void DryRun_DoesNotTouchFiles_AndRespectsCooldown()
    {
        var oldPng = _sb.File(@"Desktop\old.png", ageDays: 10);
        var newPng = _sb.File(@"Desktop\new.png");
        var plan = Exec().BuildPlan(new[] { _desk }, Rules, _settings, new TidyPlanOptions());
        Assert.Single(plan);
        Assert.Equal(oldPng, plan[0].SourcePath);
        Assert.True(File.Exists(oldPng));
        Assert.True(File.Exists(newPng));
        var month = File.GetLastWriteTime(oldPng).ToString("yyyy-MM");
        Assert.Equal(Path.Combine(_archive, "圖片截圖", month, "old.png"), plan[0].DestinationPath);

        var all = Exec().BuildPlan(new[] { _desk }, Rules, _settings, new TidyPlanOptions { ApplyCooldown = false });
        Assert.Equal(2, all.Count);
    }

    [Fact]
    public void Whitelist_ToolsAndShortcuts_AreNeverPlanned()
    {
        _sb.File(@"Desktop\putty.exe", ageDays: 90);
        _sb.File(@"Desktop\Chrome.lnk", ageDays: 90);
        _sb.File(@"Desktop\hosts", ageDays: 90);
        _sb.File(@"Desktop\srv.rdp", ageDays: 90);
        var plan = Exec().BuildPlan(new[] { _desk }, Rules, _settings, new TidyPlanOptions { ApplyCooldown = false });
        Assert.Empty(plan);
    }

    [Fact]
    public void Execute_MovesAndRenamesOnConflict_NeverOverwrites()
    {
        var src = _sb.File(@"Desktop\report.pdf", "new", ageDays: 10);
        var month = File.GetLastWriteTime(src).ToString("yyyy-MM");
        var existing = _sb.File(Path.Combine("Archive", "文件", month, "report.pdf"), "existing");
        var exec = Exec();
        var plan = exec.BuildPlan(new[] { _desk }, Rules, _settings, new TidyPlanOptions());
        Assert.Equal(Path.Combine(_archive, "文件", month, "report (2).pdf"), plan[0].DestinationPath);
        var batch = exec.Execute(plan, HistorySource.ManualTidy);
        Assert.Equal(1, batch.DoneCount);
        Assert.False(File.Exists(src));
        Assert.Equal("existing", File.ReadAllText(existing));
        Assert.Equal("new", File.ReadAllText(Path.Combine(_archive, "文件", month, "report (2).pdf")));
    }

    [Fact]
    public void Execute_ResolvesConflictsAppearingAfterPreview()
    {
        var src = _sb.File(@"Desktop\a.pdf", "mine", ageDays: 10);
        var exec = Exec();
        var plan = exec.BuildPlan(new[] { _desk }, Rules, _settings, new TidyPlanOptions());
        File.WriteAllText(EnsureDir(plan[0].DestinationPath!), "intruder");
        var batch = exec.Execute(plan, HistorySource.ManualTidy);
        var entry = Assert.Single(batch.Entries);
        Assert.Equal(HistoryEntryStatus.Done, entry.Status);
        Assert.EndsWith("a (2).pdf", entry.DestPath);
        Assert.Equal("intruder", File.ReadAllText(plan[0].DestinationPath!));
    }

    private static string EnsureDir(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        return file;
    }

    [Fact]
    public void CrossDirectoryMove_ThenBatchUndo_RestoresEverything()
    {
        var a = _sb.File(@"Desktop\a.pdf", "A", ageDays: 10);
        var b = _sb.File(@"Desktop\b.zip", "B", ageDays: 10);
        var c = _sb.File(@"Desktop\c.jpg", "C", ageDays: 10);
        var exec = Exec();
        var batch = exec.Execute(exec.BuildPlan(new[] { _desk }, Rules, _settings, new TidyPlanOptions()), HistorySource.ManualTidy);
        Assert.Equal(3, batch.DoneCount);
        Assert.False(File.Exists(a) || File.Exists(b) || File.Exists(c));

        var stored = _repo.GetBatch(batch.Id)!;
        Assert.Equal(3, stored.Entries.Count);
        var result = exec.UndoBatch(batch.Id);
        Assert.Equal(3, result.Restored);
        Assert.Equal("A", File.ReadAllText(a));
        Assert.Equal("B", File.ReadAllText(b));
        Assert.Equal("C", File.ReadAllText(c));
        Assert.True(_repo.GetBatch(batch.Id)!.IsUndone);
        Assert.All(_repo.GetBatch(batch.Id)!.Entries, e => Assert.Equal(HistoryEntryStatus.Undone, e.Status));
    }

    [Fact]
    public void Undo_WhenOriginalPathOccupied_UsesRestoredSuffix()
    {
        var a = _sb.File(@"Desktop\a.pdf", "original", ageDays: 10);
        var exec = Exec();
        var batch = exec.Execute(exec.BuildPlan(new[] { _desk }, Rules, _settings, new TidyPlanOptions()), HistorySource.ManualTidy);
        File.WriteAllText(a, "newcomer");
        exec.UndoBatch(batch.Id);
        Assert.Equal("newcomer", File.ReadAllText(a));
        Assert.Equal("original", File.ReadAllText(Path.Combine(_desk, "a (復原).pdf")));
    }

    [Fact]
    public void SingleEntryUndo_OnlyRestoresThatFile()
    {
        var a = _sb.File(@"Desktop\a.pdf", "A", ageDays: 10);
        var b = _sb.File(@"Desktop\b.pdf", "B", ageDays: 10);
        var exec = Exec();
        var batch = exec.Execute(exec.BuildPlan(new[] { _desk }, Rules, _settings, new TidyPlanOptions()), HistorySource.ManualTidy);
        var entryA = batch.Entries.Single(e => e.SourcePath == a);
        Assert.True(exec.UndoEntry(entryA.Id, out _));
        Assert.True(File.Exists(a));
        Assert.False(File.Exists(b));
        Assert.False(_repo.GetBatch(batch.Id)!.IsUndone);
    }

    [Fact]
    public void LockedFile_IsSkipped_AndBatchContinues()
    {
        var locked = _sb.File(@"Desktop\busy.pdf", "x", ageDays: 10);
        var free = _sb.File(@"Desktop\free.pdf", "y", ageDays: 10);
        var exec = Exec();
        var plan = exec.BuildPlan(new[] { _desk }, Rules, _settings, new TidyPlanOptions());
        HistoryBatch batch;
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            batch = exec.Execute(plan, HistorySource.AutoTidy);
        Assert.Equal(HistoryEntryStatus.Skipped, batch.Entries.Single(e => e.SourcePath == locked).Status);
        Assert.Equal(HistoryEntryStatus.Done, batch.Entries.Single(e => e.SourcePath == free).Status);
        Assert.True(File.Exists(locked));
    }

    [Fact]
    public void Recycle_GoesThroughRecycleBin_AndUndoRestores()
    {
        var downloads = _sb.Dir("Downloads");
        Environment.SetEnvironmentVariable("DESKVAULT_DOWNLOADS", downloads);
        try
        {
            var setup = _sb.File(@"Downloads\setup.msi", "msi", ageDays: 30);
            var rules = Rules;
            rules.First(r => r.PresetKey == DefaultRulePresets.InstallersKey).Enabled = true;
            var exec = Exec();
            var plan = exec.BuildPlan(new[] { downloads }, rules, _settings, new TidyPlanOptions());
            Assert.Equal(RuleActionType.Recycle, Assert.Single(plan).ActionType);
            var batch = exec.Execute(plan, HistorySource.AutoTidy);
            Assert.False(File.Exists(setup));
            Assert.Contains(setup, _bin.Recycled);
            exec.UndoBatch(batch.Id);
            Assert.True(File.Exists(setup));
        }
        finally
        {
            Environment.SetEnvironmentVariable("DESKVAULT_DOWNLOADS", Path.Combine(SandboxRoot.Path, "_downloads"));
        }
    }

    [Fact]
    public void ArchiveRootInsideWatchedFolder_IsNeverMoved()
    {
        var settings = _settings.Clone();
        settings.ArchiveRoot = Path.Combine(_desk, "Archive");
        Directory.CreateDirectory(settings.ArchiveRoot);
        Sandbox.Age(settings.ArchiveRoot, 60);
        var rules = Rules;
        rules.First(r => r.PresetKey == DefaultRulePresets.OldFoldersKey).Enabled = true;
        var oldDir = _sb.Dir("Desktop", "OldProject");
        Sandbox.Age(oldDir, 60);
        var plan = Exec().BuildPlan(new[] { _desk }, rules, settings, new TidyPlanOptions());
        var item = Assert.Single(plan);
        Assert.Equal(oldDir, item.SourcePath);
        Assert.True(item.IsDirectory);
    }

    [Fact]
    public void FolderMove_AndUndo()
    {
        var dir = _sb.Dir("Desktop", "Proj");
        _sb.File(@"Desktop\Proj\inner.txt", "inner");
        var exec = Exec();
        var target = _sb.Dir("Target");
        var batch = exec.MoveOrCopyInto(new[] { dir }, target, copy: false);
        Assert.Equal(1, batch.DoneCount);
        Assert.True(File.Exists(Path.Combine(target, "Proj", "inner.txt")));
        exec.UndoBatch(batch.Id);
        Assert.True(File.Exists(Path.Combine(dir, "inner.txt")));
    }

    [Fact]
    public void DragCopy_KeepsSource_AndUndoRecyclesCopy()
    {
        var src = _sb.File(@"Src\photo.png", "img");
        var target = _sb.Dir("Target");
        var exec = Exec();
        var batch = exec.MoveOrCopyInto(new[] { src }, target, copy: true);
        var copy = Path.Combine(target, "photo.png");
        Assert.True(File.Exists(src));
        Assert.True(File.Exists(copy));
        exec.UndoBatch(batch.Id);
        Assert.False(File.Exists(copy));
        Assert.Contains(copy, _bin.Recycled);
        Assert.True(File.Exists(src));
    }

    [Fact]
    public void DropFolderIntoItself_IsIgnored()
    {
        var dir = _sb.Dir("Self");
        var batch = Exec().MoveOrCopyInto(new[] { dir }, dir, copy: false);
        Assert.Empty(batch.Entries);
    }

    [Fact]
    public void CrossVolumeMove_CopiesVerifiesAndRemovesSource()
    {
        var src = _sb.File(@"vol1\big.bin", new string('x', 50000));
        var dest = Path.Combine(_sb.Dir("vol2"), "big.bin");
        SafeFileMover.MoveFileAcrossVolumes(src, dest);
        Assert.False(File.Exists(src));
        Assert.Equal(50000, new FileInfo(dest).Length);
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(dest)!, "*" + SafeFileMover.TempSuffix));

        var dir = _sb.Dir("vol1", "folder");
        _sb.File(@"vol1\folder\a.txt", "a");
        _sb.File(@"vol1\folder\sub\b.txt", "bb");
        var destDir = Path.Combine(_sb.Root, "vol2", "folder");
        SafeFileMover.MoveDirectoryAcrossVolumes(dir, destDir);
        Assert.False(Directory.Exists(dir));
        Assert.Equal("bb", File.ReadAllText(Path.Combine(destDir, "sub", "b.txt")));
    }

    [Fact]
    public void ShelfReferences_FollowMovedFiles()
    {
        var file = _sb.File(@"Desktop\doc.pdf", "d", ageDays: 10);
        var box = new ShelfBox { Name = "b" };
        _repo.InsertBox(box);
        var tab = new ShelfTab { BoxId = box.Id, Name = "t" };
        _repo.InsertTab(tab);
        _repo.AddPathsToTab(tab.Id, new[] { file });
        var exec = Exec();
        var batch = exec.Execute(exec.BuildPlan(new[] { _desk }, Rules, _settings, new TidyPlanOptions()), HistorySource.ManualTidy);
        Assert.Equal(batch.Entries[0].DestPath, _repo.GetItems(tab.Id).Single().Path);
        exec.UndoBatch(batch.Id);
        Assert.Equal(file, _repo.GetItems(tab.Id).Single().Path);
    }

    [Fact]
    public void AddToBoxRule_AddsReference()
    {
        var box = new ShelfBox { Name = "b" };
        _repo.InsertBox(box);
        var tab = new ShelfTab { BoxId = box.Id, Name = "t" };
        _repo.InsertTab(tab);
        box.ActiveTabId = tab.Id;
        _repo.UpdateBox(box);
        var file = _sb.File(@"Desktop\x.cad", "c", ageDays: 1);
        var rule = new TidyRule
        {
            Name = "cad", CooldownDays = 0, Conditions = { new RuleCondition(ConditionField.ExtensionIn, "cad") },
            Action = new RuleAction { Type = RuleActionType.AddToBox, Target = box.Id.ToString() },
        };
        var exec = Exec();
        var batch = exec.Execute(exec.BuildPlan(new[] { _desk }, new[] { rule }, _settings, new TidyPlanOptions()), HistorySource.ManualTidy);
        Assert.Equal(1, batch.DoneCount);
        Assert.True(File.Exists(file));
        Assert.Single(_repo.GetItems(tab.Id));
        exec.UndoBatch(batch.Id);
        Assert.Empty(_repo.GetItems(tab.Id));
    }

    [Fact]
    public void ConflictResolver_NumbersNames()
    {
        var f = _sb.File(@"c\a.txt");
        _sb.File(@"c\a (2).txt");
        Assert.Equal(Path.Combine(_sb.Root, "c", "a (3).txt"), PathConflictResolver.GetUniquePath(f));
        var d = _sb.Dir("c", "folder");
        Assert.Equal(d + " (2)", PathConflictResolver.GetUniquePath(d));
    }
}
