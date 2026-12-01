using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace DeskVault.Core.Tests;

/// <summary>
/// 1.3 static audits of the wallpaper colour: the picture file is only read (shared, never locked or written), decoded
/// to a thumbnail of at most 96 px with every COM object released, the screen is never captured, the path is never
/// logged, and a sandboxed run never sees the real wallpaper.
/// </summary>
public class ThemeAccentAuditTests
{
    private static string RepoRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static string Src(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { RepoRoot(), "src" }.Concat(parts).ToArray())).Replace("\r\n", "\n");

    [Fact]
    public void WallpaperExtractor_OnlyReadsThePictureFile_AndNeverTheScreen()
    {
        var x = Src("DeskVault.Win32", "WallpaperAccentExtractor.cs");
        Assert.Contains("new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete", x);
        Assert.Contains("SPI_GETDESKWALLPAPER = 0x0073", x);
        Assert.Contains("\"TranscodedWallpaper\"", x);
        Assert.Contains("public const int SampleSize = 96;", x);
        Assert.Contains("DominantColor.FitWithin(", x);
        Assert.Contains("scaler.Initialize(frame, (uint)tw, (uint)th, WICBitmapInterpolationModeFant)", x);
        // The file is closed before decoding starts, and every COM object is released in finally.
        var read = DockAppAuditTests.MethodBody(x, "public static PixelSample? ReadSample(");
        Assert.True(read.IndexOf("stream.ReadExactly(data);", StringComparison.Ordinal) < read.IndexOf("return Decode(", StringComparison.Ordinal));
        var decode = DockAppAuditTests.MethodBody(x, "private static PixelSample? Decode(");
        var final = decode[decode.IndexOf("finally", StringComparison.Ordinal)..];
        foreach (var com in new[] { "converter", "scaler", "frame", "decoder", "stream", "factory" }) Assert.Contains($"Release({com});", final);
        Assert.Contains("Marshal.FinalReleaseComObject(com)", x);
        // Arrays in COM interface methods are SAFEARRAYs unless marked: WIC would write the pixels over one and corrupt
        // the heap. Every pixel buffer is a plain C array of the declared size.
        Assert.DoesNotMatch(@"\[Out\] byte\[\]", x);
        Assert.Equal(3, Regex.Matches(x, @"\[Out, MarshalAs\(UnmanagedType\.LPArray, SizeParamIndex = 2\)\] byte\[\] pbBuffer").Count);
        // No screen capture, no writing, no path in the log (the code itself, not the comments that say so).
        var code = Code(x);
        Assert.DoesNotMatch(@"BitBlt|CopyFromScreen|GetDC\(|GetWindowDC|PrintWindow|CreateCompatibleBitmap", code);
        Assert.DoesNotMatch(@"File\.Write|File\.Create|FileAccess\.Write|FileMode\.Create|\.Save\(", code);
        foreach (Match m in Regex.Matches(x, @"AppLogger\.\w+\(([^;]*)\);")) Assert.DoesNotContain("path", m.Groups[1].Value, StringComparison.OrdinalIgnoreCase);
        // A sandbox uses the stand-in picture only.
        Assert.Contains("if (DataPaths.SandboxWallpaper is { } sandbox) return", DockAppAuditTests.MethodBody(x, "public static string? WallpaperPath()"));
        Assert.Contains("DESKVAULT_WALLPAPER", Src("DeskVault.Core", "Infrastructure", "DataPaths.cs"));
    }

    [Fact]
    public void NoScreenCapture_IsAddedAnywhereForTheAccent()
    {
        // GenieFrameCapture (1.2) is the only file allowed to read pixels of a window; the colour engine never does.
        foreach (var file in new[] { Src("DeskVault.Core", "Theming", "DominantColor.cs"), Src("DeskVault.Core", "Theming", "AccentPalette.cs"),
                     Src("DeskVault.Core", "Theming", "StylePresets.cs"), Src("DeskVault.Core", "Theming", "ColorMath.cs") })
            Assert.DoesNotMatch(@"BitBlt|CopyFromScreen|PrintWindow|DllImport", Code(file));
    }

    // ------------------------------------------------------------------ the accent in the app

    /// <summary>
    /// The surfaces AccentPalette guarantees its shades on are the app's real ones (read from ThemeService and DockTheme),
    /// so a later change to a window, card or top bar colour cannot silently leave the accent unreadable.
    /// </summary>
    [Fact]
    public void PaletteSurfaces_AreTheAppsRealSurfaces()
    {
        var theme = Src("DeskVault.App", "Services", "ThemeService.cs");
        (string Light, string Dark) Set(string key)
        {
            var m = Regex.Match(theme, @"Set\(""" + Regex.Escape(key) + @""", ""(#[0-9A-F]{6})"", ""(#[0-9A-F]{6})""\)");
            Assert.True(m.Success, key);
            return (m.Groups[1].Value, m.Groups[2].Value);
        }
        var text = new[] { "DV.CardBackground", "DV.WindowBackground", "DV.CardHover", "NavigationViewContentBackground", "LayerFillColorDefaultBrush",
            "ApplicationBackgroundBrush", "CardBackgroundFillColorDefaultBrush", "CardBackgroundFillColorSecondaryBrush" };
        Assert.Equal(text.Select(k => Set(k).Light).Distinct().OrderBy(x => x), Theming.AccentPalette.Surfaces.LightText.OrderBy(x => x));
        Assert.Equal(text.Select(k => Set(k).Dark).Distinct().OrderBy(x => x), Theming.AccentPalette.Surfaces.DarkText.OrderBy(x => x));
        Assert.Equal("#FFFFFF", Set("AccentButtonForeground").Light);

        var dock = DockAppAuditTests.Palette();
        Assert.Equal(new[] { dock["TopBar.Glass.Background"].Light, dock["TopBar.Flat.Background"].Light }, Theming.AccentPalette.Surfaces.LightBar);
        Assert.Equal(new[] { dock["TopBar.Glass.Background"].Dark, dock["TopBar.Flat.Background"].Dark, dock["TopBar.DeepDark.Background"].Light, dock["TopBar.DeepDark.Background"].Dark },
            Theming.AccentPalette.Surfaces.DarkBar);
    }

    /// <summary>The dock keys that follow the accent hold the classic palette's values, which the 1.2 dock audits check.</summary>
    [Fact]
    public void DockTheme_ClassicEntries_AreTheClassicPalette_AndOverridesComeFirst()
    {
        var dock = DockAppAuditTests.Palette();
        foreach (var (key, value) in Theming.AccentPalette.Classic.DockResources) Assert.Equal(value, dock[key]);
        var source = Src("DeskVault.App", "Services", "DockTheme.cs");
        Assert.Contains("public static void UseAccent(AccentPalette palette) => _accent = palette.DockResources;", source);
        Assert.Contains("_accent.TryGetValue(key, out var accent) ? (dark ? accent.Dark : accent.Light)", DockAppAuditTests.MethodBody(source, "public static string Hex("));
    }

    /// <summary>
    /// Dock, launchpad, fan stack and top bar with every accent: white text on the selected pill and capsule, the lit top bar
    /// glyph on all three bar styles in both themes (over a black and a white desktop), WCAG AA.
    /// </summary>
    [Fact]
    public void DockColours_WithEveryAccent_MeetWcagAA()
    {
        var p = DockAppAuditTests.Palette();
        var failures = new List<string>();
        foreach (var accent in SourceAuditTests.AccentPalettes())
        {
            var d = accent.DockResources;
            void Check(string what, string text, string surface)
            {
                var ratio = DockAppAuditTests.WorstContrast(text, surface);
                if (ratio < 4.5) failures.Add($"{accent.BaseHex} {what}: {text} on {surface} = {ratio:0.00}:1");
            }
            foreach (var dark in new[] { false, true })
            {
                Check("pill", dark ? p["Launchpad.PillSelectedText"].Dark : p["Launchpad.PillSelectedText"].Light, dark ? d["Launchpad.PillSelected"].Dark : d["Launchpad.PillSelected"].Light);
                Check("fan", dark ? p["Fan.Label.SelectedText"].Dark : p["Fan.Label.SelectedText"].Light, dark ? d["Fan.Label.Selected"].Dark : d["Fan.Label.Selected"].Light);
                foreach (var style in new[] { "Glass", "Flat" })
                    Check("top bar " + style, dark ? d["TopBar.Active"].Dark : d["TopBar.Active"].Light, dark ? p[$"TopBar.{style}.Background"].Dark : p[$"TopBar.{style}.Background"].Light);
                Check("top bar DeepDark", d["TopBar.Active"].Dark, dark ? p["TopBar.DeepDark.Background"].Dark : p["TopBar.DeepDark.Background"].Light);
            }
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures.Take(40)));
    }

    [Fact]
    public void ThemeService_AppliesTheAccentEverywhere_AndKeepsItAcrossThemeChanges()
    {
        var theme = Src("DeskVault.App", "Services", "ThemeService.cs");
        Assert.Contains("public static void ApplyTheme(ThemeMode mode) => ApplyTheme(mode, Accent);", theme);
        Assert.Contains("public static void ApplyAccent(string? accentHex) => ApplyTheme(Mode, accentHex);", theme);
        var apply = DockAppAuditTests.MethodBody(theme, "private static void ApplyTheme(ThemeMode mode, AccentPalette accent)");
        Assert.Contains("ApplicationAccentColorManager.Apply(ToColor(accent.SystemAccent(dark))", apply);
        // Glass, dock and launchpad take the accent before anyone hears about the change.
        Assert.True(apply.IndexOf("ApplyGlassAccent();", StringComparison.Ordinal) < apply.IndexOf("ThemeChanged?.Invoke", StringComparison.Ordinal));
        Assert.True(apply.IndexOf("DockTheme.UseAccent(accent);", StringComparison.Ordinal) < apply.IndexOf("ThemeChanged?.Invoke", StringComparison.Ordinal));
        Assert.Contains("foreach (var (key, hex) in Accent.GlassResources(_material)) res[key] = Brush(hex);", theme);
        Assert.Contains("ApplyGlassAccent();", DockAppAuditTests.MethodBody(theme, "public static void ApplyMaterial("));
        Assert.DoesNotContain("005FB8", Code(theme));
        // Start-up, a restored backup and an imported settings file bring their accent along.
        Assert.Contains("ThemeService.ApplyTheme(settings.Theme, settings.AccentColorHex);", Src("DeskVault.App", "App.xaml.cs"));
        Assert.Contains("ThemeService.ApplyTheme(restored.Theme, restored.AccentColorHex);", Src("DeskVault.App", "Services", "AppHost.cs"));
        Assert.Contains("ThemeService.ApplyTheme(backup.Settings.Theme, backup.Settings.AccentColorHex);",
            Src("DeskVault.App", "ViewModels", "Dashboard", "HistorySettingsViewModels.cs"));
    }

    /// <summary>
    /// "Follow the wallpaper": the system listener exists only while the setting is on, waits 600 ms, reads the picture off
    /// the UI thread, and is removed on Dispose (AppHost disposes the service) and by ExitResources on a forced exit.
    /// </summary>
    [Fact]
    public void WallpaperListener_IsDebounced_AndReleasedOnEveryExitPath()
    {
        var s = Src("DeskVault.App", "Services", "WallpaperAccentService.cs");
        Assert.Contains("TimeSpan.FromMilliseconds(600)", s);
        Assert.Single(Regex.Matches(s, @"SystemEvents\.UserPreferenceChanged \+= "));
        Assert.Contains("SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged", s);
        Assert.Contains("ExitResources.Shared.Register(\"Wallpaper colour listener\", Unsubscribe)", s);
        Assert.Contains("if (e.Category != UserPreferenceCategory.Desktop) return;", s);
        Assert.Contains("await Task.Run(Win32.WallpaperAccentExtractor.ExtractAccentHex)", s);
        var sync = DockAppAuditTests.MethodBody(s, "private bool Sync()");
        Assert.True(sync.IndexOf("AutoWallpaperAccent", StringComparison.Ordinal) < sync.IndexOf("UserPreferenceChanged +=", StringComparison.Ordinal));
        var dispose = DockAppAuditTests.MethodBody(s, "public void Dispose()");
        Assert.Contains("Detach();", dispose);
        Assert.Contains("SettingsChanged -= OnSettingsChanged", dispose);
        Assert.Contains("registration.Dispose();", DockAppAuditTests.MethodBody(s, "private void Detach()"));
        var host = Src("DeskVault.App", "Services", "AppHost.cs");
        Assert.Contains("WallpaperAccent?.Dispose();", DockAppAuditTests.MethodBody(host, "public void Dispose()"));
        Assert.Contains("WallpaperAccent.Start();", host);
        // A hand-picked colour or a preset ends following the wallpaper.
        var appearance = Src("DeskVault.App", "Services", "Appearance.cs");
        Assert.Contains("s.AutoWallpaperAccent = false;", DockAppAuditTests.MethodBody(appearance, "public static void SetAccent("));
        Assert.Contains("settings.AutoWallpaperAccent = false;", Src("DeskVault.Core", "Theming", "StylePresets.cs"));
    }

    [Fact]
    public void SettingsPage_OffersThePresets_TheSwatches_AndTheWallpaperColour()
    {
        var page = Src("DeskVault.App", "Views", "Pages", "SettingsPage.xaml");
        var wireframes = Src("DeskVault.App", "Themes", "Wireframes.xaml");
        foreach (var id in Enum.GetNames<Theming.StylePresetId>())
        {
            Assert.Contains($"Preview=\"{{StaticResource WF.Preset.{id}}}\"", page);
            Assert.Contains($"ConverterParameter={id}}}\"", page);
            Assert.Contains($"CommandParameter=\"{id}\"", page);
            Assert.Contains($"x:Key=\"WF.Preset.{id}\"", wireframes);
        }
        foreach (var binding in new[] { "ItemsSource=\"{Binding Swatches}\"", "Command=\"{Binding PickFromWallpaperCommand}\"", "Command=\"{Binding ResetAccentCommand}\"",
                     "IsChecked=\"{Binding AutoWallpaperAccent}\"", "DataContext.PickAccentCommand", "{Binding HasCustomAccent" })
            Assert.Contains(binding, page);
        // The presets and the accent come first on the page, before the dashboard theme and the glass.
        Assert.True(page.IndexOf("S.Preset.Title", StringComparison.Ordinal) < page.IndexOf("S.Accent.Section", StringComparison.Ordinal));
        Assert.True(page.IndexOf("S.Accent.Section", StringComparison.Ordinal) < page.IndexOf("S.Set.Theme}", StringComparison.Ordinal));
        Assert.True(page.IndexOf("S.Set.Theme}", StringComparison.Ordinal) < page.IndexOf("S.Set.Material}", StringComparison.Ordinal));
        var vm = Src("DeskVault.App", "ViewModels", "Dashboard", "HistorySettingsViewModels.cs");
        Assert.Contains("SelectedPreset = StylePresets.Match(s);", vm);
        Assert.Contains("AccentPalette.Swatches", vm);
    }

    /// <summary>Source without its comment lines.</summary>
    internal static string Code(string source) =>
        string.Join("\n", source.Split('\n').Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
}
