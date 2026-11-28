using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Core.Notes;
using DeskVault.Core.Rules;
using DeskVault.Core.Storage;

namespace DeskVault.Core.Tests;

/// <summary>Quiet mode, the rule test box, clean-up totals, note colours and exports, per-date warning days, schema v4.</summary>
public class FocusAndNotesTests : IDisposable
{
    private readonly Sandbox _sb = new();

    public void Dispose() => _sb.Dispose();

    private static readonly DateTime Now = new(2026, 11, 29, 10, 0, 0);

    [Fact]
    public void QuietMode_FollowsFullScreen_Presentation_AndTheManualSwitch()
    {
        Assert.Equal(QuietReason.None, QuietMode.Decide(Now, null, true, QuietMode.AcceptsNotifications, false));
        Assert.Equal(QuietReason.FullScreen, QuietMode.Decide(Now, null, true, QuietMode.Direct3DFullScreen, false));
        Assert.Equal(QuietReason.FullScreen, QuietMode.Decide(Now, null, true, QuietMode.Busy, false));
        Assert.Equal(QuietReason.FullScreen, QuietMode.Decide(Now, null, true, QuietMode.AcceptsNotifications, true));
        Assert.Equal(QuietReason.Presentation, QuietMode.Decide(Now, null, true, QuietMode.PresentationMode, false));
        // Automatic quiet switched off: only the manual switch counts.
        Assert.Equal(QuietReason.None, QuietMode.Decide(Now, null, false, QuietMode.Direct3DFullScreen, true));
        Assert.Equal(QuietReason.Manual, QuietMode.Decide(Now, Now.AddHours(1), false, QuietMode.AcceptsNotifications, false));
        Assert.Equal(QuietReason.Manual, QuietMode.Decide(Now, QuietMode.Indefinitely, true, QuietMode.AcceptsNotifications, false));
        Assert.Equal(QuietReason.None, QuietMode.Decide(Now, Now.AddMinutes(-1), true, QuietMode.AcceptsNotifications, false));
        // "A Windows Store app is running" alone does not mean full screen.
        Assert.Equal(QuietReason.None, QuietMode.Decide(Now, null, true, QuietMode.App, false));
    }

    [Fact]
    public void QuietMode_FullScreenWindows_AreNotMaximisedWindows()
    {
        var monitor = new PixelRect(0, 0, 1920, 1080);
        // A game, a video or a browser in full screen: exactly the monitor, no title bar.
        Assert.True(QuietMode.IsFullScreenWindow(new PixelRect(0, 0, 1920, 1080), monitor, maximised: false, hasTitleBar: false));
        Assert.True(QuietMode.IsFullScreenWindow(new PixelRect(-1, -1, 1922, 1082), monitor, maximised: false, hasTitleBar: false));
        // A maximised window with an auto-hide taskbar reaches past every edge (its invisible resize borders).
        Assert.False(QuietMode.IsFullScreenWindow(new PixelRect(-8, -7, 1936, 1095), monitor, maximised: true, hasTitleBar: true));
        Assert.False(QuietMode.IsFullScreenWindow(new PixelRect(-8, -8, 1936, 1096), monitor, maximised: true, hasTitleBar: false));
        // A normal window stretched over the screen still has its title bar.
        Assert.False(QuietMode.IsFullScreenWindow(new PixelRect(0, 0, 1920, 1080), monitor, maximised: false, hasTitleBar: true));
        // Smaller than the monitor, or on another monitor.
        Assert.False(QuietMode.IsFullScreenWindow(new PixelRect(0, 0, 1920, 1040), monitor, maximised: false, hasTitleBar: false));
        Assert.False(QuietMode.IsFullScreenWindow(new PixelRect(1920, 0, 1920, 1080), monitor, maximised: false, hasTitleBar: false));
        Assert.True(QuietMode.IsFullScreenWindow(new PixelRect(1920, 0, 2560, 1440), new PixelRect(1920, 0, 2560, 1440), maximised: false, hasTitleBar: false));
    }

    private static List<TidyRule> Rules() => new()
    {
        new TidyRule
        {
            Name = "PDF", Priority = 1, CooldownDays = 3, Conditions = { new RuleCondition(ConditionField.ExtensionIn, "pdf") },
            Action = new RuleAction { Type = RuleActionType.MoveTo, Target = @"{ArchiveRoot}\Docs\{yyyy-MM}" },
        },
        new TidyRule
        {
            Name = "Big", Priority = 2, CooldownDays = 0, Conditions = { new RuleCondition(ConditionField.SizeGreaterThanMB, "100") },
            Action = new RuleAction { Type = RuleActionType.Recycle },
        },
    };

    [Fact]
    public void RuleTest_ShowsTheWinningRule_AndTheExpandedTarget()
    {
        var settings = new AppSettings { ArchiveRoot = _sb.Dir("archive") };
        var pdf = RuleTester.Test(Rules(), settings, "報價單.pdf", 120_000, ageDays: 10, Now);
        Assert.Equal((RuleTestOutcome.Match, "PDF", RuleActionType.MoveTo), (pdf.Outcome, pdf.RuleName, pdf.Action));
        Assert.Equal(Path.Combine(settings.ArchiveRoot, "Docs", Now.AddDays(-10).ToString("yyyy-MM"), "報價單.pdf"), pdf.Destination);
        // Still in the cool-down: no rule yet.
        Assert.Equal(RuleTestOutcome.NoMatch, RuleTester.Test(Rules(), settings, "new.pdf", 1, ageDays: 1, Now).Outcome);
        var big = RuleTester.Test(Rules(), settings, "video.mkv", 500L * 1024 * 1024, ageDays: 1, Now);
        Assert.Equal((RuleTestOutcome.Match, "Big", RuleActionType.Recycle), (big.Outcome, big.RuleName, big.Action));
        Assert.Equal(RuleTestOutcome.Temporary, RuleTester.Test(Rules(), settings, "setup.exe.crdownload", 1, 30, Now).Outcome);
        Assert.Equal(RuleTestOutcome.Empty, RuleTester.Test(Rules(), settings, "  ", 1, 30, Now).Outcome);
        Assert.Equal(RuleTestOutcome.Empty, RuleTester.Test(Rules(), settings, "a/b.pdf", 1, 30, Now).Outcome);
        // A pinned desktop file stays protected whatever the rules say.
        settings.PinnedPaths.Add(Path.Combine(DataPaths.UserDesktop, "keep.pdf"));
        Assert.Equal(RuleTestOutcome.Protected, RuleTester.Test(Rules(), settings, "keep.pdf", 1, 30, Now).Outcome);
    }

    [Fact]
    public void CountdownColours_FollowTheItemsOwnWarningDays()
    {
        var today = Now.Date;
        var item = new CountdownItem { TargetDate = today.AddDays(10) };
        Assert.Equal(CountdownSeverity.Normal, CountdownCalculator.Severity(item, today));
        item.WarnDays = 14;
        Assert.Equal(CountdownSeverity.Warning, CountdownCalculator.Severity(item, today));
        item.AlertDays = 10;
        Assert.Equal(CountdownSeverity.Critical, CountdownCalculator.Severity(item, today));
        // Red never starts before orange.
        item.WarnDays = 5;
        item.AlertDays = 30;
        Assert.Equal((5, 5), (CountdownCalculator.WarnDaysOf(item), CountdownCalculator.AlertDaysOf(item)));
        Assert.Equal((7, 3), (CountdownCalculator.WarnDaysOf(new CountdownItem()), CountdownCalculator.AlertDaysOf(new CountdownItem())));
    }

    [Fact]
    public void NotesExport_AsMarkdown()
    {
        var note = new StickyNote { Title = "待辦與\n續費", BodyText = "memo line 1\r\nline 2\r\n" };
        var checklist = new[]
        {
            new ChecklistItem { Id = 2, Text = "Renew SSL", IsDone = true, SortOrder = 2 },
            new ChecklistItem { Id = 1, Text = "Backup\nNAS", SortOrder = 1 },
        };
        var countdowns = new[]
        {
            new CountdownItem { Id = 1, Title = "VPS", Memo = "$5", TargetDate = Now.Date.AddDays(2) },
            new CountdownItem { Id = 2, Title = "Domain", TargetDate = Now.Date.AddDays(-1) },
            new CountdownItem { Id = 3, Title = "Today", TargetDate = Now.Date },
        };
        var labels = new NoteMarkdownLabels("Note", "To-do", "Dates", "today", "{0} days left", "{0} days overdue");
        var md = NoteMarkdown.Export(note, checklist, countdowns, Now, labels);
        Assert.Equal(
            "# 待辦與 續費\n\nmemo line 1\nline 2\n\n## To-do\n\n- [ ] Backup NAS\n- [x] Renew SSL\n\n## Dates\n\n" +
            $"- Domain — {Now.Date.AddDays(-1):yyyy-MM-dd} (1 days overdue)\n- Today — {Now.Date:yyyy-MM-dd} (today)\n- VPS — {Now.Date.AddDays(2):yyyy-MM-dd} (2 days left) · $5\n",
            md);
        Assert.Equal("a_b_c.md", NoteMarkdown.FileName(new StickyNote { Title = "a/b:c" }, "note"));
        Assert.Equal("note.md", NoteMarkdown.FileName(new StickyNote { Title = "  " }, "note"));
    }

    [Fact]
    public void NoteColours_WarningDays_AndChecklistOrder_AreStored()
    {
        var repo = new SqliteRepository(Path.Combine(_sb.Dir("db"), "deskvault.db"));
        var note = new StickyNote { Title = "n", Color = NoteColor.Green };
        repo.InsertNote(note);
        Assert.Equal(NoteColor.Green, repo.GetNote(note.Id)!.Color);
        note.Color = NoteColor.Purple;
        repo.UpdateNote(note);
        Assert.Equal(NoteColor.Purple, repo.GetNote(note.Id)!.Color);

        var c = new CountdownItem { NoteId = note.Id, Title = "x", WarnDays = 30, AlertDays = 10 };
        repo.InsertCountdown(c);
        Assert.Equal((30, 10), (repo.GetCountdowns(note.Id).Single().WarnDays, repo.GetCountdowns(note.Id).Single().AlertDays));

        var a = new ChecklistItem { NoteId = note.Id, Text = "a" };
        var b = new ChecklistItem { NoteId = note.Id, Text = "b" };
        repo.InsertChecklistItem(a);
        repo.InsertChecklistItem(b);
        repo.ReorderChecklist(new[] { b.Id, a.Id });
        Assert.Equal(new[] { "b", "a" }, repo.GetChecklist(note.Id).Select(i => i.Text));
    }

    [Fact]
    public void CleanupTotals_CountArchivesAndFreedBytes_AndSurviveClearingTheHistory()
    {
        var repo = new SqliteRepository(Path.Combine(_sb.Dir("stats"), "deskvault.db"));
        void Save(HistorySource source, params HistoryEntry[] entries) =>
            repo.SaveBatch(new HistoryBatch { CreatedAt = Now, Source = source, Description = "x", Entries = entries.ToList() });
        Save(HistorySource.AutoTidy,
            new HistoryEntry { Op = HistoryOp.Move, SourcePath = "a", Status = HistoryEntryStatus.Done, Size = 1000 },
            new HistoryEntry { Op = HistoryOp.Move, SourcePath = "b", Status = HistoryEntryStatus.Undone, Size = 5000 },
            new HistoryEntry { Op = HistoryOp.Move, SourcePath = "c", Status = HistoryEntryStatus.Failed, Size = 7000 });
        Save(HistorySource.ManualTidy, new HistoryEntry { Op = HistoryOp.Move, SourcePath = "d", Status = HistoryEntryStatus.Done, Size = 200 });
        Save(HistorySource.DuplicateCleaner, new HistoryEntry { Op = HistoryOp.Recycle, SourcePath = "e", Status = HistoryEntryStatus.Done, Size = 30 });
        Save(HistorySource.LargeFileRadar, new HistoryEntry { Op = HistoryOp.Recycle, SourcePath = "f", Status = HistoryEntryStatus.Done, Size = 4 });
        // Drag and drop moves and shelf recycling are not tidy work.
        Save(HistorySource.DragDrop, new HistoryEntry { Op = HistoryOp.Move, SourcePath = "g", Status = HistoryEntryStatus.Done, Size = 99999 });
        Save(HistorySource.Shelf, new HistoryEntry { Op = HistoryOp.Recycle, SourcePath = "h", Status = HistoryEntryStatus.Done, Size = 99999 });

        Assert.Equal(new CleanupStats(2, 1234), repo.GetCleanupStats());
        repo.ClearHistory();
        Assert.Empty(repo.GetBatches());
        Assert.Equal(new CleanupStats(2, 1234), repo.GetCleanupStats());
        Save(HistorySource.AutoTidy, new HistoryEntry { Op = HistoryOp.Move, SourcePath = "i", Status = HistoryEntryStatus.Done, Size = 6 });
        Assert.Equal(new CleanupStats(3, 1240), repo.GetCleanupStats());
    }

    /// <summary>A database of the colour-tag build (schema 3) gains the 1.1 note and history columns losslessly.</summary>
    [Fact]
    public void Version3Database_GainsNoteColoursWarningDaysAndSizes()
    {
        var file = Path.Combine(_sb.Dir("v3"), "deskvault.db");
        var repo = new SqliteRepository(file);
        var note = new StickyNote { Title = "memo", BodyText = "keep me" };
        repo.InsertNote(note);
        repo.InsertCountdown(new CountdownItem { NoteId = note.Id, Title = "VPS" });
        using (var c = MigrationTests.Connect(file))
            MigrationTests.Exec(c, "ALTER TABLE notes DROP COLUMN color; ALTER TABLE countdowns DROP COLUMN warn_days; ALTER TABLE countdowns DROP COLUMN alert_days; " +
                                   "ALTER TABLE history_entries DROP COLUMN size; PRAGMA user_version = 3;");
        var upgraded = new SqliteRepository(file);
        Assert.Equal(SchemaMigrations.CurrentVersion, upgraded.SchemaVersion);
        var kept = upgraded.GetNotes().Single();
        Assert.Equal(("keep me", NoteColor.None), (kept.BodyText, kept.Color));
        Assert.Equal((0, 0), (upgraded.GetCountdowns(kept.Id).Single().WarnDays, upgraded.GetCountdowns(kept.Id).Single().AlertDays));
        Assert.Single(Directory.GetFiles(Path.Combine(_sb.Dir("v3"), "backups"), "deskvault-v3-*.db"));
    }
}
