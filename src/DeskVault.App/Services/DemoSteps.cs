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
            // Its own warning days: orange 30 days ahead instead of 7.
            repo.InsertCountdown(new Core.Models.CountdownItem { NoteId = note.Id, Title = "Membership", TargetDate = DateTime.Today.AddDays(25), CreatedAt = DateTime.Today.AddDays(-5), WarnDays = 30 });
            note.ActiveSection = Core.Models.NoteSection.Countdown;
            note.Color = Core.Models.NoteColor.Yellow;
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

        // 1.1: colour tags (a dot on the tile), the colour filter, a marquee, new items in a folder opened in a box.
        DiagnosticsCapture.Steps.Add(("v11h_colors", () =>
        {
            if (FirstBox() is not { } box) return;
            box.DemoSelectFullestTab();
            var ids = box.ViewModel.Entries.Select(e => e.Item?.Id ?? 0).ToList();
            var repo = AppHost.Current.Repository;
            void Tag(int index, Core.Models.ItemColor color)
            {
                if (index < ids.Count && ids[index] > 0) repo.SetItemsColor(new[] { ids[index] }, color);
            }
            Tag(0, Core.Models.ItemColor.Red);
            Tag(2, Core.Models.ItemColor.Blue);
            Tag(3, Core.Models.ItemColor.Red);
            Tag(4, Core.Models.ItemColor.Green);
        }));
        DiagnosticsCapture.Steps.Add(("v11h_color_filter", () =>
        {
            if (FirstBox() is not { } box) return;
            box.OpenFilter(null);
            box.ViewModel.FilterColor = Core.Models.ItemColor.Red;
        }));
        DiagnosticsCapture.Steps.Add(("v11h_marquee", () =>
        {
            if (FirstBox() is not { } box) return;
            box.CloseFilter();
            box.DemoMarquee(1, 4);
        }));
        Views.ShelfBoxWindow? folderBox = null;
        DiagnosticsCapture.Steps.Add(("v11h_folder_menu", () =>
        {
            FirstBox()?.DemoEndMarquee();
            var folder = System.IO.Directory.EnumerateDirectories(DataPaths.UserDesktop).FirstOrDefault();
            folderBox = folder != null && FirstBox() is { } box && box.DemoDrillInto(folder) ? box : null;
            menu = folderBox?.DemoOpenMenu();
        }));
        DiagnosticsCapture.Steps.Add(("v11h_folder_menu_close", () =>
        {
            if (menu != null) menu.IsOpen = false;
            folderBox?.DemoDrillUp();
        }));

        // 1.1: Space-bar quick preview (text / code, image, any other file) on sandbox files.
        var previewFiles = new List<string>();
        DiagnosticsCapture.Steps.Add(("v11_preview_text", () =>
        {
            previewFiles.Clear();
            previewFiles.AddRange(CreatePreviewSamples());
            Views.QuickPreviewWindow.ShowFor(previewFiles, 0);
        }));
        DiagnosticsCapture.Steps.Add(("v11_preview_image", () => Views.QuickPreviewWindow.ShowFor(previewFiles, 1)));
        DiagnosticsCapture.Steps.Add(("v11_preview_info", () => Views.QuickPreviewWindow.ShowFor(previewFiles, 2)));
        DiagnosticsCapture.Steps.Add(("v11_preview_close", Views.QuickPreviewWindow.CloseCurrent));

        // 1.1: the drop shelf's clipboard tab (seeded: sandboxed runs never read the real clipboard).
        DiagnosticsCapture.Steps.Add(("v11_clipboard", () =>
        {
            var clips = AppHost.Current.ClipboardHistory;
            var repo = AppHost.Current.Repository;
            if (clips == null) return;
            clips.AddText("Get-WinEvent -LogName System -MaxEvents 50 | Where-Object Level -le 2");
            clips.AddImage(RenderSample(640, 360, "Snipaste"));
            clips.AddText("ssh admin@10.0.0.5 -p 2222");
            clips.AddText("您好，已收到您的需求，今天下班前回覆。");
            clips.AddText("\\\\nas01\\share\\專案資料\\2026");
            foreach (var c in repo.GetClips().Where(c => c.Text?.StartsWith("ssh", StringComparison.Ordinal) == true || c.Text?.StartsWith("您好", StringComparison.Ordinal) == true))
                repo.SetClipPinned(c.Id, true);
            var shelf = AppHost.Current.DropShelf;
            if (shelf == null) return;
            shelf.ViewModel.IsPinned = true;
            shelf.ShowClipboard();
        }));
        DiagnosticsCapture.Steps.Add(("v11_clipboard_search", () =>
        {
            if (AppHost.Current.DropShelf is { } shelf) shelf.ViewModel.ClipQuery = "ssh";
        }));
        DiagnosticsCapture.Steps.Add(("v11_clipboard_close", () =>
        {
            if (AppHost.Current.DropShelf is not { } shelf) return;
            shelf.ViewModel.ClipQuery = "";
            shelf.ViewModel.IsClipboardTab = false;
        }));
        foreach (var page in Enum.GetValues<Views.DashboardPage>())
        {
            var p = page;
            DiagnosticsCapture.Steps.Add(("dash_" + p, () => Views.DashboardLauncher.Show(p)));
        }
        DiagnosticsCapture.Steps.Add(("v11_dash_shelves_cards", () => Views.DashboardLauncher.DemoShowScrolled(Views.DashboardPage.Shelves, 640)));
        DiagnosticsCapture.Steps.Add(("v11_dash_notes_clipboard", () => Views.DashboardLauncher.DemoShowScrolled(Views.DashboardPage.Notes, 2000)));
        // 1.1: workspaces (seeded with paths that exist in every Windows installation), the editor, settings > about.
        Views.WorkspaceEditDialog? editor = null;
        DiagnosticsCapture.Steps.Add(("v11_workspaces", () =>
        {
            var repo = AppHost.Current.Repository;
            var sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
            var net = new Core.Models.WorkspaceProfile
            {
                Name = "網管巡檢", Color = "#005FB8",
                Entries =
                {
                    new Core.Models.WorkspaceEntry { Kind = Core.Models.WorkspaceEntryKind.Program, Target = System.IO.Path.Combine(sys, "mstsc.exe"),
                        Arguments = "/v:10.0.0.5", Bounds = new Core.Models.PixelRect(80, 60, 1280, 800), Monitor = @"\\.\DISPLAY1" },
                    new Core.Models.WorkspaceEntry { Kind = Core.Models.WorkspaceEntryKind.Program, Target = System.IO.Path.Combine(sys, "notepad.exe"), RunAsAdmin = true,
                        Arguments = @"C:\Windows\System32\drivers\etc\hosts" },
                    new Core.Models.WorkspaceEntry { Kind = Core.Models.WorkspaceEntryKind.Url, Target = "https://10.0.0.1/" },
                },
            };
            var dev = new Core.Models.WorkspaceProfile
            {
                Name = "開發模式", Color = "#0F7B0F",
                Entries =
                {
                    new Core.Models.WorkspaceEntry { Kind = Core.Models.WorkspaceEntryKind.Folder, Target = DataPaths.UserDesktop },
                    new Core.Models.WorkspaceEntry { Kind = Core.Models.WorkspaceEntryKind.Url, Target = "https://github.com/Carinoasd/DeskVault" },
                },
            };
            repo.SaveWorkspace(net);
            repo.SaveWorkspace(dev);
            Views.DashboardLauncher.Show(Views.DashboardPage.Workspaces);
        }));
        DiagnosticsCapture.Steps.Add(("v11_workspace_editor", () =>
        {
            var first = AppHost.Current.Repository.GetWorkspaces().FirstOrDefault();
            if (first != null) editor = Views.WorkspaceEditDialog.DemoShow(first);
        }));
        DiagnosticsCapture.Steps.Add(("v11_settings_about", () =>
        {
            editor?.Close();
            Views.DashboardLauncher.DemoShowScrolled(Views.DashboardPage.Settings, 5000);
        }));
        DiagnosticsCapture.Steps.Add(("v11_licenses", Views.LicenseWindow.ShowWindow));
        DiagnosticsCapture.Steps.Add(("v11_update_dialog", () =>
        {
            foreach (var w in System.Windows.Application.Current.Windows.OfType<Views.LicenseWindow>().ToList()) w.Close();
            var notes = "## 1.1.0\n- 桌面新檔自動入盒、Win + D 保持可見、雙擊桌布隱藏／顯示\n- 多選批次拖曳、緊湊列表、盒內即時篩選\n- 空白鍵快速預覽、剪貼簿歷史、工作場景、.deskvault 完整備份";
            Views.UpdateDialog.ShowFor(new Core.Updates.ReleaseInfo("v1.1.0", "DeskVault 1.1.0", notes, "https://github.com/Carinoasd/DeskVault/releases/tag/v1.1.0",
                false, false, Array.Empty<Core.Updates.ReleaseAsset>()));
        }));
        DiagnosticsCapture.Steps.Add(("v11_update_close", () =>
        {
            foreach (var w in System.Windows.Application.Current.Windows.OfType<Views.UpdateDialog>().ToList()) w.Close();
        }));
        // 1.1: Alt+Q calculator, engineer conversions and the command list; the rule test box; the statistics cards.
        DiagnosticsCapture.Steps.Add(("v11i_calc", () => AppHost.Current.Search?.ShowWithQuery("= (1024 + 512) * 2 ^ 3")));
        DiagnosticsCapture.Steps.Add(("v11i_convert", () => AppHost.Current.Search?.ShowWithQuery("512 GB")));
        DiagnosticsCapture.Steps.Add(("v11i_commands", () => AppHost.Current.Search?.ShowWithQuery(">")));
        DiagnosticsCapture.Steps.Add(("v11i_rule_test", () => Views.DashboardLauncher.DemoRuleTest("報價單.pdf", 0.3, 10)));
        DiagnosticsCapture.Steps.Add(("v11i_history_stats", () =>
        {
            ArchiveDemoSamples();
            Views.DashboardLauncher.Show(Views.DashboardPage.History);
        }));
        // 1.1: a .deskvault double-clicked in Explorer is handed to the running DeskVault through its pipe, fully
        // checked, and shown in the restore confirmation naming the file (cancelled right after); then the settings
        // page's backup section with the association switch.
        DiagnosticsCapture.Steps.Add(("v11k_open_backup", () =>
        {
            var file = System.IO.Path.Combine(DataPaths.AppDataDir, "demo", "家用電腦" + Core.Backup.FullBackup.Extension);
            Core.Backup.FullBackup.Create(AppHost.Current.Repository, file, UpdateService.CurrentVersion.ToString(), DataPaths.ClipCacheDir,
                Array.Empty<string>(), includeUnpinnedClips: false);
            OpenRequestListener.TrySend(App.OpenPipeName, file);
        }));
        DiagnosticsCapture.Steps.Add(("v11k_open_backup_close", () =>
        {
            foreach (var w in System.Windows.Application.Current.Windows.OfType<Views.InputDialog>().ToList()) w.Close();
        }));
        DiagnosticsCapture.Steps.Add(("v11k_settings_backup", Views.DashboardLauncher.DemoBackupSection));
        // 1.1: one scroll container for the dashboard pages: the wheel over a switch scrolls the page, and the next
        // page opens at its top (both logged as "wheelcheck").
        DiagnosticsCapture.Steps.Add(("v11k_wheel", () => Views.DashboardLauncher.DemoWheel(Views.DashboardPage.Settings)));
        DiagnosticsCapture.Steps.Add(("v11k_wheel_page", () => Views.DashboardLauncher.DemoOpenAtTop(Views.DashboardPage.Tidy)));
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
        // 1.1 in the dark theme: switches with the bright blue track and white knob, and the sponsor code on its white frame.
        DiagnosticsCapture.Steps.Add(("v11_dark_shelves_cards", () => Views.DashboardLauncher.DemoShowScrolled(Views.DashboardPage.Shelves, 640)));
        DiagnosticsCapture.Steps.Add(("v11_dark_settings_about", () => Views.DashboardLauncher.DemoShowScrolled(Views.DashboardPage.Settings, 5000)));
        DiagnosticsCapture.Steps.Add(("v11_dark_workspaces", () => Views.DashboardLauncher.Show(Views.DashboardPage.Workspaces)));
        DockDemoSteps.Register();
        ThemeDemoSteps.Register();
        foreach (var step in Extra) DiagnosticsCapture.Steps.Add(step);
    }

    /// <summary>
    /// A real manual tidy of five sample files in the sandbox home (outside the watched desktop), so the history page
    /// and its totals show what an actual run records.
    /// </summary>
    private static void ArchiveDemoSamples()
    {
        var dir = System.IO.Path.Combine(DataPaths.AppDataDir, "demo", "inbox");
        System.IO.Directory.CreateDirectory(dir);
        var samples = new (string Name, long Size)[]
        {
            ("季度報價單.pdf", 1_850_000), ("會議紀錄 11-20.docx", 420_000), ("Snipaste_2026-11-20_10-15-02.png", 2_600_000),
            ("機房設備清單.xlsx", 380_000), ("firmware-v2.3.1.bin", 8_400_000),
        };
        foreach (var (name, size) in samples)
        {
            using var file = System.IO.File.Create(System.IO.Path.Combine(dir, name));
            file.SetLength(size);
        }
        var host = AppHost.Current;
        if (!host.EnsureArchiveRoot()) return;
        var plan = host.Coordinator.Executor.BuildPlan(new[] { dir }, host.Repository.GetRules(), host.Settings,
            new Core.Engine.TidyPlanOptions { ApplyCooldown = false });
        host.Coordinator.ExecuteManual(plan);
    }

    /// <summary>A config file, a picture and a PDF inside the sandbox home (outside the watched desktop).</summary>
    internal static IReadOnlyList<string> CreatePreviewSamples()
    {
        var dir = System.IO.Path.Combine(DataPaths.AppDataDir, "demo");
        System.IO.Directory.CreateDirectory(dir);
        var conf = System.IO.Path.Combine(dir, "nginx.conf");
        System.IO.File.WriteAllText(conf, string.Join("\n",
            "# 反向代理（內網）", "server {", "    listen 443 ssl;", "    server_name intranet.example.local;", "",
            "    ssl_certificate     /etc/ssl/intranet.crt;", "    ssl_certificate_key /etc/ssl/intranet.key;", "",
            "    location / {", "        proxy_pass http://10.0.0.12:8080;", "        proxy_set_header Host $host;",
            "        proxy_set_header X-Real-IP $remote_addr;", "    }", "}", ""));
        var png = System.IO.Path.Combine(dir, "機房配置圖.png");
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(RenderSample(1600, 900, "Rack A · Rack B")));
        using (var fs = System.IO.File.Create(png)) encoder.Save(fs);
        var pdf = System.IO.Path.Combine(dir, "維護合約.pdf");
        System.IO.File.WriteAllText(pdf, "%PDF-1.4\n% DeskVault sandbox sample\n");
        return new[] { conf, png, pdf };
    }

    /// <summary>A simple rendered picture for the image samples.</summary>
    private static System.Windows.Media.Imaging.BitmapSource RenderSample(int width, int height, string caption)
    {
        var visual = new System.Windows.Media.DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var bg = new System.Windows.Media.LinearGradientBrush(System.Windows.Media.Color.FromRgb(0x1B, 0x75, 0xD0), System.Windows.Media.Color.FromRgb(0x0F, 0x2A, 0x4A), 35);
            dc.DrawRectangle(bg, null, new System.Windows.Rect(0, 0, width, height));
            var pen = new System.Windows.Media.Pen(new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)), 2);
            for (var i = 0; i < 6; i++)
                dc.DrawRoundedRectangle(null, pen, new System.Windows.Rect(width * 0.08 + i * width * 0.145, height * 0.25, width * 0.11, height * 0.5), 8, 8);
            var text = new System.Windows.Media.FormattedText(caption, System.Globalization.CultureInfo.CurrentCulture, System.Windows.FlowDirection.LeftToRight,
                new System.Windows.Media.Typeface("Segoe UI"), height * 0.07, System.Windows.Media.Brushes.White, 1.0);
            dc.DrawText(text, new System.Windows.Point(width * 0.08, height * 0.08));
        }
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bmp.Render(visual);
        bmp.Freeze();
        return bmp;
    }

    /// <summary>Further steps contributed by later features (dashboard pages, notes, drop shelf...).</summary>
    public static readonly List<(string Name, Action Step)> Extra = new();
}
