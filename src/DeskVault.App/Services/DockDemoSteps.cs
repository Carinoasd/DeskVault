using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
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
            // The sandbox walkthrough never steps aside for whatever happens to be full screen on this computer.
            host.Settings.QuietOnFullScreen = false;
            host.SaveSettings();
            host.Quiet?.Evaluate();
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
        // 1.2 add-on: minimised windows (sample pictures drawn here, never a real window) and the genie played on one
        // of DeskVault's own windows: once held half way for a picture, once at full speed.
        DiagnosticsCapture.Steps.Add(("dock_minimized", ShowSampleMinimized));
        DiagnosticsCapture.Steps.Add(("dock_genie_hold", () =>
        {
            Views.GenieOverlayWindow.DemoHold = 0.55;
            PlayGenieOnOwnWindow(restore: false);
        }));
        DiagnosticsCapture.Steps.Add(("dock_genie_hold_cap", () => DiagnosticsCapture.CaptureComposite("genie-half-way")));
        DiagnosticsCapture.Steps.Add(("dock_genie_run", () =>
        {
            Views.GenieOverlayWindow.DemoRelease();
            PlayGenieOnOwnWindow(restore: false);
        }));
        DiagnosticsCapture.Steps.Add(("dock_genie_restore", () => PlayGenieOnOwnWindow(restore: true)));
        DiagnosticsCapture.Steps.Add(("dock_genie_check", () =>
            AppLogger.Info($"genie: live {Views.GenieOverlayWindow.LiveCount}, thumbnails {MinimizedThumbnails.Count}")));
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

        // 1.2 add-on (64–68): the weather from a sample report (no request), the top bar without taking room from the
        // real screen and with a stand-in program name, the recycle-bin confirmation that is never answered.
        DiagnosticsCapture.Steps.Add(("weather_on", () => SampleWeather(true)));
        DiagnosticsCapture.Steps.Add(("weather_card", () => AppHost.Current.Dock?.Popups.DemoOpenWeather()));
        DiagnosticsCapture.Steps.Add(("weather_card_close", () => AppHost.Current.Dock?.Popups.DemoDismissWeather()));
        DiagnosticsCapture.Steps.Add(("topbar_on", () => SampleTopBar(true)));
        DiagnosticsCapture.Steps.Add(("topbar_check", () =>
        {
            var bars = AppHost.Current.TopBar?.Bars ?? Array.Empty<Views.TopBarWindow>();
            AppLogger.Info($"topbar: {bars.Count} bar(s), shown {bars.Count(b => b.IsShown)}, name \"{bars.FirstOrDefault()?.AppName}\", sampling {AppHost.Current.TopBar?.IsSampling == true}");
        }));
        DiagnosticsCapture.Steps.Add(("shot_recycle", () =>
        {
            SampleTopBar(false);
            var detail = Loc.F("S.Virtual.EmptyDetail", 12, Core.Cleaners.LargeFileScanner.FormatSize(48L * 1024 * 1024));
            Views.InputDialog.DemoConfirm(Loc.T("S.Virtual.EmptyConfirm"), detail, Loc.T("S.Virtual.EmptyRecycleBin"));
        }));
        DiagnosticsCapture.Steps.Add(("shot_recycle_cap", () =>
        {
            if (System.Windows.Application.Current.Windows.OfType<Views.InputDialog>().FirstOrDefault() is { } d) DiagnosticsCapture.CaptureWindow(d, "64-recycle-confirm");
        }));
        DiagnosticsCapture.Steps.Add(("shot_recycle_close", () =>
        {
            foreach (var d in System.Windows.Application.Current.Windows.OfType<Views.InputDialog>().ToList()) d.Close();
        }));
        DiagnosticsCapture.Steps.Add(("shot_minimized", () =>
        {
            AppHost.Current.Dock?.Popups.DemoDismissStack();
            SampleTopBar(false);
            Style(DockStyle.DeepDark, DockEdge.Bottom, ThemeMode.Light, hover: null);
            ShowSampleMinimized();
            SampleWeather(true);
        }));
        DiagnosticsCapture.Steps.Add(("shot_minimized_cap", () => DiagnosticsCapture.CaptureComposite("66-dock-minimized-weather")));
        DiagnosticsCapture.Steps.Add(("shot_topbar", () =>
        {
            Style(DockStyle.Glass, DockEdge.Bottom, ThemeMode.Light, hover: null);
            SampleTopBar(true);
        }));
        DiagnosticsCapture.Steps.Add(("shot_topbar_cap", () => DiagnosticsCapture.CaptureComposite("67-topbar-and-dock")));
        DiagnosticsCapture.Steps.Add(("shot_page_v12", () => Views.DashboardLauncher.DemoShowScrolled(Views.DashboardPage.Dock, 930)));
        DiagnosticsCapture.Steps.Add(("shot_page_v12_cap", () =>
        {
            if (Views.DashboardLauncher.Window is { } w) DiagnosticsCapture.CaptureWindow(w, "68-dashboard-dock-v12");
        }));
        DiagnosticsCapture.Steps.Add(("shot_addon_reset", () =>
        {
            Views.DashboardLauncher.Window?.Close();
            SampleTopBar(false);
            SampleWeather(false);
            DockService.DemoWindows = null;
            MinimizedThumbnails.Clear();
            Style(DockStyle.Glass, DockEdge.Bottom, ThemeMode.Light, hover: null);
        }));
    }

    /// <summary>The sample city's name in the interface language (walkthrough pictures of every language).</summary>
    private static string SampleCity() => Loc.Current switch
    {
        "zh-TW" => "臺北",
        "zh-CN" => "台北",
        "ja" => "台北",
        "ko" => "타이베이",
        "ru" => "Тайбэй",
        "es" => "Taipéi",
        _ => "Taipei",
    };

    /// <summary>Notepad's name as Windows shows it in the interface language (the top bar's stand-in program).</summary>
    private static string SampleNotepad() => Loc.Current switch
    {
        "zh-TW" => "記事本",
        "zh-CN" => "记事本",
        "ja" => "メモ帳",
        "ko" => "메모장",
        "de" => "Editor",
        "ru" => "Блокнот",
        "es" => "Bloc de notas",
        "pt-BR" => "Bloco de Notas",
        "fr" => "Bloc-notes",
        _ => "Notepad",
    };

    /// <summary>
    /// The dock's weather on (sample report for Taipei, never a request: the weather service is kept off the network
    /// in the sandbox) or off again.
    /// </summary>
    internal static void SampleWeather(bool on)
    {
        if (!DataPaths.IsSandboxed) return;
        WeatherService.DemoNoNetwork = true;
        var s = AppHost.Current.Settings;
        s.DockShowWeather = on;
        s.DockWeatherCity = on ? "Taipei" : "";
        AppHost.Current.SaveSettings();
        if (!on) return;
        // After the settings have been applied (queued), the sample report.
        System.Windows.Application.Current.Dispatcher.BeginInvoke(() =>
                AppHost.Current.Weather?.DemoShow(SampleCity(), new Core.Dock.WeatherReport(21.3, 22.6, 70, 2, true, 25.1, 18.2, DateTime.Now)),
            System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>The top bar on or off; in the sandbox it reserves nothing and shows a stand-in program name.</summary>
    internal static void SampleTopBar(bool on)
    {
        if (!DataPaths.IsSandboxed) return;
        Views.TopBarWindow.NoReservation = true;
        TopBarService.DemoAppName = SampleNotepad();
        var s = AppHost.Current.Settings;
        s.QuietOnFullScreen = false;
        s.TopBarEnabled = on;
        s.TopBarVisibility = TopBarVisibility.AlwaysShow;
        AppHost.Current.SaveSettings();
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

    /// <summary>Stand-in minimised windows: two with sample thumbnails, one without (the frosted placeholder).</summary>
    internal static void ShowSampleMinimized()
    {
        if (!DataPaths.IsSandboxed) return;
        var sys = Environment.GetFolderPath(Environment.SpecialFolder.System);
        var far = new PixelRect(-30000, -30000, 800, 600);
        var others = DockService.DemoWindows?.Invoke() ?? Array.Empty<Win32.AppWindowInfo>();
        var minimized = new[]
        {
            new Win32.AppWindowInfo(new IntPtr(0x7101), "會議紀錄.txt - Notepad", Path.Combine(sys, "notepad.exe"), far, null, true, 0),
            new Win32.AppWindowInfo(new IntPtr(0x7102), "Paint", Path.Combine(sys, "mspaint.exe"), far, null, true, 0),
            new Win32.AppWindowInfo(new IntPtr(0x7103), "Command Prompt", Path.Combine(sys, "cmd.exe"), far, null, true, 0),
        };
        var all = others.Where(w => w.Handle.ToInt64() < 0x7100).Concat(minimized).ToArray();
        DockService.DemoWindows = () => all;
        MinimizedThumbnails.Set(minimized[0].Handle, GenieEffects.Thumbnail(SamplePicture(dark: false, lines: 9)));
        MinimizedThumbnails.Set(minimized[1].Handle, GenieEffects.Thumbnail(SamplePicture(dark: true, lines: 0)));
        AppHost.Current.Dock?.Refresh();
    }

    /// <summary>A made-up window picture (title bar, text lines or a canvas): no real window is ever shown.</summary>
    internal static BitmapSource SamplePicture(bool dark, int lines)
    {
        const double w = 640, h = 420;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var back = new SolidColorBrush(dark ? Color.FromRgb(0x20, 0x24, 0x2C) : Color.FromRgb(0xFB, 0xFB, 0xFC));
            var bar = new SolidColorBrush(dark ? Color.FromRgb(0x2E, 0x34, 0x40) : Color.FromRgb(0xE6, 0xE9, 0xEE));
            var ink = new SolidColorBrush(dark ? Color.FromRgb(0x8F, 0xB8, 0xFF) : Color.FromRgb(0x9A, 0xA3, 0xAF));
            dc.DrawRectangle(back, null, new Rect(0, 0, w, h));
            dc.DrawRectangle(bar, null, new Rect(0, 0, w, 44));
            for (var i = 0; i < lines; i++) dc.DrawRoundedRectangle(ink, null, new Rect(32, 76 + i * 34, 220 + (i * 97 % 300), 12), 6, 6);
            if (lines == 0)
            {
                dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xF2, 0x9D, 0x38)), null, new Point(250, 230), 110, 110);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x3A, 0x8D, 0xDE)), null, new Rect(330, 170, 200, 160));
            }
        }
        var bitmap = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>
    /// The genie on one of DeskVault's own windows (a sticky note or a shelf), into the Recycle Bin's place or back
    /// out of it; the window itself is left as it is.
    /// </summary>
    internal static void PlayGenieOnOwnWindow(bool restore)
    {
        var host = AppHost.Current;
        if (!DataPaths.IsSandboxed || host.Dock?.Window is not { } dock) return;
        var own = System.Windows.Application.Current.Windows.OfType<System.Windows.Window>()
            .FirstOrDefault(w => w.IsVisible && w is Views.StickyNoteWindow or Views.ShelfBoxWindow);
        if (own == null) return;
        var hwnd = new System.Windows.Interop.WindowInteropHelper(own).Handle;
        var frame = Win32.GenieFrameCapture.TryCapture(hwnd, GenieEffects.AnimationSize);
        var bounds = Win32.GenieFrameCapture.VisibleBounds(hwnd);
        var picture = frame != null ? GenieEffects.ToBitmap(frame) : GenieEffects.GlassCard(null, bounds.Width, bounds.Height, false);
        var slots = dock.Slots;
        var into = slots.FirstOrDefault(s => s.Kind == Views.DockSlotKind.RecycleBin) ?? slots.Last();
        var rect = dock.ScreenRectOf(into);
        AppLogger.Info($"genie: {(restore ? "restore" : "minimise")} picture {(frame != null ? $"{frame.Width}x{frame.Height}" : "card")}");
        Views.GenieOverlayWindow.Play(picture, bounds, new Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2), host.Settings.DockEdge, restore,
            host.Settings.DockMinimizeEffect, () => AppLogger.Info("genie: finished"));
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
