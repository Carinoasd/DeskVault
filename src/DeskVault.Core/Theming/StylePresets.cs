using DeskVault.Core.Models;

namespace DeskVault.Core.Theming;

public enum StylePresetId
{
    FrostMinimal = 0,
    MidnightGlow = 1,
    CrystalClear = 2,
    ObsidianFocus = 3,
    BusinessClean = 4,
}

/// <summary>One complete look: dashboard theme, glass of boxes and notes, dock style and the recommended accent.</summary>
public sealed record StylePreset(
    StylePresetId Id,
    ThemeMode Theme,
    BoxMaterial Material,
    double BoxOpacity,
    double BoxCornerRadius,
    DockStyle DockStyle,
    double DockOpacity,
    string AccentHex);

/// <summary>
/// The five one-click looks. Applying one changes only what makes up the look; the dock's on/off switch, edge and
/// icon size, the top bar switch, the boxes' places and every other choice stay as they are. A preset counts as
/// selected only while every one of its values is still in place, so any later tweak simply unselects it.
/// </summary>
public static class StylePresets
{
    public static IReadOnlyList<StylePreset> All { get; } = new[]
    {
        new StylePreset(StylePresetId.FrostMinimal, ThemeMode.Light, BoxMaterial.Frost, 0.86, 12, DockStyle.Glass, 0.86, "#005FB8"),
        new StylePreset(StylePresetId.MidnightGlow, ThemeMode.Dark, BoxMaterial.Dark, 0.82, 12, DockStyle.DeepDark, 0.88, "#2B7DE9"),
        new StylePreset(StylePresetId.CrystalClear, ThemeMode.Dark, BoxMaterial.Clear, 0.62, 14, DockStyle.Glass, 0.74, "#0EA5E9"),
        new StylePreset(StylePresetId.ObsidianFocus, ThemeMode.Dark, BoxMaterial.Dark, 0.92, 8, DockStyle.Flat, 0.94, "#5B65DC"),
        new StylePreset(StylePresetId.BusinessClean, ThemeMode.Light, BoxMaterial.Frost, 0.94, 6, DockStyle.Flat, 0.95, "#0F6CBD"),
    };

    public static StylePreset Get(StylePresetId id) => All.First(p => p.Id == id);

    /// <summary>
    /// Writes the look of <paramref name="preset"/> into <paramref name="settings"/>. The preset brings its own accent, so
    /// following the wallpaper's colour is turned off.
    /// </summary>
    public static void ApplyTo(AppSettings settings, StylePreset preset)
    {
        settings.Theme = preset.Theme;
        settings.Material = preset.Material;
        settings.BoxOpacity = preset.BoxOpacity;
        settings.BoxCornerRadius = preset.BoxCornerRadius;
        settings.DockStyle = preset.DockStyle;
        settings.DockOpacity = preset.DockOpacity;
        settings.AccentColorHex = AccentPalette.ToSetting(preset.AccentHex);
        settings.AutoWallpaperAccent = false;
    }

    /// <summary>The preset whose every value is in place in <paramref name="settings"/>, or null after any tweak.</summary>
    public static StylePresetId? Match(AppSettings settings)
    {
        foreach (var p in All)
        {
            if (settings.Theme == p.Theme && settings.Material == p.Material
                && Math.Abs(settings.BoxOpacity - p.BoxOpacity) < 0.005 && Math.Abs(settings.BoxCornerRadius - p.BoxCornerRadius) < 0.5
                && settings.DockStyle == p.DockStyle && Math.Abs(settings.DockOpacity - p.DockOpacity) < 0.005
                && AccentPalette.EffectiveHex(settings.AccentColorHex) == AccentPalette.EffectiveHex(p.AccentHex))
                return p.Id;
        }
        return null;
    }
}
