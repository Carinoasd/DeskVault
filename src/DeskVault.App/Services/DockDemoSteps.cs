using System.IO;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;

namespace DeskVault.App.Services;

/// <summary>
/// Sandbox walkthrough of the 1.2 dock (<c>--capture … --demo --only dock_…</c>): turns the dock on with sample pinned
/// entries from the sandbox desktop, then shows the wave, the styles and the other edges. Registered only in a
/// sandboxed run, so it never pins anything in a real profile.
/// </summary>
public static class DockDemoSteps
{
    public static void Register()
    {
        if (!DataPaths.IsSandboxed) return;
        Views.DockWindow.StagedOnly = DiagnosticsCapture.TargetFolder != null;
        DiagnosticsCapture.Steps.Add(("dock_on", () =>
        {
            var host = AppHost.Current;
            var repo = host.Repository;
            if (repo.GetDockItems().All(i => i.IsStack))
            {
                var system = Environment.GetFolderPath(Environment.SpecialFolder.System);
                var samples = new[] { Path.Combine(system, "notepad.exe"), Path.Combine(system, "mspaint.exe"), Path.Combine(system, "calc.exe"), Path.Combine(system, "cmd.exe") }
                    .Where(File.Exists)
                    .Concat(Directory.EnumerateFiles(DataPaths.UserDesktop, "*.url").Take(3));
                repo.RunInTransaction(() =>
                {
                    foreach (var p in samples) repo.InsertDockItem(new DockItem { Kind = DockItemKind.App, Path = p });
                });
            }
            var sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
            var far = new PixelRect(-30000, -30000, 800, 600);
            DockService.DemoForeground = new IntPtr(0x7001);
            DockService.DemoWindows = () => new[]
            {
                new Win32.AppWindowInfo(new IntPtr(0x7001), "README.txt - Notepad", Path.Combine(sys, "notepad.exe"), far, null, false, 0),
                new Win32.AppWindowInfo(new IntPtr(0x7002), "Plan.txt - Notepad", Path.Combine(sys, "notepad.exe"), far, null, false, 0),
                new Win32.AppWindowInfo(new IntPtr(0x7003), "Calculator", Path.Combine(sys, "calc.exe"), far, null, true, 0),
                new Win32.AppWindowInfo(new IntPtr(0x7004), "Task Manager", Path.Combine(sys, "taskmgr.exe"), far, null, false, 0),
            };
            host.Settings.DockEnabled = true;
            host.Settings.DockVisibility = DockVisibility.AlwaysShow;
            host.SaveSettings();
        }));
        DiagnosticsCapture.Steps.Add(("dock_wave", () => AppHost.Current.Dock?.Window?.DemoHover(5)));
        // Reuse checks: a small pop-up first, then a bigger one in the same (hidden and shown again) window.
        DiagnosticsCapture.Steps.Add(("dock_stack_small", () =>
        {
            var archive = AppHost.Current.Repository.GetDockItems().FirstOrDefault(i => i.Kind == DockItemKind.FolderStack && !DataPaths.PathEquals(i.Path, DataPaths.Downloads));
            if (archive != null) AppHost.Current.Dock?.Popups.DemoOpen("stack:" + archive.Id, preview: false);
        }));
        DiagnosticsCapture.Steps.Add(("dock_preview_one", () =>
        {
            AppHost.Current.Dock?.Popups.DemoDismissStack();
            var single = AppHost.Current.Dock?.Window?.Slots.FirstOrDefault(s => s.Entry is { Pinned: null, Windows.Count: 1 });
            if (single != null) AppHost.Current.Dock?.Popups.DemoOpen(single.Key, preview: true);
        }));
        DiagnosticsCapture.Steps.Add(("dock_stack", () =>
        {
            AppHost.Current.Dock?.Popups.DismissPreview();
            OpenDownloadsStack(DockStackStyle.Grid);
        }));
        // 1.2 add-on: the same eight downloads as a fan (Auto, up to 8 entries), then the grid again for more.
        DiagnosticsCapture.Steps.Add(("dock_fan", () =>
        {
            AppHost.Current.Dock?.Popups.DemoDismissStack();
            OpenDownloadsStack(DockStackStyle.Auto);
            var fan = AppHost.Current.Dock?.Popups.Fan;
            AppLogger.Info($"fan: open {fan?.IsOpen == true}, entries {fan?.EntryCount ?? 0}");
        }));
        DiagnosticsCapture.Steps.Add(("dock_fan_close", () =>
        {
            AppHost.Current.Dock?.Popups.DemoDismissStack();
            var fan = AppHost.Current.Dock?.Popups.Fan;
            AppLogger.Info($"fan: closing, open {fan?.IsOpen == true}");
        }));
        DiagnosticsCapture.Steps.Add(("dock_preview", () =>
        {
            var notepad = AppHost.Current.Repository.GetDockItems().FirstOrDefault(i => i.Path.EndsWith("notepad.exe", StringComparison.OrdinalIgnoreCase));
            if (notepad != null) AppHost.Current.Dock?.Popups.DemoOpen("pin:" + notepad.Id, preview: true);
        }));
        // A real DWM thumbnail: one of DeskVault's own shelf boxes as the source, registered into the non-layered preview.
        DiagnosticsCapture.Steps.Add(("dock_dwmcheck", () =>
        {
            var box = AppHost.Current.Shelves?.Windows.Select(w => w.Window).FirstOrDefault();
            if (box == null) return;
            var hwnd = new System.Windows.Interop.WindowInteropHelper(box).Handle;
            var real = new Win32.AppWindowInfo(hwnd, "DeskVault shelf", AppHost.ExecutablePath, new PixelRect(0, 0, 400, 300), null, false, Environment.ProcessId);
            var previous = DockService.DemoWindows;
            DockService.DemoWindows = () => new[] { real };
            AppHost.Current.Dock?.Refresh();
            var slot = AppHost.Current.Dock?.Window?.Slots.FirstOrDefault(s => s.Entry?.Windows.Any(w => w.Handle == hwnd) == true);
            if (slot != null) AppHost.Current.Dock!.Popups.DemoOpen(slot.Key, preview: true);
            AppLogger.Info($"dwmcheck: registered {AppHost.Current.Dock?.Popups.ThumbnailCount ?? 0}, live {Win32.DwmThumbnail.LiveCount}");
            AppHost.Current.Dock?.Popups.DismissPreview();
            AppLogger.Info($"dwmcheck: after dismiss live {Win32.DwmThumbnail.LiveCount}");
            DockService.DemoWindows = previous;
            AppHost.Current.Dock?.Refresh();
        }));
        DiagnosticsCapture.Steps.Add(("dock_preview_close", () => AppHost.Current.Dock?.Popups.DismissPreview()));
        DiagnosticsCapture.Steps.Add(("dock_page", () => Views.DashboardLauncher.Show(Views.DashboardPage.Dock)));
        DiagnosticsCapture.Steps.Add(("dock_page_more", () => Views.DashboardLauncher.DemoShowScrolled(Views.DashboardPage.Dock, 700)));
        DiagnosticsCapture.Steps.Add(("dock_launchpad", Views.LaunchpadWindow.Toggle));
        DiagnosticsCapture.Steps.Add(("dock_launchpad_search", () => Views.LaunchpadWindow.Current?.DemoSearch("wx")));
        DiagnosticsCapture.Steps.Add(("dock_launchpad_close", () => Views.LaunchpadWindow.Current?.CloseLaunchpad()));
        DiagnosticsCapture.Steps.Add(("dock_deepdark", () =>
        {
            var s = AppHost.Current.Settings;
            s.DockStyle = DockStyle.DeepDark;
            AppHost.Current.SaveSettings();
            AppHost.Current.Dock?.Window?.Dispatcher.BeginInvoke(() => AppHost.Current.Dock?.Window?.DemoHover(8), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }));
        DiagnosticsCapture.Steps.Add(("dock_flat_dark", () =>
        {
            var s = AppHost.Current.Settings;
            s.DockStyle = DockStyle.Flat;
            s.Theme = ThemeMode.Dark;
            ThemeService.ApplyTheme(s.Theme);
            AppHost.Current.SaveSettings();
        }));
        DiagnosticsCapture.Steps.Add(("dock_left", () =>
        {
            var s = AppHost.Current.Settings;
            s.DockStyle = DockStyle.Glass;
            s.DockEdge = DockEdge.Left;
            AppHost.Current.SaveSettings();
            AppHost.Current.Dock?.Window?.Dispatcher.BeginInvoke(() => AppHost.Current.Dock?.Window?.DemoHover(3), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }));
        DiagnosticsCapture.Steps.Add(("dock_bottom_light", () =>
        {
            var s = AppHost.Current.Settings;
            s.DockEdge = DockEdge.Bottom;
            s.Theme = ThemeMode.Light;
            ThemeService.ApplyTheme(s.Theme);
            AppHost.Current.SaveSettings();
        }));

        // README screenshots (docs/screenshots): composites of DeskVault's own windows over a wallpaper gradient.
        DiagnosticsCapture.Steps.Add(("shot_wave", () => Style(DockStyle.Glass, DockEdge.Bottom, ThemeMode.Light, hover: 5)));
        DiagnosticsCapture.Steps.Add(("shot_wave_cap", () => DiagnosticsCapture.CaptureComposite("57-dock-light-wave")));
        DiagnosticsCapture.Steps.Add(("shot_deep", () => Style(DockStyle.DeepDark, DockEdge.Bottom, ThemeMode.Light, hover: 7)));
        DiagnosticsCapture.Steps.Add(("shot_deep_cap", () => DiagnosticsCapture.CaptureComposite("58-dock-deep-dark")));
        DiagnosticsCapture.Steps.Add(("shot_stack", () =>
        {
            Style(DockStyle.Glass, DockEdge.Bottom, ThemeMode.Light, hover: null);
            OpenDownloadsStack(DockStackStyle.Grid);
        }));
        DiagnosticsCapture.Steps.Add(("shot_stack_cap", () => DiagnosticsCapture.CaptureComposite("59-dock-stack")));
        DiagnosticsCapture.Steps.Add(("shot_fan", () =>
        {
            AppHost.Current.Dock?.Popups.DemoDismissStack();
            Style(DockStyle.Glass, DockEdge.Bottom, ThemeMode.Light, hover: null);
            OpenDownloadsStack(DockStackStyle.Auto);
        }));
        DiagnosticsCapture.Steps.Add(("shot_fan_cap", () => DiagnosticsCapture.CaptureComposite("65-dock-fan-stack")));
        DiagnosticsCapture.Steps.Add(("shot_launchpad", () =>
        {
            AppHost.Current.Dock?.Popups.DemoDismissStack();
            Views.LaunchpadWindow.Toggle();
        }));
        DiagnosticsCapture.Steps.Add(("shot_launchpad_cap", () => DiagnosticsCapture.CaptureComposite("60-launchpad")));
        DiagnosticsCapture.Steps.Add(("shot_page", () =>
        {
            Views.LaunchpadWindow.Current?.CloseLaunchpad();
            Views.DashboardLauncher.Show(Views.DashboardPage.Dock);
        }));
        DiagnosticsCapture.Steps.Add(("shot_page_cap", () =>
        {
            if (Views.DashboardLauncher.Window is { } w) DiagnosticsCapture.CaptureWindow(w, "61-dashboard-dock");
        }));
        DiagnosticsCapture.Steps.Add(("shot_page_dark", () =>
        {
            Style(DockStyle.Glass, DockEdge.Bottom, ThemeMode.Dark, hover: null);
            Views.DashboardLauncher.Show(Views.DashboardPage.Dock);
        }));
        DiagnosticsCapture.Steps.Add(("shot_page_dark_cap", () =>
        {
            if (Views.DashboardLauncher.Window is { } w) DiagnosticsCapture.CaptureWindow(w, "62-dark-dashboard-dock");
        }));
        DiagnosticsCapture.Steps.Add(("shot_left", () =>
        {
            Views.DashboardLauncher.Window?.Close();
            Style(DockStyle.Flat, DockEdge.Left, ThemeMode.Dark, hover: 6);
        }));
        DiagnosticsCapture.Steps.Add(("shot_left_cap", () => DiagnosticsCapture.CaptureComposite("63-dock-left-flat-dark")));
        DiagnosticsCapture.Steps.Add(("shot_reset", () => Style(DockStyle.Glass, DockEdge.Bottom, ThemeMode.Light, hover: null)));
    }

    /// <summary>Applies a dock style, edge and theme, then rests the pointer over icon <paramref name="hover"/> once laid out.</summary>
    private static void Style(DockStyle style, DockEdge edge, ThemeMode theme, int? hover)
    {
        var s = AppHost.Current.Settings;
        s.DockStyle = style;
        s.DockEdge = edge;
        if (s.Theme != theme)
        {
            s.Theme = theme;
            ThemeService.ApplyTheme(theme);
        }
        AppHost.Current.SaveSettings();
        if (AppHost.Current.Dock?.Window is not { } w) return;
        // Let the dock apply the new settings first (they arrive as queued work), then stage the pointer.
        w.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.Background);
        if (hover is { } index) AppHost.Current.Dock?.Window?.DemoHover(index);
        else AppHost.Current.Dock?.Window?.DemoRest();
    }

    /// <summary>Sample downloads (sandbox folder) and the Downloads stack popped up as <paramref name="style"/>.</summary>
    private static void OpenDownloadsStack(DockStackStyle style)
    {
        AppHost.Current.Settings.DockStackStyle = style;
        if (SampleDownloadsStack() is { } key) AppHost.Current.Dock?.Popups.DemoOpen(key, preview: false);
    }

    /// <summary>
    /// Eight sample files in the sandbox Downloads folder (newest first); the key of the Downloads stack icon, or null
    /// when the dock has none. Sandbox only (the walkthrough and the leak check).
    /// </summary>
    internal static string? SampleDownloadsStack()
    {
        if (!DataPaths.IsSandboxed) return null;
        var downloads = DataPaths.Downloads;
        Directory.CreateDirectory(downloads);
        var names = new[] { "報價單_2026Q4.pdf", "setup-tool-v3.2.zip", "screenshot-0412.png", "notes.txt", "firmware.bin", "會議紀錄.docx", "backup.7z", "logo.svg" };
        var t = DateTime.Now;
        foreach (var (name, i) in names.Select((n, i) => (n, i)))
        {
            var p = Path.Combine(downloads, name);
            if (!File.Exists(p)) File.WriteAllText(p, "sample");
            File.SetLastWriteTime(p, t.AddMinutes(-i * 7));
        }
        var stack = AppHost.Current.Repository.GetDockItems().FirstOrDefault(i => i.Kind == DockItemKind.FolderStack && DataPaths.PathEquals(i.Path, downloads));
        return stack == null ? null : "stack:" + stack.Id;
    }
}
