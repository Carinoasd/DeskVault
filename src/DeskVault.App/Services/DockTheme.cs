using System.Windows.Media;
using DeskVault.Core.Models;
using DeskVault.Core.Theming;

namespace DeskVault.App.Services;

/// <summary>
/// Colours of the dock, its name bubble, badges, live calendar, stacks and the launchpad, for each dock style in the
/// light and the dark theme. Every text / surface pair is checked for WCAG AA (4.5:1) by SourceAuditTests, with
/// translucent surfaces composited over both a black and a white desktop.
/// </summary>
public static class DockTheme
{
    private static readonly Dictionary<string, (string Light, string Dark)> Palette = new(StringComparer.Ordinal);

    private static void P(string key, string light, string dark) => Palette[key] = (light, dark);

    static DockTheme()
    {
        // Capsule: the alpha here is replaced by the opacity setting.
        P("Dock.Glass.Background", "#FFF3F5F9", "#FF1D212B");
        P("Dock.Glass.Border", "#40000000", "#40FFFFFF");
        P("Dock.Glass.Highlight", "#CCFFFFFF", "#55FFFFFF");
        P("Dock.DeepDark.Background", "#FF0C1733", "#FF0A1229");
        P("Dock.DeepDark.Border", "#663D63B8", "#663D63B8");
        P("Dock.DeepDark.Highlight", "#8899C2FF", "#8899C2FF");
        P("Dock.Flat.Background", "#FFF4F5F7", "#FF2B2F38");
        P("Dock.Flat.Border", "#FFD0D4DA", "#FF3D424E");
        P("Dock.Flat.Highlight", "#00FFFFFF", "#00FFFFFF");
        P("Dock.Separator.Light", "#40000000", "#40000000");
        P("Dock.Separator.Dark", "#50FFFFFF", "#50FFFFFF");
        P("Dock.Dot.Light", "#FF1B1B1F", "#FF1B1B1F");
        P("Dock.Dot.Dark", "#FFBFE6FF", "#FFBFE6FF");
        P("Dock.HoverBand", "#01000000", "#01000000");

        // Name bubble above the icon under the pointer.
        P("Dock.Label.Background", "#F21F2430", "#F2E9ECF2");
        P("Dock.Label.Text", "#FFFFFF", "#14161B");
        P("Dock.Label.Border", "#33FFFFFF", "#33000000");

        // Red number badge and the live calendar tile.
        P("Dock.Badge.Background", "#FFC42B1C", "#FFC42B1C");
        P("Dock.Badge.Text", "#FFFFFF", "#FFFFFF");
        P("Dock.Calendar.Strip", "#FFC42B1C", "#FFC42B1C");
        P("Dock.Calendar.StripText", "#FFFFFF", "#FFFFFF");
        P("Dock.Calendar.Tile", "#FFFFFFFF", "#FFFFFFFF");
        P("Dock.Calendar.Day", "#1B1B1F", "#1B1B1F");

        // Built-in tiles (launchpad, search, tab stacks): white glyphs on deep tiles.
        P("Dock.Tile.Launchpad", "#FF1F3A6E", "#FF1F3A6E");
        P("Dock.Tile.Search", "#FF005FB8", "#FF005FB8");
        P("Dock.Tile.Stack", "#FF4A5568", "#FF4A5568");
        P("Dock.Tile.Glyph", "#FFFFFF", "#FFFFFF");

        // Launchpad overlay: frosted scrim, names, search box and category pills.
        P("Launchpad.Scrim", "#E6EEF1F6", "#E6101319");
        P("Launchpad.Text", "#14161B", "#F3F4F6");
        P("Launchpad.SubText", "#4A515C", "#B8BEC9");
        P("Launchpad.Search", "#FFFFFFFF", "#FF2B2F38");
        P("Launchpad.SearchBorder", "#FFC9CED6", "#FF4A505C");
        P("Launchpad.Pill", "#FFE3E7ED", "#FF2B2F38");
        P("Launchpad.PillSelected", "#FF005FB8", "#FF1B75D0");
        P("Launchpad.PillSelectedText", "#FFFFFF", "#FFFFFF");
        P("Launchpad.Selection", "#33005FB8", "#3A4CC2FF");

        // Fan stacks: name capsules over the desktop (dark ones on a dark dock), the selected one lit in blue, and the
        // round "open the folder" button on top.
        P("Fan.Label.Background", "#EBF7F8FA", "#E61F2430");
        P("Fan.Label.Text", "#14161B", "#FFFFFF");
        P("Fan.Label.Border", "#26000000", "#40FFFFFF");
        P("Fan.Label.Selected", "#FF005FB8", "#FF1B75D0");
        P("Fan.Label.SelectedText", "#FFFFFF", "#FFFFFF");
        P("Fan.Label.SelectedBorder", "#FF7FB4E8", "#FF99CCFF");
        P("Fan.Button.Background", "#FF1F3A6E", "#FF1F3A6E");
        P("Fan.Button.Glyph", "#FFFFFF", "#FFFFFF");

        // Minimised windows: the tile of a window without a thumbnail (a small frosted window), and the genie's card
        // with the program's icon when a window cannot be pictured. No text on either.
        P("Dock.Min.Card", "#FFF7F8FA", "#FF2B2F38");
        P("Dock.Min.Bar", "#FFDCE1E8", "#FF3E4451");
        P("Dock.Min.Border", "#40000000", "#55FFFFFF");
        P("Genie.Card", "#F0F7F8FA", "#F02B2F38");
        P("Genie.CardBar", "#FFDCE1E8", "#FF3E4451");
        P("Genie.CardBorder", "#40000000", "#55FFFFFF");

        // Top bar: the dock's three styles (translucent glass, deep dark, flat) with text for light and dark surfaces.
        P("TopBar.Glass.Background", "#E6F3F5F9", "#E61D212B");
        P("TopBar.DeepDark.Background", "#F20C1733", "#F20A1229");
        P("TopBar.Flat.Background", "#FFF4F5F7", "#FF2B2F38");
        P("TopBar.Text", "#14161B", "#F3F4F6");
        P("TopBar.SubText", "#3D4450", "#C9CED8");
        P("TopBar.Active", "#005FB8", "#8FC3FF");
        P("TopBar.Border", "#26000000", "#33FFFFFF");
        P("TopBar.Hover", "#1A000000", "#26FFFFFF");

        // Weather tile: a sky per kind of weather (its deep colour under the white word), sun, moon, clouds, rain.
        P("Weather.ClearDay.Top", "#FF4FA3F7", "#FF4FA3F7");
        P("Weather.ClearDay.Bottom", "#FF1F6FD1", "#FF1F6FD1");
        P("Weather.ClearNight.Top", "#FF2A3F6B", "#FF2A3F6B");
        P("Weather.ClearNight.Bottom", "#FF101A36", "#FF101A36");
        P("Weather.PartlyCloudy.Top", "#FF6AA8E8", "#FF6AA8E8");
        P("Weather.PartlyCloudy.Bottom", "#FF2E6DB8", "#FF2E6DB8");
        P("Weather.Cloudy.Top", "#FF8C99AB", "#FF8C99AB");
        P("Weather.Cloudy.Bottom", "#FF556274", "#FF556274");
        P("Weather.Fog.Top", "#FFA7B0BC", "#FFA7B0BC");
        P("Weather.Fog.Bottom", "#FF5E6875", "#FF5E6875");
        P("Weather.Drizzle.Top", "#FF6C8EB3", "#FF6C8EB3");
        P("Weather.Drizzle.Bottom", "#FF3C5A7D", "#FF3C5A7D");
        P("Weather.Rain.Top", "#FF4E6E96", "#FF4E6E96");
        P("Weather.Rain.Bottom", "#FF2C4466", "#FF2C4466");
        P("Weather.Snow.Top", "#FFB9D3EE", "#FFB9D3EE");
        P("Weather.Snow.Bottom", "#FF4A6D94", "#FF4A6D94");
        P("Weather.Thunder.Top", "#FF4B4F6B", "#FF4B4F6B");
        P("Weather.Thunder.Bottom", "#FF2A2D44", "#FF2A2D44");
        P("Weather.None.Top", "#FF9AA3AF", "#FF9AA3AF");
        P("Weather.None.Bottom", "#FF5F6874", "#FF5F6874");
        P("Weather.Text", "#FFFFFF", "#FFFFFF");
        P("Weather.Sun", "#FFFFC83D", "#FFFFC83D");
        P("Weather.Moon", "#FFF2E6B8", "#FFF2E6B8");
        P("Weather.Cloud", "#FFF7FAFF", "#FFF7FAFF");
        P("Weather.CloudFar", "#FFDCE3EC", "#FFDCE3EC");
        P("Weather.CloudDark", "#FFB8BFCC", "#FFB8BFCC");
        P("Weather.Rain", "#FFA9D6FF", "#FFA9D6FF");
        P("Weather.Fog", "#FFE9EEF5", "#FFE9EEF5");

        // Window preview cards: an ordinary (non-layered) window, so every colour is opaque.
        P("Preview.Background", "#FFF4F6F9", "#FF1F232B");
        P("Preview.Border", "#FFC9CED6", "#FF4A505C");
        P("Preview.Card", "#FFFFFFFF", "#FF2B2F38");
        P("Preview.CardHover", "#FFE6EEF8", "#FF353B47");
        P("Preview.Text", "#1B1B1F", "#F3F4F6");
        P("Preview.Close", "#C42B1C", "#FF99A4");
    }

    /// <summary>
    /// Colours that follow the user's accent (selected launchpad pill and the dock's insertion marker, launchpad
    /// selection, lit top bar glyphs, selected fan capsule and its outline). The entries above hold the classic blue,
    /// which is what <see cref="AccentPalette.Classic"/> hands out too; every other accent replaces them here.
    /// </summary>
    private static IReadOnlyDictionary<string, (string Light, string Dark)> _accent = AccentPalette.Classic.DockResources;

    /// <summary>Called by ThemeService before it announces a theme or accent change.</summary>
    public static void UseAccent(AccentPalette palette) => _accent = palette.DockResources;

    /// <summary>Hex colour (#RRGGBB or #AARRGGBB) of <paramref name="key"/> in the given theme.</summary>
    public static string Hex(string key, bool dark) =>
        _accent.TryGetValue(key, out var accent) ? (dark ? accent.Dark : accent.Light) : dark ? Palette[key].Dark : Palette[key].Light;

    public static SolidColorBrush Brush(string key, bool dark) => Frozen((Color)ColorConverter.ConvertFromString(Hex(key, dark)));

    public static SolidColorBrush Brush(string key) => Brush(key, ThemeService.IsDark);

    /// <summary>The deep-dark style always uses its own dark palette; the others follow the dashboard theme.</summary>
    public static bool IsDarkSurface(DockStyle style) => style == DockStyle.DeepDark || ThemeService.IsDark;

    public static SolidColorBrush CapsuleBackground(DockStyle style, double opacity)
    {
        var c = (Color)ColorConverter.ConvertFromString(Hex($"Dock.{style}.Background", ThemeService.IsDark));
        var alpha = style == DockStyle.Flat ? Math.Max(opacity, 0.92) : Math.Clamp(opacity, 0.4, 1.0);
        c.A = (byte)Math.Round(alpha * 255);
        return Frozen(c);
    }

    public static SolidColorBrush CapsuleBorder(DockStyle style) => Brush($"Dock.{style}.Border", ThemeService.IsDark);

    /// <summary>A soft 1 px light along the top edge of the capsule fading out downwards.</summary>
    public static Brush CapsuleHighlight(DockStyle style)
    {
        var top = (Color)ColorConverter.ConvertFromString(Hex($"Dock.{style}.Highlight", ThemeService.IsDark));
        var border = (Color)ColorConverter.ConvertFromString(Hex($"Dock.{style}.Border", ThemeService.IsDark));
        var brush = new LinearGradientBrush(top, border, 90);
        brush.Freeze();
        return brush;
    }

    public static SolidColorBrush Separator(DockStyle style) => Brush(IsDarkSurface(style) ? "Dock.Separator.Dark" : "Dock.Separator.Light", false);

    public static SolidColorBrush Dot(DockStyle style) => Brush(IsDarkSurface(style) ? "Dock.Dot.Dark" : "Dock.Dot.Light", false);

    private static SolidColorBrush Frozen(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
