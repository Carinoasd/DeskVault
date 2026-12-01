using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Theming;

namespace DeskVault.App.Services;

/// <summary>
/// Sandbox walkthrough of the 1.3 looks (<c>--capture … --demo --only v13_…</c>): the settings page with the five style
/// presets and the accent swatches, the colour of an original gradient picture that stands in for the wallpaper (a
/// sandboxed run never reads the real wallpaper), and every preset on the dashboard and the desktop. Registered only in
/// a sandboxed run.
/// </summary>
public static class ThemeDemoSteps
{
    public static void Register()
    {
        if (!DataPaths.IsSandboxed) return;
        Add("v13_frost", () =>
        {
            Appearance.ApplyPreset(StylePresetId.FrostMinimal);
            Views.DashboardLauncher.DemoOpenAtTop(Views.DashboardPage.Settings);
        });
        Add("v13_frost_cap", () => CaptureDashboard("69-presets-and-accent"));
        Add("v13_wallpaper", () =>
        {
            Environment.SetEnvironmentVariable("DESKVAULT_WALLPAPER", SampleWallpaper());
            _ = Appearance.PickFromWallpaperAsync(notify: true);
        });
        Add("v13_wallpaper_cap", () => CaptureDashboard("v13-wallpaper-accent"));
        // Following the wallpaper: switched on (listener attached, the picture read once), then off (listener removed).
        Add("v13_auto_on", () =>
        {
            Environment.SetEnvironmentVariable("DESKVAULT_WALLPAPER", SampleWallpaper());
            Appearance.SetAccent("#0D9488");
            AppHost.Current.Settings.AutoWallpaperAccent = true;
            AppHost.Current.SaveSettings();
        });
        Add("v13_auto_check", () => AppLogger.Info($"v13 auto: listening={AppHost.Current.WallpaperAccent?.IsListening}, accent={AppHost.Current.Settings.AccentColorHex}, " +
                                                    $"exitList={ExitResources.Shared.Count}"));
        Add("v13_auto_off", () =>
        {
            AppHost.Current.Settings.AutoWallpaperAccent = false;
            AppHost.Current.SaveSettings();
            AppLogger.Info($"v13 auto off: listening={AppHost.Current.WallpaperAccent?.IsListening}, exitList={ExitResources.Shared.Count}");
        });
        foreach (var preset in StylePresets.All)
        {
            var id = preset.Id;
            Add("v13_preset_" + id, () =>
            {
                Appearance.ApplyPreset(id);
                Views.DashboardLauncher.DemoOpenAtTop(Views.DashboardPage.Settings);
            });
            Add("v13_preset_" + id + "_cap", () =>
            {
                CaptureDashboard("v13-preset-" + id);
                DiagnosticsCapture.CaptureComposite("v13-desktop-" + id);
            });
        }
        // Every swatch in the light and the dark theme (the shades AccentPalette derived for each).
        foreach (var dark in new[] { false, true })
        {
            var theme = dark ? Core.Models.ThemeMode.Dark : Core.Models.ThemeMode.Light;
            foreach (var hex in AccentPalette.Swatches)
            {
                var name = $"v13_swatch_{(dark ? "dark" : "light")}_{hex.TrimStart('#')}";
                Add(name, () =>
                {
                    AppHost.Current.Settings.Theme = theme;
                    ThemeService.ApplyTheme(theme);
                    Appearance.SetAccent(hex);
                    Views.DashboardLauncher.DemoOpenAtTop(Views.DashboardPage.Settings);
                });
                Add(name + "_cap", () => CaptureDashboard(name.Replace('_', '-')));
            }
        }
        Add("v13_reset", () => Appearance.ApplyPreset(StylePresetId.FrostMinimal));

        // 1.3 README pictures: 69 the settings page in the classic light look, 70 "Midnight Glow" on the dashboard and the
        // desktop together, and (run with --lang ja / de) 71 / 72 the settings page in Japanese and German.
        Add("v13_shot69", () =>
        {
            Appearance.ApplyPreset(StylePresetId.FrostMinimal);
            Views.DashboardLauncher.DemoOpenAtTop(Views.DashboardPage.Settings);
        });
        Add("v13_shot69_cap", () => CaptureDashboard("69-presets-and-accent"));
        Add("v13_shot70", () =>
        {
            Appearance.ApplyPreset(StylePresetId.MidnightGlow);
            Views.DashboardLauncher.DemoOpenAtTop(Views.DashboardPage.Settings);
        });
        Add("v13_shot70_cap", () => DiagnosticsCapture.CaptureComposite("70-preset-midnight-glow", includeDashboard: true));
        Add("v13_shot_lang", () =>
        {
            Appearance.ApplyPreset(StylePresetId.FrostMinimal);
            // German: the dock page, the one with the longest labels; the others: the new looks on the settings page.
            Views.DashboardLauncher.DemoOpenAtTop(Loc.Current == "de" ? Views.DashboardPage.Dock : Views.DashboardPage.Settings);
        });
        Add("v13_shot_lang_cap", () => CaptureDashboard(Loc.Current switch
        {
            "ja" => "71-i18n-japanese",
            "de" => "72-i18n-german",
            var other => "i18n-" + other,
        }));

        // 1.3 ten languages (run with --lang): the welcome wizard of a fresh sandbox, then every dashboard page and the
        // longer settings and dock pages further down, each saved with the language in its name for the visual check.
        Add("v13_wizard_1", () => CaptureWizard(1));
        Add("v13_wizard_2", () => SetWizardStep(2));
        Add("v13_wizard_2_cap", () => CaptureWizard(2));
        Add("v13_wizard_3", () => SetWizardStep(3));
        Add("v13_wizard_3_cap", () => CaptureWizard(3));
        Add("v13_wizard_finish", () => Views.OnboardingWizard.Current?.FinishWizard());
        foreach (var page in Enum.GetValues<Views.DashboardPage>())
        {
            Add("v13_page_" + page, () => Views.DashboardLauncher.DemoOpenAtTop(page));
            Add("v13_page_" + page + "_cap", () => CaptureDashboard($"i18n-{Loc.Current}-{page}", scan: page.ToString()));
        }
        foreach (var (page, offset) in new[] { (Views.DashboardPage.Settings, 700), (Views.DashboardPage.Settings, 1400), (Views.DashboardPage.Settings, 2100),
                     (Views.DashboardPage.Dock, 700), (Views.DashboardPage.Dock, 1400), (Views.DashboardPage.Shelves, 700) })
        {
            Add($"v13_page_{page}_{offset}", () => Views.DashboardLauncher.DemoShowScrolled(page, offset));
            Add($"v13_page_{page}_{offset}_cap", () => CaptureDashboard($"i18n-{Loc.Current}-{page}-{offset}", scan: $"{page} +{offset}"));
        }
        // Quick search (its key legend is the longest line of every language) and the drop shelf with a few entries.
        Add("v13_search", () => AppHost.Current.Search?.ShowWithQuery("de"));
        Add("v13_search_cap", () => CaptureAndScan<Views.QuickSearchWindow>("search"));
        Add("v13_dropshelf", () =>
        {
            if (AppHost.Current.DropShelf is not { } shelf) return;
            shelf.ViewModel.Add(Directory.EnumerateFileSystemEntries(DataPaths.UserDesktop).Take(4));
            shelf.ShowPinned();
        });
        Add("v13_dropshelf_cap", () => CaptureAndScan<Views.DropShelfWindow>("drop shelf"));
    }

    private static void CaptureAndScan<T>(string label) where T : Window
    {
        if (Application.Current.Windows.OfType<T>().FirstOrDefault(w => w.IsVisible) is not { } w) return;
        DiagnosticsCapture.CaptureWindow(w, $"i18n-{Loc.Current}-{label.Replace(' ', '-')}");
        TruncationScan.Log(w, label);
    }

    private static void SetWizardStep(int step)
    {
        if (Views.OnboardingWizard.Current is { } w) w.ViewModel.Step = step;
    }

    private static void CaptureWizard(int step)
    {
        if (Views.OnboardingWizard.Current is not { } w) return;
        DiagnosticsCapture.CaptureWindow(w, $"i18n-{Loc.Current}-wizard{step}");
        TruncationScan.Log(w, "wizard step " + step);
    }

    private static void Add(string name, Action step) => DiagnosticsCapture.Steps.Add((name, step));

    /// <summary>Saves the dashboard as <paramref name="name"/>; with <paramref name="scan"/>, also logs every text that does not fit.</summary>
    private static void CaptureDashboard(string name, string? scan = null)
    {
        if (Views.DashboardLauncher.Window is not { } w) return;
        DiagnosticsCapture.CaptureWindow(w, name);
        if (scan != null) TruncationScan.Log(w, scan);
    }

    /// <summary>
    /// An original picture drawn here (a dusk gradient with a soft glow), saved in the sandbox home: the stand-in
    /// wallpaper whose colour the walkthrough takes.
    /// </summary>
    internal static string SampleWallpaper()
    {
        var dir = Path.Combine(DataPaths.AppDataDir, "demo");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "dusk-gradient.png");
        if (File.Exists(file)) return file;
        const int width = 1920, height = 1080;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var sky = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(1, 1),
                GradientStops =
                {
                    new GradientStop(Color.FromRgb(0x1E, 0x1B, 0x4B), 0),
                    new GradientStop(Color.FromRgb(0x7C, 0x2D, 0x8E), 0.45),
                    new GradientStop(Color.FromRgb(0xE8, 0x6A, 0x3C), 0.8),
                    new GradientStop(Color.FromRgb(0xF6, 0xA0, 0x4D), 1),
                },
            };
            dc.DrawRectangle(sky, null, new Rect(0, 0, width, height));
            var glow = new RadialGradientBrush(Color.FromArgb(0x90, 0xFF, 0xB0, 0x6A), Color.FromArgb(0, 0xFF, 0xB0, 0x6A))
            {
                Center = new Point(0.72, 0.78),
                GradientOrigin = new Point(0.72, 0.78),
                RadiusX = 0.35,
                RadiusY = 0.45,
            };
            dc.DrawRectangle(glow, null, new Rect(0, 0, width, height));
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var fs = File.Create(file)) encoder.Save(fs);
        return file;
    }
}
