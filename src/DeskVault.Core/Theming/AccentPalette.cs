using DeskVault.Core.Models;

namespace DeskVault.Core.Theming;

/// <summary>The accent shades of one theme (opaque "#RRGGBB").</summary>
/// <param name="Button">Primary buttons, switches, check boxes, selected pills and capsules: white text on it.</param>
/// <param name="ButtonHover">The same under the pointer (white text).</param>
/// <param name="ButtonPressed">The same while pressed (white text).</param>
/// <param name="Text">Accent text, links, icons and check marks on the theme's windows and cards.</param>
/// <param name="Soft">Soft selection / tag background; <paramref name="Text"/> stays readable on it.</param>
/// <param name="OnText">Text drawn on a <paramref name="Text"/>-coloured badge.</param>
/// <param name="BarActive">Lit glyphs on the top bar (over its translucent styles).</param>
/// <param name="Outline">Outline of a selected fan capsule.</param>
/// <param name="Wire">Accent of the wireframe previews on the selector cards.</param>
public sealed record AccentShades(
    string Button, string ButtonHover, string ButtonPressed, string Text, string Soft, string OnText,
    string BarActive, string Outline, string Wire);

/// <summary>
/// Accent colours for the whole app, derived from one base colour so that every pairing reaches WCAG AA whatever the
/// colour is: white text on the buttons (default, hover, pressed) of both themes, accent text on the light and the dark
/// windows and cards, on its soft selection colour and on the top bar. Each shade keeps the base hue and saturation and
/// only its lightness moves, found by bisection until the contrast reaches <see cref="TargetContrast"/> (4.6:1, a margin
/// above the 4.5:1 of WCAG AA). The classic Fluent blue keeps DeskVault's hand-tuned palette.
/// </summary>
public sealed class AccentPalette
{
    /// <summary>WCAG AA for normal text.</summary>
    public const double RequiredContrast = 4.5;

    /// <summary>What the derivation aims for: AA with a small safety margin.</summary>
    public const double TargetContrast = 4.6;

    /// <summary>Classic Fluent blue: the accent of an empty or invalid setting.</summary>
    public const string DefaultHex = "#005FB8";

    /// <summary>
    /// The eight accents offered on the settings page: classic blue, ocean blue, sky teal, emerald, warm amber, coral
    /// red, berry purple and deep indigo.
    /// </summary>
    public static IReadOnlyList<string> Swatches { get; } = new[]
    {
        "#005FB8", "#2B7DE9", "#0284C7", "#0D9488", "#D97706", "#DC2626", "#9333EA", "#4F46E5",
    };

    /// <summary>The surfaces each kind of accent shade is guaranteed on (the source audits check they match the app).</summary>
    public static class Surfaces
    {
        public const string White = "#FFFFFF";

        /// <summary>Light theme: card, window, card under the pointer, navigation content.</summary>
        public static readonly IReadOnlyList<string> LightText = new[] { "#FFFFFF", "#F3F4F8", "#F9F9FB", "#F9FAFC" };

        /// <summary>Dark theme: window, navigation content, card, card under the pointer.</summary>
        public static readonly IReadOnlyList<string> DarkText = new[] { "#1C1E24", "#22252C", "#2B2F38", "#323640" };

        /// <summary>Top bar in the light theme: translucent glass and flat.</summary>
        public static readonly IReadOnlyList<string> LightBar = new[] { "#E6F3F5F9", "#FFF4F5F7" };

        /// <summary>Top bar in the dark theme: glass and flat, and the deep-dark style of both themes.</summary>
        public static readonly IReadOnlyList<string> DarkBar = new[] { "#E61D212B", "#FF2B2F38", "#F20C1733", "#F20A1229" };
    }

    private static readonly Surface[] WhiteOnly = { new(Surfaces.White) };

    public static AccentPalette Classic { get; } = new(
        DefaultHex,
        isClassic: true,
        light: new AccentShades("#005FB8", "#1A6FC2", "#2A76BF", "#005FB8", "#E1ECF7", "#FFFFFF", "#005FB8", "#7FB4E8", "#7FA8D6"),
        dark: new AccentShades("#1B75D0", "#1A6CC0", "#155DA8", "#4CC2FF", "#1F3B57", "#00131F", "#8FC3FF", "#99CCFF", "#4C8FD6"),
        clearGlass: "#8FD3FF");

    private AccentPalette(string baseHex, bool isClassic, AccentShades light, AccentShades dark, string clearGlass)
    {
        BaseHex = baseHex;
        IsClassic = isClassic;
        Light = light;
        Dark = dark;
        ClearGlass = clearGlass;
        var l = light;
        var d = dark;
        ThemeResources = new Dictionary<string, (string Light, string Dark)>(StringComparer.Ordinal)
        {
            ["AccentFillColorDefaultBrush"] = (l.Button, d.Button),
            ["AccentFillColorSecondaryBrush"] = (l.ButtonHover, d.ButtonHover),
            ["AccentFillColorTertiaryBrush"] = (l.ButtonPressed, d.ButtonPressed),
            ["AccentButtonBackground"] = (l.Button, d.Button),
            ["AccentButtonBackgroundPointerOver"] = (l.ButtonHover, d.ButtonHover),
            ["AccentButtonBackgroundPressed"] = (l.ButtonPressed, d.ButtonPressed),
            ["AccentButtonBorderBrushPressed"] = (l.ButtonPressed, d.ButtonPressed),
            ["ToggleSwitchFillOn"] = (l.Button, d.Button),
            ["ToggleSwitchFillOnPointerOver"] = (l.ButtonHover, d.ButtonHover),
            ["ToggleSwitchFillOnPressed"] = (l.ButtonPressed, d.ButtonPressed),
            ["ToggleSwitchStrokeOn"] = (l.Button, d.Button),
            ["ToggleSwitchStrokeOnPointerOver"] = (l.ButtonHover, d.ButtonHover),
            ["ToggleSwitchStrokeOnPressed"] = (l.ButtonPressed, d.ButtonPressed),
            ["CheckBoxCheckBackgroundFillChecked"] = (l.Button, d.Button),
            ["CheckBoxCheckBackgroundFillCheckedPointerOver"] = (l.ButtonHover, d.ButtonHover),
            ["CheckBoxCheckBackgroundFillCheckedPressed"] = (l.ButtonPressed, d.ButtonPressed),
            ["DV.Accent"] = (l.Text, d.Text),
            ["DV.AccentSoft"] = (l.Soft, d.Soft),
            ["DV.OnAccent"] = (l.OnText, d.OnText),
            ["DV.WireAccent"] = (l.Wire, d.Wire),
            // Pop-ups: the dark theme lights rows with white, not with the accent.
            ["Popup.Hover"] = (ColorMath.WithAlpha(0x1A, Rgb.Parse(l.Button)), "#24FFFFFF"),
            ["Popup.Selected"] = (ColorMath.WithAlpha(0x2E, Rgb.Parse(l.Button)), "#3AFFFFFF"),
            ["Popup.Accent"] = (l.Button, d.Button),
        };
        DockResources = new Dictionary<string, (string Light, string Dark)>(StringComparer.Ordinal)
        {
            ["Launchpad.PillSelected"] = (Opaque(l.Button), Opaque(d.Button)),
            ["Launchpad.Selection"] = (ColorMath.WithAlpha(0x33, Rgb.Parse(l.Button)), ColorMath.WithAlpha(0x3A, Rgb.Parse(d.Text))),
            ["TopBar.Active"] = (l.BarActive, d.BarActive),
            ["Fan.Label.Selected"] = (Opaque(l.Button), Opaque(d.Button)),
            ["Fan.Label.SelectedBorder"] = (Opaque(l.Outline), Opaque(d.Outline)),
        };
    }

    /// <summary>"#RRGGBB" of the colour this palette was made from.</summary>
    public string BaseHex { get; }

    /// <summary>The classic Fluent blue palette (an empty setting).</summary>
    public bool IsClassic { get; }

    public AccentShades Light { get; }

    public AccentShades Dark { get; }

    /// <summary>Accent of the clear glass material (light lines and text over the wallpaper).</summary>
    public string ClearGlass { get; }

    public AccentShades Shades(bool dark) => dark ? Dark : Light;

    /// <summary>The colour handed to WPF-UI as the system accent (focus lines, the navigation pill).</summary>
    public string SystemAccent(bool dark) => dark ? Dark.Text : Light.Text;

    /// <summary>Dashboard resources (ThemeService) that follow the accent, as (light theme, dark theme) colours.</summary>
    public IReadOnlyDictionary<string, (string Light, string Dark)> ThemeResources { get; }

    /// <summary>Dock, launchpad, fan stack and top bar colours (DockTheme keys) that follow the accent.</summary>
    public IReadOnlyDictionary<string, (string Light, string Dark)> DockResources { get; }

    /// <summary>
    /// The accent brushes of the desktop glass (boxes, notes): they follow the box material, not the dashboard theme.
    /// Keys the material does not tint (white highlights of the dark and clear glass) are left out.
    /// </summary>
    public IReadOnlyDictionary<string, string> GlassResources(BoxMaterial material)
    {
        switch (material)
        {
            case BoxMaterial.Dark:
                return new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["Glass.Accent"] = Dark.Text,
                    ["Glass.Marquee"] = ColorMath.WithAlpha(0x38, Rgb.Parse(Dark.Text)),
                };
            case BoxMaterial.Clear:
                return new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["Glass.Accent"] = ClearGlass,
                    ["Glass.Marquee"] = ColorMath.WithAlpha(0x40, Rgb.Parse(ClearGlass)),
                };
            default:
                var button = Rgb.Parse(Light.Button);
                return new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["Glass.Accent"] = Light.Text,
                    ["Glass.Marquee"] = ColorMath.WithAlpha(0x30, button),
                    ["Glass.Hover"] = ColorMath.WithAlpha(0x22, button),
                    ["Glass.Selected"] = ColorMath.WithAlpha(0x38, button),
                };
        }
    }

    /// <summary>"#RRGGBB" (upper case) for a valid colour; "" for an empty or invalid one, which means the classic blue.</summary>
    public static string NormalizeHex(string? hex) => Rgb.TryParse(hex, out var c) ? c.Hex : "";

    /// <summary>The accent that a setting stands for: "" and invalid values are the classic blue.</summary>
    public static string EffectiveHex(string? hex) => NormalizeHex(hex) is { Length: > 0 } h ? h : DefaultHex;

    /// <summary>How a colour is stored in the settings: "#RRGGBB", or "" for the classic blue and anything unreadable.</summary>
    public static string ToSetting(string? hex) => EffectiveHex(hex) is var h && h != DefaultHex ? h : "";

    /// <summary>The palette for a setting value: the classic palette for "", invalid values and the classic blue itself.</summary>
    public static AccentPalette For(string? hex)
    {
        var effective = EffectiveHex(hex);
        return effective == DefaultHex ? Classic : Derive(Rgb.Parse(effective));
    }

    /// <summary>Derives every shade from <paramref name="baseColor"/>; each text / surface pairing reaches <see cref="TargetContrast"/>.</summary>
    public static AccentPalette Derive(Rgb baseColor)
    {
        var (h, s, l) = ColorMath.ToHsl(baseColor);

        // ---- light theme
        // Buttons: the base itself when white text is readable on it, otherwise darkened just enough. Very dark colours are
        // lifted a little so a button still shows its hue.
        var button = DarkenTo(h, s, Math.Max(l, 0.26), WhiteOnly);
        var (_, bs, bl) = ColorMath.ToHsl(button);
        var hover = DarkenTo(h, bs * 0.85, bl + 0.06, WhiteOnly);
        if (ColorMath.ToHsl(hover).L < bl + 0.03) hover = ColorMath.FromHsl(h, bs, Math.Max(0, bl - 0.06));
        var pressed = DarkenTo(h, bs * 0.7, bl + 0.10, WhiteOnly);
        if (ColorMath.ToHsl(pressed).L < bl + 0.05) pressed = ColorMath.FromHsl(h, bs, Math.Max(0, bl - 0.11));
        var soft = ColorMath.FromHsl(h, s * 0.65, 0.925);
        var text = DarkenTo(h, bs, bl, Surfaces.LightText.Append(soft.Hex).Select(x => new Surface(x)).ToArray());
        var bar = DarkenTo(h, bs, ColorMath.ToHsl(text).L, Surfaces.LightBar.Select(x => new Surface(x)).ToArray());
        var light = new AccentShades(button.Hex, hover.Hex, pressed.Hex, text.Hex, soft.Hex, Surfaces.White, bar.Hex,
            ColorMath.FromHsl(h, s * 0.7, 0.70).Hex, ColorMath.FromHsl(h, s * 0.51, 0.67).Hex);

        // ---- dark theme
        // Buttons a step brighter than the light theme's, still with white text; hover and pressed go darker.
        var darkButton = DarkenTo(h, s * 0.8, bl + 0.10, WhiteOnly);
        var (_, dbs, dbl) = ColorMath.ToHsl(darkButton);
        var darkHover = ColorMath.FromHsl(h, dbs, Math.Max(0, dbl - 0.035));
        var darkPressed = ColorMath.FromHsl(h, dbs, Math.Max(0, dbl - 0.09));
        var darkSoft = ColorMath.FromHsl(h, s * 0.47, 0.23);
        // Accent text: a clear, bright shade, lightened until it reads on every dark surface and the soft colour.
        var darkText = LightenTo(h, s, Math.Clamp(l, 0.60, 0.72), Surfaces.DarkText.Append(darkSoft.Hex).Select(x => new Surface(x)).ToArray());
        var onText = DarkenTo(h, s > 0.08 ? 1 : 0, 0.06, new[] { new Surface(darkText.Hex) });
        var darkBar = LightenTo(h, s, Math.Max(ColorMath.ToHsl(darkText).L + 0.12, 0.74), Surfaces.DarkBar.Select(x => new Surface(x)).ToArray());
        var dark = new AccentShades(darkButton.Hex, darkHover.Hex, darkPressed.Hex, darkText.Hex, darkSoft.Hex, onText.Hex, darkBar.Hex,
            ColorMath.FromHsl(h, s, 0.80).Hex, ColorMath.FromHsl(h, s * 0.63, 0.57).Hex);

        return new AccentPalette(baseColor.Hex, isClassic: false, light, dark, ColorMath.FromHsl(h, s, 0.78).Hex);
    }

    private static string Opaque(string hex) => "#FF" + hex.TrimStart('#');

    private static double Worst(Rgb c, IReadOnlyList<Surface> surfaces) => surfaces.Min(s => s.WorstContrast(c));

    /// <summary>
    /// The lightest shade (hue and saturation kept) at or below <paramref name="startL"/> whose contrast reaches the
    /// target on every surface; for text darker than its surfaces. Black always qualifies, and luminance only grows
    /// with lightness, so the bisection keeps a qualifying lower bound.
    /// </summary>
    private static Rgb DarkenTo(double h, double s, double startL, IReadOnlyList<Surface> surfaces)
    {
        startL = Math.Clamp(startL, 0, 1);
        var start = ColorMath.FromHsl(h, s, startL);
        if (Worst(start, surfaces) >= TargetContrast) return start;
        double lo = 0, hi = startL;
        for (var i = 0; i < 32; i++)
        {
            var mid = (lo + hi) / 2;
            if (Worst(ColorMath.FromHsl(h, s, mid), surfaces) >= TargetContrast) lo = mid;
            else hi = mid;
        }
        return ColorMath.FromHsl(h, s, lo);
    }

    /// <summary>The darkest shade at or above <paramref name="startL"/> that reaches the target; for text lighter than its surfaces.</summary>
    private static Rgb LightenTo(double h, double s, double startL, IReadOnlyList<Surface> surfaces)
    {
        startL = Math.Clamp(startL, 0, 1);
        var start = ColorMath.FromHsl(h, s, startL);
        if (Worst(start, surfaces) >= TargetContrast) return start;
        double lo = startL, hi = 1;
        for (var i = 0; i < 32; i++)
        {
            var mid = (lo + hi) / 2;
            if (Worst(ColorMath.FromHsl(h, s, mid), surfaces) >= TargetContrast) hi = mid;
            else lo = mid;
        }
        return ColorMath.FromHsl(h, s, hi);
    }
}
