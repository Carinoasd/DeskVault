using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;

namespace DeskVault.App.Services;

/// <summary>
/// Sandbox-only resource check (--leakcheck N, tools\leakcheck.ps1): N times it opens the dashboard on every page and
/// closes it, opens the quick preview on a text file and a picture, the dry-run and license windows, and switches the
/// theme to dark and back. Every 5 rounds it logs GDI and USER objects, handles and managed memory after a full
/// collection, and how many of the closed dashboards and their page view models are still alive. Then it exits.
/// </summary>
internal static class LeakProbe
{
    public static void Schedule(Dispatcher dispatcher, int rounds) =>
        dispatcher.BeginInvoke(() => _ = RunAsync(rounds), DispatcherPriority.ApplicationIdle);

    private static async Task RunAsync(int rounds)
    {
        var closed = new List<WeakReference>();
        var samples = DemoSteps.CreatePreviewSamples();
        await Task.Delay(1500);
        Log(0, closed);
        for (var round = 1; round <= rounds; round++)
        {
            foreach (var page in Enum.GetValues<Views.DashboardPage>())
            {
                Views.DashboardLauncher.Show(page);
                await Task.Delay(120);
            }
            if (Views.DashboardLauncher.Window is { } window)
            {
                closed.Add(new WeakReference(window));
                foreach (var vm in window.PageViewModels()) closed.Add(new WeakReference(vm));
                window.Close();
            }
            await Task.Delay(100);

            Views.QuickPreviewWindow.ShowFor(samples, 0);
            await Task.Delay(150);
            Views.QuickPreviewWindow.ShowFor(samples, 1);
            await Task.Delay(150);
            Views.QuickPreviewWindow.CloseCurrent();

            Views.DryRunPreviewDialog.ShowPlan(AppHost.Current.Coordinator.Preview(applyCooldown: false));
            Views.LicenseWindow.ShowWindow();
            await Task.Delay(150);
            foreach (var w in Application.Current.Windows.OfType<Window>()
                         .Where(w => w is Views.DryRunPreviewDialog or Views.LicenseWindow).ToList())
            {
                closed.Add(new WeakReference(w));
                w.Close();
            }

            ThemeService.ApplyTheme(ThemeMode.Dark);
            await Task.Delay(100);
            ThemeService.ApplyTheme(ThemeMode.Light);
            await Task.Delay(100);
            if (round % 5 == 0 || round == rounds) Log(round, closed);
        }
        App.ExitApplication();
    }

    private static void Log(int round, List<WeakReference> closed)
    {
        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }
        using var process = Process.GetCurrentProcess();
        AppLogger.Info($"leakcheck {round}: managed={GC.GetTotalMemory(true) / 1024} KB, gdi={Win32.ProcessResources.GdiObjects()}, " +
                       $"user={Win32.ProcessResources.UserObjects()}, handles={process.HandleCount}, alive={closed.Count(w => w.IsAlive)}/{closed.Count}");
    }
}
