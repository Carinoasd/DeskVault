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
                new Win32.AppWindowInfo(new IntPtr(0x7003), "Calculator", Path.Combine(sys, "calc.exe"), far, null, false, 0),
                new Win32.AppWindowInfo(new IntPtr(0x7004), "Task Manager", Path.Combine(sys, "taskmgr.exe"), far, null, false, 0),
            };
            host.Settings.DockEnabled = true;
            host.Settings.DockVisibility = DockVisibility.AlwaysShow;
            host.SaveSettings();
        }));
        DiagnosticsCapture.Steps.Add(("dock_wave", () => AppHost.Current.Dock?.Window?.DemoHover(5)));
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
