using DeskVault.App.ViewModels;
using DeskVault.Core.Infrastructure;

namespace DeskVault.App.Services;

/// <summary>
/// Scripted UI walkthrough for <c>--capture … --demo</c>. Only ever registered when the process is
/// sandboxed (DESKVAULT_DESKTOP points to a test folder), so it can never act on the real desktop.
/// </summary>
public static class DemoSteps
{
    public static void Register()
    {
        if (!DataPaths.IsSandboxed) return;
        if (Views.OnboardingWizard.Current != null)
        {
            DiagnosticsCapture.Steps.Add(("wizard_step2", () => { if (Views.OnboardingWizard.Current is { } w) w.ViewModel.Step = 2; }));
            DiagnosticsCapture.Steps.Add(("wizard_step3", () => { if (Views.OnboardingWizard.Current is { } w) w.ViewModel.Step = 3; }));
            DiagnosticsCapture.Steps.Add(("wizard_finish", () => Views.OnboardingWizard.Current?.FinishWizard()));
        }
        DiagnosticsCapture.Steps.Add(("categorize", () =>
        {
            var vm = new CategorizeViewModel();
            vm.Load();
            vm.IncludeLooseFiles = true;
            vm.Apply();
        }));
        DiagnosticsCapture.Steps.Add(("notes", () =>
        {
            var repo = AppHost.Current.Repository;
            var note = NoteCommands.Create(CoreText.Get("Note.Default"));
            repo.InsertChecklistItem(new Core.Models.ChecklistItem { NoteId = note.Id, Text = "Backup NAS" });
            var done = new Core.Models.ChecklistItem { NoteId = note.Id, Text = "Renew SSL", IsDone = true, DoneAt = DateTime.Now };
            repo.InsertChecklistItem(done);
            repo.InsertCountdown(new Core.Models.CountdownItem { NoteId = note.Id, Title = "VPS", Memo = "$5", TargetDate = DateTime.Today.AddDays(2), Recurrence = Core.Models.Recurrence.Monthly, CreatedAt = DateTime.Today.AddDays(-28) });
            repo.InsertCountdown(new Core.Models.CountdownItem { NoteId = note.Id, Title = "Domain", TargetDate = DateTime.Today.AddDays(6), Recurrence = Core.Models.Recurrence.Yearly, CreatedAt = DateTime.Today.AddDays(-300) });
            repo.InsertCountdown(new Core.Models.CountdownItem { NoteId = note.Id, Title = "Membership", TargetDate = DateTime.Today.AddDays(25), CreatedAt = DateTime.Today.AddDays(-5) });
            note.ActiveSection = Core.Models.NoteSection.Countdown;
            repo.UpdateNote(note);
            AppHost.Current.Notes?.Sync();
        }));
        DiagnosticsCapture.Steps.Add(("dropshelf", () =>
        {
            var shelf = AppHost.Current.DropShelf;
            if (shelf == null) return;
            shelf.ViewModel.Add(System.IO.Directory.EnumerateFileSystemEntries(DataPaths.UserDesktop).Take(5));
            shelf.ShowPinned();
        }));
        // Shelf box: height fitted to its items, drag insertion line, the re-ordered result, the "…" menu.
        Views.ShelfBoxWindow? FirstBox() => AppHost.Current.Shelves?.Windows.Select(w => w.Window).OfType<Views.ShelfBoxWindow>().FirstOrDefault();
        System.Windows.Controls.ContextMenu? menu = null;
        DiagnosticsCapture.Steps.Add(("box_insert_line", () =>
        {
            if (FirstBox() is not { } box) return;
            box.DemoSelectFullestTab();
            box.DemoShowInsertion(1);
        }));
        DiagnosticsCapture.Steps.Add(("box_reorder", () =>
        {
            if (FirstBox() is { } box) box.DemoDropAt(box.ViewModel.Entries.Count - 1, 1);
        }));
        DiagnosticsCapture.Steps.Add(("box_menu", () => menu = FirstBox()?.DemoOpenMenu()));
        DiagnosticsCapture.Steps.Add(("box_menu_close", () =>
        {
            if (menu != null) menu.IsOpen = false;
        }));

        // 1.1: new files saved to the (sandbox) desktop are picked up by the intake watcher and badge their tabs.
        DiagnosticsCapture.Steps.Add(("v11_intake", () =>
        {
            var desk = DataPaths.UserDesktop;
            System.IO.File.WriteAllText(System.IO.Path.Combine(desk, "Wireshark.url"), "[InternetShortcut]\r\nURL=https://www.wireshark.org/");
            System.IO.File.WriteAllText(System.IO.Path.Combine(desk, "週報.docx"), "doc");
            System.IO.File.WriteAllText(System.IO.Path.Combine(desk, "測試紀錄.txt"), "log");
        }));
        DiagnosticsCapture.Steps.Add(("v11_system_items", () =>
        {
            ShelfCommands.SetVirtualItem(Core.Models.ShelfItemKind.RecycleBin, true);
            ShelfCommands.SetVirtualItem(Core.Models.ShelfItemKind.ThisPc, true);
        }));
        System.Windows.Window? ghost = null;
        DiagnosticsCapture.Steps.Add(("v11_multiselect", () =>
        {
            if (FirstBox() is not { } box) return;
            box.DemoSelectFullestTab();
            box.DemoSelect(0, 2, 3);
            ghost = box.DemoShowDragGhost();
        }));
        DiagnosticsCapture.Steps.Add(("v11_list_view", () =>
        {
            ghost?.Close();
            if (FirstBox() is not { } box) return;
            box.DemoClearSelection();
            ShelfCommands.SetViewMode(box.ViewModel.Box, Core.Models.BoxViewMode.List);
        }));
        // Pinyin initials: "bj" finds 報價單.pdf.
        DiagnosticsCapture.Steps.Add(("v11_filter", () => FirstBox()?.OpenFilter("bj")));
        DiagnosticsCapture.Steps.Add(("v11_filter_close", () =>
        {
            if (FirstBox() is not { } box) return;
            box.CloseFilter();
            ShelfCommands.SetViewMode(box.ViewModel.Box, Core.Models.BoxViewMode.Grid);
        }));
        foreach (var page in Enum.GetValues<Views.DashboardPage>())
        {
            var p = page;
            DiagnosticsCapture.Steps.Add(("dash_" + p, () => Views.DashboardLauncher.Show(p)));
        }
        DiagnosticsCapture.Steps.Add(("v11_dash_shelves_cards", () => Views.DashboardLauncher.DemoShowScrolled(Views.DashboardPage.Shelves, 640)));
        DiagnosticsCapture.Steps.Add(("dryrun", () => Views.DryRunPreviewDialog.ShowPlan(AppHost.Current.Coordinator.Preview(applyCooldown: false))));
        DiagnosticsCapture.Steps.Add(("categorize_dialog", () => Views.CategorizePreviewDialog.ShowFor(null)));
        DiagnosticsCapture.Steps.Add(("search", () => AppHost.Current.Search?.ShowWithQuery("wx")));
        // Live switch while the dashboard and dialogs are open (light → dark), then the settings and shelves pages.
        DiagnosticsCapture.Steps.Add(("theme_dark_settings", () =>
        {
            AppHost.Current.Settings.Theme = Core.Models.ThemeMode.Dark;
            AppHost.Current.SaveSettings();
            ThemeService.ApplyTheme(Core.Models.ThemeMode.Dark);
            Views.DashboardLauncher.Show(Views.DashboardPage.Settings);
        }));
        DiagnosticsCapture.Steps.Add(("theme_dark_shelves", () => Views.DashboardLauncher.Show(Views.DashboardPage.Shelves)));
        foreach (var step in Extra) DiagnosticsCapture.Steps.Add(step);
    }

    /// <summary>Further steps contributed by later features (dashboard pages, notes, drop shelf...).</summary>
    public static readonly List<(string Name, Action Step)> Extra = new();
}
