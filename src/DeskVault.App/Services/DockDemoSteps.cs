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
        DiagnosticsCapture.Steps.Add(("dock_stack", () =>
        {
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
            if (stack != null) AppHost.Current.Dock?.Popups.DemoOpen("stack:" + stack.Id, preview: false);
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
    }
}
