using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using DeskVault.Core.Infrastructure;

namespace DeskVault.App.Services;

/// <summary>A language in the language pickers: its code and its own name.</summary>
public sealed record LanguageOption(string Code, string Name);

/// <summary>
/// UI localisation through swappable ResourceDictionaries (Strings/Strings.{lang}.xaml).
/// XAML uses {DynamicResource S.Key} so switching languages updates every open window instantly.
/// </summary>
public static class Loc
{
    private const string Marker = "/Strings/Strings.";

    public static string Current { get; private set; } = CoreText.TraditionalChinese;

    public static event EventHandler? LanguageChanged;

    public static void Apply(string language)
    {
        var lang = CoreText.Normalize(language);
        var app = Application.Current;
        if (app == null) return;
        var merged = app.Resources.MergedDictionaries;
        ResourceDictionary dict;
        try
        {
            dict = Load(lang);
        }
        catch (Exception ex) when (ex is IOException or XamlParseException)
        {
            // A dictionary that cannot be read never leaves the interface without text: English stands in.
            AppLogger.Warn("Strings for " + lang + " could not be loaded; English is used", ex);
            lang = CoreText.English;
            dict = Load(lang);
        }
        var existing = merged.FirstOrDefault(d => d.Source != null && d.Source.OriginalString.Contains(Marker, StringComparison.OrdinalIgnoreCase)
                                                  || d.Source != null && d.Source.OriginalString.StartsWith("Strings/", StringComparison.OrdinalIgnoreCase));
        if (existing != null) merged[merged.IndexOf(existing)] = dict;
        else merged.Add(dict);

        app.Resources["DV.FontFamily"] = new FontFamily(FontStack(lang));

        var culture = new CultureInfo(lang == CoreText.English ? "en-US" : lang);
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;
        CoreText.Language = lang;
        Current = lang;
        LanguageChanged?.Invoke(null, EventArgs.Empty);
    }

    private static ResourceDictionary Load(string lang) =>
        new() { Source = new Uri($"pack://application:,,,/DeskVault;component/Strings/Strings.{lang}.xaml", UriKind.Absolute) };

    /// <summary>
    /// The interface font of a language: Segoe UI (Variable Text on Windows 11) for Latin and Cyrillic, followed by the
    /// Windows UI font of the script, so Japanese uses Japanese glyph shapes and Korean Malgun Gothic.
    /// </summary>
    public static string FontStack(string language) => CoreText.Normalize(language) switch
    {
        CoreText.TraditionalChinese => "Segoe UI Variable Text, Segoe UI, Microsoft JhengHei UI, Microsoft JhengHei",
        CoreText.SimplifiedChinese => "Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI, Microsoft YaHei",
        CoreText.Japanese => "Segoe UI Variable Text, Segoe UI, Yu Gothic UI, Meiryo UI",
        CoreText.Korean => "Segoe UI Variable Text, Segoe UI, Malgun Gothic",
        _ => "Segoe UI Variable Text, Segoe UI",
    };

    /// <summary>The ten interface languages, each by its own name (the same list in every language).</summary>
    public static IReadOnlyList<LanguageOption> Languages { get; } = new[]
    {
        new LanguageOption(CoreText.TraditionalChinese, "繁體中文"),
        new LanguageOption(CoreText.SimplifiedChinese, "简体中文"),
        new LanguageOption(CoreText.English, "English"),
        new LanguageOption(CoreText.Japanese, "日本語"),
        new LanguageOption(CoreText.Korean, "한국어"),
        new LanguageOption(CoreText.German, "Deutsch"),
        new LanguageOption(CoreText.Russian, "Русский"),
        new LanguageOption(CoreText.Spanish, "Español"),
        new LanguageOption(CoreText.BrazilianPortuguese, "Português (Brasil)"),
        new LanguageOption(CoreText.French, "Français"),
    };

    public static string T(string key)
    {
        var value = Application.Current?.TryFindResource(key) as string;
        return value ?? key;
    }

    public static string F(string key, params object?[] args) => string.Format(CultureInfo.CurrentCulture, T(key), args);

    /// <summary>A short list as the interface language writes one: "A、B" in Chinese and Japanese, "A, B" otherwise.</summary>
    public static string JoinList(IEnumerable<string> items) =>
        string.Join(Current is CoreText.TraditionalChinese or CoreText.SimplifiedChinese or CoreText.Japanese ? "、" : ", ", items);
}
