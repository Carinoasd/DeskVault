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
    }

    private static void Add(string name, Action step) => DiagnosticsCapture.Steps.Add((name, step));

    private static void CaptureDashboard(string name)
    {
        if (Views.DashboardLauncher.Window is { } w) DiagnosticsCapture.CaptureWindow(w, name);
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
