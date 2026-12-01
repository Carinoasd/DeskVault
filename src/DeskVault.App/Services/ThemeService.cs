using System.Windows;
using System.Windows.Media;
using DeskVault.Core.Models;
using DeskVault.Core.Theming;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace DeskVault.App.Services;

/// <summary>
/// Dashboard light/dark theme (WPF-UI + DeskVault palette) with the user's accent colour, and the independent glass
/// material of desktop boxes and notes (frost / dark / clear). Every accent shade comes from <see cref="AccentPalette"/>
/// (the classic Fluent blue #005FB8 unless the user picked another colour), which keeps white text on buttons and accent
/// text on every surface at WCAG AA. No Mica or other Windows 11-only backdrop is ever used.
/// </summary>
public static class ThemeService
{
    public static bool IsDark { get; private set; }

    /// <summary>The accent palette in use (the classic blue until a colour is applied).</summary>
    public static AccentPalette Accent { get; private set; } = AccentPalette.Classic;

    /// <summary>The theme last applied (light, dark or following Windows).</summary>
    public static ThemeMode Mode { get; private set; }

    private static BoxMaterial _material = BoxMaterial.Frost;

    public static event EventHandler? ThemeChanged;

    /// <summary>Dark ↔ light (from "follow Windows" too: the opposite of what shows), saved. Alt+Q "&gt; theme" and --cmd.</summary>
    public static void ToggleLightDark()
    {
        var s = AppHost.Current.Settings;
        s.Theme = IsDark ? ThemeMode.Light : ThemeMode.Dark;
        ApplyTheme(s.Theme);
        AppHost.Current.SaveSettings();
    }

    /// <summary>Applies <paramref name="mode"/> with the accent colour in use.</summary>
    public static void ApplyTheme(ThemeMode mode) => ApplyTheme(mode, Accent);

    /// <summary>Applies <paramref name="mode"/> with the accent of a setting value ("" = classic blue).</summary>
    public static void ApplyTheme(ThemeMode mode, string? accentHex) => ApplyTheme(mode, AccentPalette.For(accentHex));

    /// <summary>A new accent colour for the dashboard, pop-ups, dock, launchpad, top bar and desktop glass, at once.</summary>
    public static void ApplyAccent(string? accentHex) => ApplyTheme(Mode, accentHex);

    private static void ApplyTheme(ThemeMode mode, AccentPalette accent)
    {
        var dark = mode switch
        {
            ThemeMode.Dark => true,
            ThemeMode.System => IsSystemDark(),
            _ => false,
        };
        Mode = mode;
        IsDark = dark;
        Accent = accent;
        var appTheme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        ApplicationThemeManager.Apply(appTheme, WindowBackdropType.None, false);
        ApplicationAccentColorManager.Apply(ToColor(accent.SystemAccent(dark)), appTheme, false, false);

        var res = Application.Current.Resources;
        void Set(string key, string light, string darkColor) => res[key] = Brush(dark ? darkColor : light);

        // WPF-UI's surfaces are translucent layers meant to sit on Mica. Without a backdrop they show whatever is
        // underneath, so both themes get solid, high-contrast colours (top-level keys win over the theme dictionary).
        res["ApplicationBackgroundColor"] = (Color)ColorConverter.ConvertFromString(dark ? "#1C1E24" : "#F3F4F8");
        Set("ApplicationBackgroundBrush", "#F3F4F8", "#1C1E24");
        Set("SolidBackgroundFillColorBaseBrush", "#F3F4F8", "#1C1E24");
        Set("NavigationViewContentBackground", "#F9FAFC", "#22252C");
        Set("LayerFillColorDefaultBrush", "#F9FAFC", "#22252C");
        Set("CardBackgroundFillColorDefaultBrush", "#FFFFFF", "#2B2F38");
        Set("CardBackgroundFillColorSecondaryBrush", "#F9F9FB", "#323640");
        Set("CardStrokeColorDefaultBrush", "#E3E5EA", "#3D424E");
        Set("ControlFillColorDefaultBrush", "#FFFFFF", "#323640");
        Set("TextFillColorPrimaryBrush", "#1B1B1F", "#F3F4F6");
        Set("TextFillColorSecondaryBrush", "#5F6672", "#B8BEC9");

        // Primary (accent) buttons, check boxes and switches: WPF-UI pairs its dark-theme accent with black text, a black
        // knob and a black tick. Every accent shade of both themes carries pure white instead: AccentPalette keeps white at
        // 4.6:1 or more on the default, hover and pressed shades of any colour (on the classic #005FB8 it is 6.3:1, on the
        // dark theme's #1B75D0 4.7:1), so the switches and check boxes of the dark dashboard match its buttons.
        Set("TextOnAccentFillColorPrimaryBrush", "#FFFFFF", "#FFFFFF");
        Set("TextOnAccentFillColorSecondaryBrush", "#FFFFFF", "#FFFFFF");
        Set("AccentButtonForeground", "#FFFFFF", "#FFFFFF");
        Set("AccentButtonForegroundPointerOver", "#FFFFFF", "#FFFFFF");
        Set("AccentButtonForegroundPressed", "#FFFFFF", "#FFFFFF");
        Set("ToggleSwitchKnobFillOn", "#FFFFFF", "#FFFFFF");
        Set("ToggleSwitchKnobFillOnPointerOver", "#FFFFFF", "#FFFFFF");
        Set("ToggleSwitchKnobFillOnPressed", "#FFFFFF", "#FFFFFF");
        Set("CheckBoxCheckGlyphForeground", "#FFFFFF", "#FFFFFF");
        // Fills of buttons, switches and check boxes, accent text and its soft selection colour, the text on accent badges,
        // the wireframe accent and the pop-up highlights: AccentPalette.ThemeResources.
        foreach (var (key, (light, darkColor)) in accent.ThemeResources) Set(key, light, darkColor);

        Set("DV.WindowBackground", "#F3F4F8", "#1C1E24");
        Set("DV.NavBackground", "#F3F4F8", "#1C1E24");
        Set("DV.CardBackground", "#FFFFFF", "#2B2F38");
        Set("DV.CardHover", "#F9F9FB", "#323640");
        Set("DV.CardBorder", "#E3E5EA", "#3D424E");
        Set("DV.PreviewBackground", "#E8EFF7", "#2D3846");
        Set("DV.TextPrimary", "#1B1B1F", "#F3F4F6");
        Set("DV.TextSecondary", "#5F6672", "#B8BEC9");
        Set("DV.TextTertiary", "#687080", "#9AA0AC");
        Set("DV.Divider", "#E7E9EE", "#33363D");
        Set("DV.NavSelected", "#E6E9EF", "#2C3038");
        Set("DV.NavHover", "#ECEEF2", "#262930");
        Set("DV.WireFrame", "#FFFFFF", "#3A414D");
        Set("DV.WireStroke", "#9AA5B5", "#7D8796");
        Set("DV.WireBlock", "#C6D1DF", "#59667A");
        Set("DV.WireDesk", "#B9CFE6", "#3B4C61");
        Set("DV.Danger", "#C42B1C", "#FF99A4");
        // Danger buttons (empty the Recycle Bin, delete duplicates): white text on a deep red in both themes, never black
        // on bright red (white on #C42B1C is 5.7:1; the darkest hover and pressed shades stay above 4.5:1).
        Set("DV.DangerFill", "#C42B1C", "#C42B1C");
        Set("DV.DangerFillHover", "#B02518", "#D13438");
        Set("DV.DangerFillPressed", "#961E14", "#A4262C");
        Set("DV.OnDanger", "#FFFFFF", "#FFFFFF");
        Set("DV.Warning", "#B54700", "#FFB066");
        Set("DV.Success", "#0F7B0F", "#6CCB5F");
        Set("DV.Track", "#E5E7EB", "#3A3D45");

        // Pop-ups that float above other programs (drop shelf, clipboard, drag ghost): about 96 % opaque with a clear
        // outline, following the dashboard theme instead of the desktop glass, whose opacity can go down to 30 %.
        Set("Popup.Background", "#F4F7F8FA", "#F420232A");
        Set("Popup.Border", "#FFC9CED6", "#FF4A505C");
        Set("Popup.Title", "#0F002040", "#14FFFFFF");
        Set("Popup.Text", "#1B1B1F", "#F2F3F5");
        Set("Popup.SubText", "#5F6672", "#AEB4BF");
        Set("Popup.Input", "#FFFFFFFF", "#FF2B2F38");

        // The desktop glass, the dock, the launchpad, fan stacks and the top bar take the same accent.
        ApplyGlassAccent();
        DockTheme.UseAccent(accent);
        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    private static readonly string[] PopupKeys = { "Background", "Border", "Title", "Text", "SubText", "Hover", "Selected", "Accent", "Input" };

    /// <summary>
    /// Gives a floating pop-up the pop-up palette: inside <paramref name="root"/> every "Glass.*" brush resolves to the
    /// matching "Popup.*" brush of the current dashboard theme. Call again after <see cref="ThemeChanged"/>.
    /// </summary>
    public static void ApplyPopupPalette(FrameworkElement root)
    {
        var app = Application.Current.Resources;
        foreach (var key in PopupKeys)
            if (app["Popup." + key] is Brush brush) root.Resources["Glass." + key] = brush;
    }

    public static bool IsSystemDark()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch (System.Security.SecurityException)
        {
            return false;
        }
    }

    /// <summary>
    /// Font size of the names in boxes (11–16) and the corner radius of boxes and notes (0–16 DIP), applied live.
    /// Two lines of a name stay visible at every size.
    /// </summary>
    public static void ApplyBoxShape(double fontSize, double cornerRadius)
    {
        var res = Application.Current.Resources;
        var size = Math.Clamp(fontSize, 11, 16);
        var r = Math.Clamp(cornerRadius, 0, 16);
        var inner = Math.Max(0, r - 1);
        res["Glass.ItemFontSize"] = size;
        res["Glass.ItemNameMaxHeight"] = Math.Ceiling(size * 2.67);
        res["Glass.CornerRadius"] = new CornerRadius(r);
        res["Glass.TitleCornerRadius"] = new CornerRadius(inner, inner, 0, 0);
        res["Glass.TitleCornerRadiusCollapsed"] = new CornerRadius(inner);
    }

    /// <summary>Glass brushes for boxes, notes and the drop shelf. <paramref name="opacity"/> is 0.3–1.</summary>
    public static void ApplyMaterial(BoxMaterial material, double opacity)
    {
        var a = (byte)Math.Round(Math.Clamp(opacity, 0.3, 1.0) * 255);
        var res = Application.Current.Resources;
        _material = material;
        switch (material)
        {
            case BoxMaterial.Dark:
                res["Glass.Background"] = Brush(Color.FromArgb(a, 0x1F, 0x22, 0x29));
                res["Glass.Border"] = Brush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
                res["Glass.Title"] = Brush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
                res["Glass.Text"] = Brush(Color.FromRgb(0xF2, 0xF3, 0xF5));
                res["Glass.SubText"] = Brush(Color.FromRgb(0xAE, 0xB4, 0xBF));
                res["Glass.Hover"] = Brush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
                res["Glass.Selected"] = Brush(Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF));
                res["Glass.Input"] = Brush(Color.FromArgb(0x30, 0x00, 0x00, 0x00));
                break;
            case BoxMaterial.Clear:
                res["Glass.Background"] = Brush(Color.FromArgb((byte)(a * 0.45), 0x10, 0x14, 0x1C));
                res["Glass.Border"] = Brush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF));
                res["Glass.Title"] = Brush(Color.FromArgb(0x33, 0x00, 0x00, 0x00));
                res["Glass.Text"] = Brush(Colors.White);
                res["Glass.SubText"] = Brush(Color.FromRgb(0xE2, 0xE6, 0xEC));
                res["Glass.Hover"] = Brush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF));
                res["Glass.Selected"] = Brush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF));
                res["Glass.Input"] = Brush(Color.FromArgb(0x40, 0x00, 0x00, 0x00));
                break;
            default:
                res["Glass.Background"] = Brush(Color.FromArgb(a, 0xF7, 0xF8, 0xFA));
                res["Glass.Border"] = Brush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF));
                res["Glass.Title"] = Brush(Color.FromArgb(0x14, 0x00, 0x20, 0x40));
                res["Glass.Text"] = Brush(Color.FromRgb(0x1B, 0x1B, 0x1F));
                res["Glass.SubText"] = Brush(Color.FromRgb(0x5F, 0x66, 0x72));
                res["Glass.Input"] = Brush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF));
                break;
        }
        ApplyGlassAccent();
    }

    /// <summary>
    /// The accent of the desktop glass (selection frame and marquee, tab underline, drop hint, insertion line): it follows
    /// the box material (light shades on frost, bright ones on the dark and clear glass), in the user's accent colour.
    /// </summary>
    private static void ApplyGlassAccent()
    {
        var res = Application.Current.Resources;
        foreach (var (key, hex) in Accent.GlassResources(_material)) res[key] = Brush(hex);
    }

    private static Color ToColor(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    public static SolidColorBrush Brush(string hex) => Brush(ToColor(hex));

    public static SolidColorBrush Brush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
