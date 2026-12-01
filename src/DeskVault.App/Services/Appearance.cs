using DeskVault.Core.Infrastructure;
using DeskVault.Core.Theming;
using DeskVault.Win32;

namespace DeskVault.App.Services;

/// <summary>
/// One place that changes the look: a one-click style preset, an accent colour, or the colour of the current wallpaper.
/// Each applies at once to the dashboard, pop-ups, desktop glass, dock, launchpad and top bar, and is saved (the dock
/// and the wallpaper listener follow the saved settings).
/// </summary>
public static class Appearance
{
    /// <summary>The whole look of <paramref name="id"/>: theme, glass, corner radius, dock style and its accent.</summary>
    public static void ApplyPreset(StylePresetId id)
    {
        var s = AppHost.Current.Settings;
        StylePresets.ApplyTo(s, StylePresets.Get(id));
        ThemeService.ApplyTheme(s.Theme, s.AccentColorHex);
        ThemeService.ApplyMaterial(s.Material, s.BoxOpacity);
        ThemeService.ApplyBoxShape(s.BoxFontSize, s.BoxCornerRadius);
        AppHost.Current.SaveSettings();
        AppLogger.Info("Style preset applied: " + id);
    }

    /// <summary>
    /// A colour chosen by hand (a swatch, or back to the classic blue): it replaces the wallpaper's colour, so following
    /// the wallpaper is turned off.
    /// </summary>
    public static void SetAccent(string? hex)
    {
        var s = AppHost.Current.Settings;
        s.AutoWallpaperAccent = false;
        Apply(hex);
    }

    /// <summary>Reads the current wallpaper's colour off the UI thread; null when it has none (the reason is shown).</summary>
    public static async Task<string?> PickFromWallpaperAsync(bool notify)
    {
        string? path = null;
        string? hex = null;
        await Task.Run(() =>
        {
            path = WallpaperAccentExtractor.WallpaperPath();
            if (path != null) hex = WallpaperAccentExtractor.ExtractAccentHex(path);
        });
        if (hex == null)
        {
            if (notify) ToastService.ShowInfo(Loc.T(path == null ? "S.Accent.NoWallpaper" : "S.Accent.NoColour"), "");
            return null;
        }
        Apply(hex);
        return hex;
    }

    /// <summary>The colour of a new wallpaper, taken automatically (following the wallpaper stays on).</summary>
    public static void FollowWallpaper(string hex) => Apply(hex);

    /// <summary>Applies and saves <paramref name="hex"/> unless it is already the accent in use.</summary>
    private static void Apply(string? hex)
    {
        var s = AppHost.Current.Settings;
        var value = AccentPalette.ToSetting(hex);
        if (value != s.AccentColorHex || ThemeService.Accent.BaseHex != AccentPalette.EffectiveHex(value))
        {
            s.AccentColorHex = value;
            ThemeService.ApplyAccent(value);
            AppLogger.Info("Accent colour: " + AccentPalette.EffectiveHex(value));
        }
        AppHost.Current.SaveSettings();
    }
}
