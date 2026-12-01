using DeskVault.Core.Backup;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Core.Storage;
using DeskVault.Core.Theming;

namespace DeskVault.Core.Tests;

/// <summary>
/// 1.3 colour engine: the accent palette reaches WCAG AA on every hue of the colour wheel and on extreme colours, the
/// wallpaper colour is picked from colourful pixels only, and the five looks apply only what makes up a look.
/// </summary>
public class ThemingTests : IDisposable
{
    private readonly Sandbox _sb = new();

    public void Dispose() => _sb.Dispose();

    // ------------------------------------------------------------------ accent palette

    /// <summary>Every hue in 5° steps at several saturations and lightnesses, plus black, white, greys and neon colours.</summary>
    public static IEnumerable<Rgb> TortureColours()
    {
        foreach (var h in Enumerable.Range(0, 72).Select(i => i * 5.0))
            foreach (var s in new[] { 0.25, 0.5, 0.75, 1.0 })
                foreach (var l in new[] { 0.08, 0.2, 0.35, 0.5, 0.65, 0.8, 0.95 })
                    yield return ColorMath.FromHsl(h, s, l);
        foreach (var hex in new[]
                 {
                     "#000000", "#FFFFFF", "#808080", "#C0C0C0", "#404040", "#F3F4F8", "#1C1E24", "#7F7F7F",
                     "#00FF00", "#FFFF00", "#00FFFF", "#FF00FF", "#FF0000", "#0000FF", "#39FF14", "#CCFF00", "#FF6EC7", "#FFF700",
                     "#FDE68A", "#0A0A40", "#2B7DE9", "#0EA5E9", "#5B65DC", "#0F6CBD", "#005FB9", "#005FB7",
                 })
            yield return Rgb.Parse(hex);
        foreach (var hex in AccentPalette.Swatches.Concat(StylePresets.All.Select(p => p.AccentHex))) yield return Rgb.Parse(hex);
    }

    /// <summary>Every guaranteed pairing of one palette; failures are collected with their ratio.</summary>
    internal static List<string> Unreadable(AccentPalette p, double minimum = AccentPalette.TargetContrast)
    {
        var failures = new List<string>();
        void Check(string what, string text, string surface)
        {
            var ratio = new Surface(surface).WorstContrast(Rgb.Parse(text));
            if (ratio < minimum) failures.Add($"{p.BaseHex} {what}: {text} on {surface} = {ratio:0.000}:1");
        }
        foreach (var (theme, shades, textSurfaces, barSurfaces) in new[]
                 {
                     ("light", p.Light, AccentPalette.Surfaces.LightText, AccentPalette.Surfaces.LightBar),
                     ("dark", p.Dark, AccentPalette.Surfaces.DarkText, AccentPalette.Surfaces.DarkBar),
                 })
        {
            foreach (var (name, fill) in new[] { ("button", shades.Button), ("hover", shades.ButtonHover), ("pressed", shades.ButtonPressed) })
                Check($"{theme} white on {name}", "#FFFFFF", fill);
            foreach (var surface in textSurfaces.Append(shades.Soft)) Check($"{theme} accent text", shades.Text, surface);
            Check($"{theme} text on the accent", shades.OnText, shades.Text);
            foreach (var surface in barSurfaces) Check($"{theme} top bar", shades.BarActive, surface);
        }
        return failures;
    }

    [Fact]
    public void Palette_OnTheWholeColourWheel_AndExtremeColours_ReachesWcagAA()
    {
        var failures = new List<string>();
        var count = 0;
        foreach (var colour in TortureColours())
        {
            var palette = AccentPalette.Derive(colour);
            failures.AddRange(Unreadable(palette));
            count++;
        }
        Assert.True(count > 2000, "too few colours tested: " + count);
        Assert.True(failures.Count == 0, failures.Count + " pairings below " + AccentPalette.TargetContrast + ":1\n" + string.Join("\n", failures.Take(40)));
    }

    [Fact]
    public void Palette_AllRequiredPairings_AreAtLeastWcagAA_45()
    {
        // The requirement itself (4.5:1); the derivation aims at 4.6:1.
        Assert.True(AccentPalette.TargetContrast >= AccentPalette.RequiredContrast);
        var failures = TortureColours().SelectMany(c => Unreadable(AccentPalette.Derive(c), AccentPalette.RequiredContrast)).ToList();
        Assert.Empty(failures);
    }

    [Fact]
    public void ClassicPalette_KeepsTheHandTunedColours_AndIsReadableToo()
    {
        var c = AccentPalette.Classic;
        Assert.True(c.IsClassic);
        Assert.Equal("#005FB8", c.BaseHex);
        Assert.Equal(new AccentShades("#005FB8", "#1A6FC2", "#2A76BF", "#005FB8", "#E1ECF7", "#FFFFFF", "#005FB8", "#7FB4E8", "#7FA8D6"), c.Light);
        Assert.Equal(new AccentShades("#1B75D0", "#1A6CC0", "#155DA8", "#4CC2FF", "#1F3B57", "#00131F", "#8FC3FF", "#99CCFF", "#4C8FD6"), c.Dark);
        Assert.Equal("#8FD3FF", c.ClearGlass);
        Assert.Empty(Unreadable(c));
        // The resource values the classic palette hands out are the ones DeskVault 1.2 drew.
        Assert.Equal(("#005FB8", "#1B75D0"), c.ThemeResources["ToggleSwitchFillOn"]);
        Assert.Equal(("#1A005FB8", "#24FFFFFF"), c.ThemeResources["Popup.Hover"]);
        Assert.Equal(("#2E005FB8", "#3AFFFFFF"), c.ThemeResources["Popup.Selected"]);
        Assert.Equal(("#33005FB8", "#3A4CC2FF"), c.DockResources["Launchpad.Selection"]);
        Assert.Equal(("#FF7FB4E8", "#FF99CCFF"), c.DockResources["Fan.Label.SelectedBorder"]);
        Assert.Equal("#30005FB8", c.GlassResources(BoxMaterial.Frost)["Glass.Marquee"]);
        Assert.Equal("#384CC2FF", c.GlassResources(BoxMaterial.Dark)["Glass.Marquee"]);
        Assert.Equal("#408FD3FF", c.GlassResources(BoxMaterial.Clear)["Glass.Marquee"]);
        Assert.Equal("#4CC2FF", c.SystemAccent(dark: true));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("blue")]
    [InlineData("#12345")]
    [InlineData("#GGGGGG")]
    [InlineData("#005fb8")]
    [InlineData("005FB8")]
    public void Palette_ForAnEmptyInvalidOrClassicValue_IsTheClassicBlue(string? hex)
    {
        Assert.Same(AccentPalette.Classic, AccentPalette.For(hex));
    }

    [Fact]
    public void Palette_ForAColour_IsDerivedFromIt_AndKeepsItsHue()
    {
        var p = AccentPalette.For(" #2b7de9 ");
        Assert.False(p.IsClassic);
        Assert.Equal("#2B7DE9", p.BaseHex);
        foreach (var colour in TortureColours().Where(c => ColorMath.ToHsl(c) is { S: >= 0.5, L: >= 0.2 and <= 0.8 }))
        {
            var hue = ColorMath.ToHsl(colour).H;
            var palette = AccentPalette.Derive(colour);
            foreach (var shade in new[] { palette.Light.Button, palette.Light.Text, palette.Dark.Button, palette.Dark.Text })
            {
                var (h, s, _) = ColorMath.ToHsl(Rgb.Parse(shade));
                if (s < 0.2) continue;
                var diff = Math.Abs(h - hue) % 360;
                Assert.True(Math.Min(diff, 360 - diff) <= 6, $"{colour.Hex} -> {shade}: hue {hue:0} became {h:0}");
            }
        }
    }

    [Fact]
    public void Palette_HoverAndPressed_AreVisiblyDifferentFromTheButton()
    {
        foreach (var colour in TortureColours())
        {
            var p = AccentPalette.Derive(colour);
            foreach (var shades in new[] { p.Light, p.Dark })
            {
                Assert.NotEqual(shades.Button, shades.ButtonHover);
                Assert.NotEqual(shades.Button, shades.ButtonPressed);
                Assert.NotEqual(shades.ButtonHover, shades.ButtonPressed);
            }
        }
    }

    [Fact]
    public void Palette_ResourceMaps_AreCompleteAndWellFormed()
    {
        foreach (var p in new[] { AccentPalette.Classic, AccentPalette.Derive(Rgb.Parse("#D97706")) })
        {
            Assert.Equal(23, p.ThemeResources.Count);
            Assert.Equal(5, p.DockResources.Count);
            foreach (var (key, (light, dark)) in p.ThemeResources.Concat(p.DockResources))
                foreach (var hex in new[] { light, dark })
                    Assert.Matches(@"^#([0-9A-F]{2})?[0-9A-F]{6}$", hex);
            // Buttons, switches and check boxes share one shade per state.
            foreach (var state in new[] { ("AccentButtonBackground", "ToggleSwitchFillOn", "CheckBoxCheckBackgroundFillChecked"),
                         ("AccentButtonBackgroundPointerOver", "ToggleSwitchFillOnPointerOver", "CheckBoxCheckBackgroundFillCheckedPointerOver"),
                         ("AccentButtonBackgroundPressed", "ToggleSwitchFillOnPressed", "CheckBoxCheckBackgroundFillCheckedPressed") })
            {
                Assert.Equal(p.ThemeResources[state.Item1], p.ThemeResources[state.Item2]);
                Assert.Equal(p.ThemeResources[state.Item1], p.ThemeResources[state.Item3]);
            }
            foreach (var material in Enum.GetValues<BoxMaterial>())
                Assert.True(p.GlassResources(material).ContainsKey("Glass.Accent"));
        }
    }

    [Fact]
    public void Swatches_AreTheEightOfferedColours_AndAllReadable()
    {
        Assert.Equal(new[] { "#005FB8", "#2B7DE9", "#0284C7", "#0D9488", "#D97706", "#DC2626", "#9333EA", "#4F46E5" }, AccentPalette.Swatches);
        foreach (var hex in AccentPalette.Swatches) Assert.Empty(Unreadable(AccentPalette.For(hex)));
    }

    [Theory]
    [InlineData("#abc", "#AABBCC")]
    [InlineData("2B7DE9", "#2B7DE9")]
    [InlineData(" #0d9488 ", "#0D9488")]
    [InlineData("#0D948", "")]
    [InlineData("#1234567", "")]
    [InlineData(null, "")]
    public void NormalizeHex_AcceptsTheUsualSpellings(string? input, string expected) =>
        Assert.Equal(expected, AccentPalette.NormalizeHex(input));

    [Fact]
    public void Hsl_RoundTrips_AndContrastMatchesKnownValues()
    {
        foreach (var hex in new[] { "#005FB8", "#D97706", "#0D9488", "#9333EA", "#808080", "#000000", "#FFFFFF", "#FF0000" })
        {
            var c = Rgb.Parse(hex);
            var (h, s, l) = ColorMath.ToHsl(c);
            Assert.Equal(c, ColorMath.FromHsl(h, s, l));
        }
        Assert.Equal(21.0, ColorMath.Contrast(Rgb.Parse("#000000"), Rgb.Parse("#FFFFFF")), 3);
        Assert.Equal(6.31, ColorMath.Contrast(Rgb.Parse("#FFFFFF"), Rgb.Parse("#005FB8")), 2);
        // A translucent surface is judged over black and over white.
        Assert.Equal(2, new Surface("#E6F3F5F9").Luminances.Count);
        Assert.Single(new Surface("#F3F4F8").Luminances);
    }

    // ------------------------------------------------------------------ wallpaper colour

    private static byte[] Solid(int w, int h, Rgb c, byte alpha = 255)
    {
        var px = new byte[w * h * 4];
        for (var i = 0; i < w * h; i++) (px[i * 4], px[i * 4 + 1], px[i * 4 + 2], px[i * 4 + 3]) = (c.B, c.G, c.R, alpha);
        return px;
    }

    private static void Paint(byte[] px, int w, int x0, int y0, int x1, int y1, Rgb c)
    {
        for (var y = y0; y < y1; y++)
            for (var x = x0; x < x1; x++)
                (px[(y * w + x) * 4], px[(y * w + x) * 4 + 1], px[(y * w + x) * 4 + 2], px[(y * w + x) * 4 + 3]) = (c.B, c.G, c.R, 255);
    }

    private static double HueDistance(double a, double b)
    {
        var d = Math.Abs(a - b) % 360;
        return Math.Min(d, 360 - d);
    }

    [Fact]
    public void DominantColour_OfASingleColour_KeepsItsHue_InAComfortableRange()
    {
        var result = DominantColor.Extract(Solid(96, 54, Rgb.Parse("#3366CC")), 96, 54);
        Assert.NotNull(result);
        var (h, s, l) = ColorMath.ToHsl(result.Value);
        Assert.True(HueDistance(h, ColorMath.ToHsl(Rgb.Parse("#3366CC")).H) < 3, $"hue {h}");
        Assert.InRange(s, DominantColor.MinResultSaturation - 0.01, DominantColor.MaxResultSaturation + 0.01);
        Assert.InRange(l, DominantColor.MinResultLightness - 0.01, DominantColor.MaxResultLightness + 0.01);
    }

    [Fact]
    public void DominantColour_OfAGradient_IsItsHue()
    {
        // Deep navy to light sky blue, left to right.
        const int w = 96, h = 54;
        var px = new byte[w * h * 4];
        var from = Rgb.Parse("#1E3A8A");
        var to = Rgb.Parse("#60A5FA");
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var t = x / (double)(w - 1);
                var c = new Rgb((byte)(from.R + (to.R - from.R) * t), (byte)(from.G + (to.G - from.G) * t), (byte)(from.B + (to.B - from.B) * t));
                Paint(px, w, x, y, x + 1, y + 1, c);
            }
        var result = DominantColor.Extract(px, w, h);
        Assert.NotNull(result);
        Assert.InRange(ColorMath.ToHsl(result.Value).H, 210, 232);
    }

    [Fact]
    public void DominantColour_PicksTheLargerColourfulArea()
    {
        const int w = 100, h = 50;
        var px = Solid(w, h, Rgb.Parse("#E07B39"));
        Paint(px, w, 70, 0, 100, 50, Rgb.Parse("#14B8A6"));
        var result = DominantColor.Extract(px, w, h)!.Value;
        Assert.True(HueDistance(ColorMath.ToHsl(result).H, ColorMath.ToHsl(Rgb.Parse("#E07B39")).H) < 8);
    }

    [Theory]
    [InlineData("#000000")]
    [InlineData("#FFFFFF")]
    [InlineData("#808080")]
    [InlineData("#1A1A1A")]
    [InlineData("#F7F7F7")]
    [InlineData("#7A8088")]
    public void DominantColour_OfABlackWhiteOrGreyPicture_IsNone(string hex)
    {
        Assert.Null(DominantColor.Extract(Solid(64, 64, Rgb.Parse(hex)), 64, 64));
    }

    [Fact]
    public void DominantColour_NeedsEnoughColour_AndIgnoresTransparentPixels()
    {
        const int w = 100, h = 100;
        var grey = Solid(w, h, Rgb.Parse("#9A9A9A"));
        Paint(grey, w, 0, 0, 10, 10, Rgb.Parse("#DC2626")); // 1 %: a tiny red corner is not the wallpaper's colour
        Assert.Null(DominantColor.Extract(grey, w, h));
        Paint(grey, w, 0, 0, 30, 30, Rgb.Parse("#DC2626")); // 9 %
        var red = DominantColor.Extract(grey, w, h);
        Assert.NotNull(red);
        Assert.True(HueDistance(ColorMath.ToHsl(red.Value).H, 0) < 6);

        // Transparent green pixels do not count.
        Assert.Null(DominantColor.Extract(Solid(20, 20, Rgb.Parse("#22C55E"), alpha: 0), 20, 20));
        // Too few bytes or no size: nothing.
        Assert.Null(DominantColor.Extract(new byte[10], 20, 20));
        Assert.Null(DominantColor.Extract(Array.Empty<byte>(), 0, 0));
    }

    [Fact]
    public void DominantColour_TamesNeonColours()
    {
        foreach (var hex in new[] { "#00FF00", "#FF00FF", "#FFFF00", "#00FFFF", "#39FF14" })
        {
            var result = DominantColor.Extract(Solid(32, 32, Rgb.Parse(hex)), 32, 32);
            Assert.NotNull(result);
            var (_, s, l) = ColorMath.ToHsl(result.Value);
            Assert.True(s <= DominantColor.MaxResultSaturation + 0.01, $"{hex} -> {result.Value.Hex}: saturation {s:0.00}");
            Assert.InRange(l, DominantColor.MinResultLightness - 0.01, DominantColor.MaxResultLightness + 0.01);
            // Whatever comes out still yields a readable palette.
            Assert.Empty(Unreadable(AccentPalette.Derive(result.Value)));
        }
    }

    [Theory]
    [InlineData(1920, 1080, 96, 96, 54)]
    [InlineData(1080, 1920, 96, 54, 96)]
    [InlineData(3840, 2160, 96, 96, 54)]
    [InlineData(50, 30, 96, 50, 30)]
    [InlineData(4000, 1, 96, 96, 1)]
    [InlineData(0, 10, 96, 0, 0)]
    public void FitWithin_KeepsTheLongerSideAtMost96(int w, int h, int max, int ew, int eh)
    {
        Assert.Equal((ew, eh), DominantColor.FitWithin(w, h, max));
    }

    // ------------------------------------------------------------------ style presets

    [Fact]
    public void FivePresets_HaveTheSpecifiedValues()
    {
        var expected = new[]
        {
            new StylePreset(StylePresetId.FrostMinimal, ThemeMode.Light, BoxMaterial.Frost, 0.86, 12, DockStyle.Glass, 0.86, "#005FB8"),
            new StylePreset(StylePresetId.MidnightGlow, ThemeMode.Dark, BoxMaterial.Dark, 0.82, 12, DockStyle.DeepDark, 0.88, "#2B7DE9"),
            new StylePreset(StylePresetId.CrystalClear, ThemeMode.Dark, BoxMaterial.Clear, 0.62, 14, DockStyle.Glass, 0.74, "#0EA5E9"),
            new StylePreset(StylePresetId.ObsidianFocus, ThemeMode.Dark, BoxMaterial.Dark, 0.92, 8, DockStyle.Flat, 0.94, "#5B65DC"),
            new StylePreset(StylePresetId.BusinessClean, ThemeMode.Light, BoxMaterial.Frost, 0.94, 6, DockStyle.Flat, 0.95, "#0F6CBD"),
        };
        Assert.Equal(expected, StylePresets.All);
        Assert.Equal(Enum.GetValues<StylePresetId>(), StylePresets.All.Select(p => p.Id));
        // Every value lies inside what the settings allow.
        foreach (var p in StylePresets.All)
        {
            var s = new AppSettings();
            StylePresets.ApplyTo(s, p);
            var before = (s.BoxOpacity, s.BoxCornerRadius, s.DockOpacity, s.AccentColorHex);
            s.Normalize();
            Assert.Equal(before, (s.BoxOpacity, s.BoxCornerRadius, s.DockOpacity, s.AccentColorHex));
            Assert.Empty(Unreadable(AccentPalette.For(p.AccentHex)));
        }
    }

    [Fact]
    public void ApplyingAPreset_ChangesOnlyTheLook_AndAnyTweakUnselectsIt()
    {
        foreach (var preset in StylePresets.All)
        {
            var s = new AppSettings
            {
                DockEnabled = true, DockEdge = DockEdge.Left, DockIconSize = 56, DockMagnification = 1.3, DockVisibility = DockVisibility.AlwaysShow,
                TopBarEnabled = true, LayoutStyle = ShelfLayoutStyle.TwoColumn, BoxFontSize = 14, IconSize = 48, Language = "en",
                AutoWallpaperAccent = true, AccentColorHex = "#D97706",
            };
            var untouched = (s.DockEnabled, s.DockEdge, s.DockIconSize, s.DockMagnification, s.DockVisibility, s.TopBarEnabled, s.LayoutStyle, s.BoxFontSize, s.IconSize, s.Language);
            StylePresets.ApplyTo(s, preset);
            Assert.Equal(untouched, (s.DockEnabled, s.DockEdge, s.DockIconSize, s.DockMagnification, s.DockVisibility, s.TopBarEnabled, s.LayoutStyle, s.BoxFontSize, s.IconSize, s.Language));
            Assert.Equal((preset.Theme, preset.Material, preset.DockStyle), (s.Theme, s.Material, s.DockStyle));
            Assert.False(s.AutoWallpaperAccent);
            Assert.Equal(preset.Id, StylePresets.Match(s));

            var tweaked = s.Clone();
            tweaked.BoxOpacity += 0.05;
            Assert.Null(StylePresets.Match(tweaked));
            tweaked = s.Clone();
            tweaked.AccentColorHex = "#DC2626";
            Assert.Null(StylePresets.Match(tweaked));
            tweaked = s.Clone();
            tweaked.Theme = ThemeMode.System;
            Assert.Null(StylePresets.Match(tweaked));
            tweaked = s.Clone();
            tweaked.DockStyle = preset.DockStyle == DockStyle.Glass ? DockStyle.Flat : DockStyle.Glass;
            Assert.Null(StylePresets.Match(tweaked));
            tweaked = s.Clone();
            tweaked.BoxCornerRadius = 2;
            Assert.Null(StylePresets.Match(tweaked));
        }
        // The classic blue preset stores "" (the default accent).
        var frost = new AppSettings();
        StylePresets.ApplyTo(frost, StylePresets.Get(StylePresetId.FrostMinimal));
        Assert.Equal("", frost.AccentColorHex);
        // The defaults of a new installation are no preset.
        Assert.Null(StylePresets.Match(new AppSettings()));
    }

    // ------------------------------------------------------------------ settings

    [Fact]
    public void NewSettings_UseTheClassicBlue_AndDoNotFollowTheWallpaper()
    {
        var s = new AppSettings();
        Assert.Equal("", s.AccentColorHex);
        Assert.False(s.AutoWallpaperAccent);
        foreach (var (stored, normalized) in new[] { ("#2b7de9", "#2B7DE9"), ("#005FB8", ""), ("garbage", ""), ("", "") })
        {
            s.AccentColorHex = stored;
            Assert.Equal(normalized, s.Normalize().AccentColorHex);
        }
        s.AccentColorHex = null!;
        Assert.Equal("", s.Normalize().AccentColorHex);
    }

    [Fact]
    public void AccentSettings_SurviveExportImport_AndOldFilesGetTheDefaults()
    {
        var s = new AppSettings { AccentColorHex = "#0D9488", AutoWallpaperAccent = true };
        var back = SettingsPorter.Import(SettingsPorter.Export(s, Array.Empty<TidyRule>())).Settings;
        Assert.Equal(("#0D9488", true), (back.AccentColorHex, back.AutoWallpaperAccent));

        // A 1.2 export has neither field.
        var old = SettingsPorter.Import("{\"Version\":1,\"Settings\":{\"Theme\":\"Dark\"},\"Rules\":[]}").Settings;
        Assert.Equal(("", false, ThemeMode.Dark), (old.AccentColorHex, old.AutoWallpaperAccent, old.Theme));
    }

    [Fact]
    public void AccentSettings_TravelWithADeskVaultBackup()
    {
        var repo = new SqliteRepository(Path.Combine(_sb.Dir("live"), "deskvault.db"));
        var s = repo.LoadSettings();
        StylePresets.ApplyTo(s, StylePresets.Get(StylePresetId.ObsidianFocus));
        s.AutoWallpaperAccent = true;
        repo.SaveSettings(s);
        var file = Path.Combine(_sb.Root, "look" + FullBackup.Extension);
        FullBackup.Create(repo, file, "1.3.0", _sb.Dir("clips"), Array.Empty<string>());

        var package = FullBackup.OpenForRestore(file, _sb.Dir("staging"));
        var other = new SqliteRepository(Path.Combine(_sb.Dir("other"), "deskvault.db"));
        other.RestoreFrom(package.DatabaseFile);
        var restored = other.LoadSettings();
        Assert.Equal(("#5B65DC", true), (restored.AccentColorHex, restored.AutoWallpaperAccent));
        Assert.Equal(StylePresetId.ObsidianFocus, StylePresets.Match(restored));
        FullBackup.TryDeleteDir(package.StagingDir);
    }
}
