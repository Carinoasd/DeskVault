using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;

namespace DeskVault.App.Services;

/// <summary>
/// Sandbox-only resource check (--leakcheck N, tools\leakcheck.ps1): N times it opens the dashboard on every page and
/// closes it, opens the quick preview on a text file and a picture, the dry-run and license windows, switches the
/// theme to dark and back and (1.3) goes through the style presets, an accent and the wallpaper colour. Every 5 rounds
/// it logs GDI and USER objects, handles and managed memory after a full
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
        // 1.2: the dock takes part (sandbox settings only).
        var settings = AppHost.Current.Settings;
        settings.OnboardingCompleted = true;
        settings.DockEnabled = true;
        settings.DockVisibility = DockVisibility.AlwaysShow;
        // Whatever happens to be full screen on this computer does not hide the dock or the top bar during the check.
        settings.QuietOnFullScreen = false;
        // 1.3: an original gradient picture stands in for the wallpaper (a sandbox never reads the real one).
        Environment.SetEnvironmentVariable("DESKVAULT_WALLPAPER", ThemeDemoSteps.SampleWallpaper());
        AppHost.Current.SaveSettings();
        AppHost.Current.Quiet?.Evaluate();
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
            await LookRound(round);
            await DockRound(closed);
            if (round % 5 == 0 || round == rounds) Log(round, closed);
        }
        App.ExitApplication();
    }

    /// <summary>
    /// 1.3: the five style presets in turn (theme, glass, corner radius, dock style and accent each time), one of the
    /// swatches, the colour of the sandbox's stand-in wallpaper picture (read, decoded and released), and following the
    /// wallpaper switched on (system listener attached, picture read after the 600 ms wait) and off again. Ends on the
    /// classic look.
    /// </summary>
    private static async Task LookRound(int round)
    {
        foreach (var preset in Core.Theming.StylePresets.All)
        {
            Appearance.ApplyPreset(preset.Id);
            await Task.Delay(80);
        }
        Appearance.SetAccent(Core.Theming.AccentPalette.Swatches[round % Core.Theming.AccentPalette.Swatches.Count]);
        await Task.Delay(80);
        await Appearance.PickFromWallpaperAsync(notify: false);
        var host = AppHost.Current;
        host.Settings.AutoWallpaperAccent = true;
        host.SaveSettings();
        await Task.Delay(900);
        host.Settings.AutoWallpaperAccent = false;
        host.SaveSettings();
        await Task.Delay(80);
        Appearance.ApplyPreset(Core.Theming.StylePresetId.FrostMinimal);
        Appearance.SetAccent("");
        await Task.Delay(80);
    }

    /// <summary>
    /// The dock turned off and on again (every window, edge strip, timer and hook released and created anew), a live
    /// DWM preview of one of DeskVault's own windows opened and dismissed, the launchpad, a stack popped up as the grid
    /// and as a fan, minimised-window tiles with thumbnails, and the genie into the dock and back out.
    /// </summary>
    private static async Task DockRound(List<WeakReference> closed)
    {
        var host = AppHost.Current;
        if (host.Dock is not { } dock) return;
        if (dock.Window is { } old) closed.Add(new WeakReference(old));
        host.Settings.DockEnabled = false;
        host.SaveSettings();
        await Task.Delay(150);
        host.Settings.DockEnabled = true;
        host.SaveSettings();
        await Task.Delay(250);

        Views.DashboardLauncher.Show(Views.DashboardPage.Dock);
        await Task.Delay(150);
        if (Views.DashboardLauncher.Window is { } dashboard)
        {
            var hwnd = new System.Windows.Interop.WindowInteropHelper(dashboard).Handle;
            var own = new Win32.AppWindowInfo(hwnd, "DeskVault", AppHost.ExecutablePath, new PixelRect(0, 0, 800, 600), null, false, Environment.ProcessId);
            DockService.DemoWindows = () => new[] { own };
            dock.Refresh();
            if (dock.Window?.Slots.FirstOrDefault(s => s.Entry?.Windows.Any(w => w.Handle == hwnd) == true) is { } slot)
                dock.Popups.DemoOpen(slot.Key, preview: true);
            await Task.Delay(150);
            dock.Popups.DismissPreview();
            DockService.DemoWindows = null;
            closed.Add(new WeakReference(dashboard));
            foreach (var vm in dashboard.PageViewModels()) closed.Add(new WeakReference(vm));
            dashboard.Close();
        }

        Views.LaunchpadWindow.Toggle();
        await Task.Delay(200);
        if (Views.LaunchpadWindow.Current is { } launchpad)
        {
            closed.Add(new WeakReference(launchpad));
            launchpad.CloseLaunchpad();
        }
        await Task.Delay(200);
        if (dock.Window?.Slots.FirstOrDefault(s => s.Kind == Views.DockSlotKind.Stack) is { } stack)
        {
            dock.Popups.DemoOpen(stack.Key, preview: false);
            await Task.Delay(150);
            dock.Popups.DemoDismissStack();
        }
        // 1.2 add-on: the eight sample downloads as a fan and as a grid (unfold, fold back, entries released).
        if (DockDemoSteps.SampleDownloadsStack() is { } downloads)
        {
            foreach (var style in new[] { DockStackStyle.Fan, DockStackStyle.Grid })
            {
                host.Settings.DockStackStyle = style;
                dock.Popups.DemoOpen(downloads, preview: false);
                await Task.Delay(300);
                dock.Popups.DemoDismissStack();
                await Task.Delay(200);
            }
            host.Settings.DockStackStyle = DockStackStyle.Auto;
        }

        // 1.2 add-on: minimised-window tiles with in-memory thumbnails, then the genie out of a DeskVault window into
        // the dock and back (capture, overlay, mesh and texture created and released every round).
        DockDemoSteps.ShowSampleMinimized();
        await Task.Delay(200);
        DockDemoSteps.PlayGenieOnOwnWindow(restore: false);
        await Task.Delay(450);
        DockDemoSteps.PlayGenieOnOwnWindow(restore: true);
        await Task.Delay(450);
        DockService.DemoWindows = null;
        MinimizedThumbnails.Clear();
        dock.Refresh();

        // 1.2 add-on: the weather tile and card (sample report, never a request), and the top bar on and off
        // (windows, timers and foreground hook created and released; no reserved strip in the sandbox).
        DockDemoSteps.SampleWeather(true);
        await Task.Delay(200);
        dock.Popups.DemoOpenWeather();
        await Task.Delay(150);
        dock.Popups.DemoDismissWeather();
        DockDemoSteps.SampleWeather(false);
        DockDemoSteps.SampleTopBar(true);
        await Task.Delay(1300);
        DockDemoSteps.SampleTopBar(false);
        await Task.Delay(150);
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
                       $"user={Win32.ProcessResources.UserObjects()}, handles={process.HandleCount}, alive={closed.Count(w => w.IsAlive)}/{closed.Count}, " +
                       $"dwm={Win32.DwmThumbnail.LiveCount}, genie={Views.GenieOverlayWindow.LiveCount}, thumbnails={MinimizedThumbnails.Count}, " +
                       $"topBars={AppHost.Current.TopBar?.Bars.Count ?? 0}, weatherClient={AppHost.Current.Weather?.HasClient == true}, " +
                       $"wallpaperListener={AppHost.Current.WallpaperAccent?.IsListening == true}, accent={ThemeService.Accent.BaseHex}, " +
                       $"exitList={ExitResources.Shared.Count}");
    }
}
