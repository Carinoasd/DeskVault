using System.Windows;
using System.Windows.Media;
using DeskVault.Core.Models;
using Microsoft.Win32;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace DeskVault.App.Services;

/// <summary>
/// Dashboard light/dark theme (WPF-UI + DeskVault palette, Fluent accent #005FB8) and the
/// independent glass material of desktop boxes and notes (frost / dark / clear).
/// No Mica or other Windows 11-only backdrop is ever used.
/// </summary>
public static class ThemeService
{
    public static readonly Color FluentBlue = Color.FromRgb(0x00, 0x5F, 0xB8);

    public static bool IsDark { get; private set; }

    public static event EventHandler? ThemeChanged;

    /// <summary>Dark ↔ light (from "follow Windows" too: the opposite of what shows), saved. Alt+Q "&gt; theme" and --cmd.</summary>
    public static void ToggleLightDark()
    {
        var s = AppHost.Current.Settings;
        s.Theme = IsDark ? ThemeMode.Light : ThemeMode.Dark;
        ApplyTheme(s.Theme);
        AppHost.Current.SaveSettings();
    }

    public static void ApplyTheme(ThemeMode mode)
    {
        var dark = mode switch
        {
            ThemeMode.Dark => true,
            ThemeMode.System => IsSystemDark(),
            _ => false,
        };
        IsDark = dark;
        var appTheme = dark ? ApplicationTheme.Dark : ApplicationTheme.Light;
        ApplicationThemeManager.Apply(appTheme, WindowBackdropType.None, false);
        ApplicationAccentColorManager.Apply(dark ? Color.FromRgb(0x4C, 0xC2, 0xFF) : FluentBlue, appTheme, false, false);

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

        // Primary (accent) buttons, check boxes and switches: WPF-UI pairs its dark-theme accent with black text.
        // A bright blue with pure white text stays readable in both themes (white on #1B75D0 is 4.7:1, on #005FB8 6.3:1);
        // hover and pressed shades keep at least 4.5:1.
        Set("AccentFillColorDefaultBrush", "#005FB8", "#1B75D0");
        Set("AccentFillColorSecondaryBrush", "#1A6FC2", "#1A6CC0");
        Set("AccentFillColorTertiaryBrush", "#2A76BF", "#155DA8");
        Set("TextOnAccentFillColorPrimaryBrush", "#FFFFFF", "#FFFFFF");
        Set("TextOnAccentFillColorSecondaryBrush", "#F2F7FD", "#F2F7FD");
        Set("AccentButtonBackground", "#005FB8", "#1B75D0");
        Set("AccentButtonBackgroundPointerOver", "#1A6FC2", "#1A6CC0");
        Set("AccentButtonBackgroundPressed", "#2A76BF", "#155DA8");
        Set("AccentButtonBorderBrushPressed", "#2A76BF", "#155DA8");
        Set("AccentButtonForeground", "#FFFFFF", "#FFFFFF");
        Set("AccentButtonForegroundPointerOver", "#FFFFFF", "#FFFFFF");
        Set("AccentButtonForegroundPressed", "#F2F7FD", "#F2F7FD");

        // Switches: WPF-UI's dark theme puts a black knob on its light accent. Both themes use the same bright blue
        // track with a pure white knob (white on #1B75D0 is 4.7:1), so every switch in the dark dashboard matches.
        Set("ToggleSwitchFillOn", "#005FB8", "#1B75D0");
        Set("ToggleSwitchFillOnPointerOver", "#1A6FC2", "#1A6CC0");
        Set("ToggleSwitchFillOnPressed", "#2A76BF", "#155DA8");
        Set("ToggleSwitchStrokeOn", "#005FB8", "#1B75D0");
        Set("ToggleSwitchStrokeOnPointerOver", "#1A6FC2", "#1A6CC0");
        Set("ToggleSwitchStrokeOnPressed", "#2A76BF", "#155DA8");
        Set("ToggleSwitchKnobFillOn", "#FFFFFF", "#FFFFFF");
        Set("ToggleSwitchKnobFillOnPointerOver", "#FFFFFF", "#FFFFFF");
        Set("ToggleSwitchKnobFillOnPressed", "#FFFFFF", "#FFFFFF");
        // Check boxes follow the same pairing (WPF-UI draws a black tick on its light accent in the dark theme).
        Set("CheckBoxCheckBackgroundFillChecked", "#005FB8", "#1B75D0");
        Set("CheckBoxCheckBackgroundFillCheckedPointerOver", "#1A6FC2", "#1A6CC0");
        Set("CheckBoxCheckBackgroundFillCheckedPressed", "#2A76BF", "#155DA8");
        Set("CheckBoxCheckGlyphForeground", "#FFFFFF", "#FFFFFF");

        Set("DV.WindowBackground", "#F3F4F8", "#1C1E24");
        Set("DV.NavBackground", "#F3F4F8", "#1C1E24");
        Set("DV.CardBackground", "#FFFFFF", "#2B2F38");
        Set("DV.CardHover", "#F9F9FB", "#323640");
        Set("DV.CardBorder", "#E3E5EA", "#3D424E");
        Set("DV.PreviewBackground", "#E8EFF7", "#2D3846");
        Set("DV.Accent", "#005FB8", "#4CC2FF");
        Set("DV.AccentSoft", "#E1ECF7", "#1F3B57");
        Set("DV.OnAccent", "#FFFFFF", "#00131F");
        Set("DV.TextPrimary", "#1B1B1F", "#F3F4F6");
        Set("DV.TextSecondary", "#5F6672", "#B8BEC9");
        Set("DV.TextTertiary", "#687080", "#9AA0AC");
        Set("DV.Divider", "#E7E9EE", "#33363D");
        Set("DV.NavSelected", "#E6E9EF", "#2C3038");
        Set("DV.NavHover", "#ECEEF2", "#262930");
        Set("DV.WireFrame", "#FFFFFF", "#3A414D");
        Set("DV.WireStroke", "#9AA5B5", "#7D8796");
        Set("DV.WireBlock", "#C6D1DF", "#59667A");
        Set("DV.WireAccent", "#7FA8D6", "#4C8FD6");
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
        Set("Popup.Hover", "#1A005FB8", "#24FFFFFF");
        Set("Popup.Selected", "#2E005FB8", "#3AFFFFFF");
        Set("Popup.Accent", "#005FB8", "#1B75D0");
        Set("Popup.Input", "#FFFFFFFF", "#FF2B2F38");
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
        switch (material)
        {
            case BoxMaterial.Dark:
                res["Glass.Marquee"] = Brush(Color.FromArgb(0x38, 0x4C, 0xC2, 0xFF));
                res["Glass.Background"] = Brush(Color.FromArgb(a, 0x1F, 0x22, 0x29));
                res["Glass.Border"] = Brush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
                res["Glass.Title"] = Brush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF));
                res["Glass.Text"] = Brush(Color.FromRgb(0xF2, 0xF3, 0xF5));
                res["Glass.SubText"] = Brush(Color.FromRgb(0xAE, 0xB4, 0xBF));
                res["Glass.Hover"] = Brush(Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
                res["Glass.Selected"] = Brush(Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF));
                res["Glass.Accent"] = Brush(Color.FromRgb(0x4C, 0xC2, 0xFF));
                res["Glass.Input"] = Brush(Color.FromArgb(0x30, 0x00, 0x00, 0x00));
                break;
            case BoxMaterial.Clear:
                res["Glass.Marquee"] = Brush(Color.FromArgb(0x40, 0x8F, 0xD3, 0xFF));
                res["Glass.Background"] = Brush(Color.FromArgb((byte)(a * 0.45), 0x10, 0x14, 0x1C));
                res["Glass.Border"] = Brush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF));
                res["Glass.Title"] = Brush(Color.FromArgb(0x33, 0x00, 0x00, 0x00));
                res["Glass.Text"] = Brush(Colors.White);
                res["Glass.SubText"] = Brush(Color.FromRgb(0xE2, 0xE6, 0xEC));
                res["Glass.Hover"] = Brush(Color.FromArgb(0x38, 0xFF, 0xFF, 0xFF));
                res["Glass.Selected"] = Brush(Color.FromArgb(0x50, 0xFF, 0xFF, 0xFF));
                res["Glass.Accent"] = Brush(Color.FromRgb(0x8F, 0xD3, 0xFF));
                res["Glass.Input"] = Brush(Color.FromArgb(0x40, 0x00, 0x00, 0x00));
                break;
            default:
                res["Glass.Marquee"] = Brush(Color.FromArgb(0x30, 0x00, 0x5F, 0xB8));
                res["Glass.Background"] = Brush(Color.FromArgb(a, 0xF7, 0xF8, 0xFA));
                res["Glass.Border"] = Brush(Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF));
                res["Glass.Title"] = Brush(Color.FromArgb(0x14, 0x00, 0x20, 0x40));
                res["Glass.Text"] = Brush(Color.FromRgb(0x1B, 0x1B, 0x1F));
                res["Glass.SubText"] = Brush(Color.FromRgb(0x5F, 0x66, 0x72));
                res["Glass.Hover"] = Brush(Color.FromArgb(0x22, 0x00, 0x5F, 0xB8));
                res["Glass.Selected"] = Brush(Color.FromArgb(0x38, 0x00, 0x5F, 0xB8));
                res["Glass.Accent"] = Brush(FluentBlue);
                res["Glass.Input"] = Brush(Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF));
                break;
        }
    }

    public static SolidColorBrush Brush(string hex) => Brush((Color)ColorConverter.ConvertFromString(hex));

    public static SolidColorBrush Brush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}
