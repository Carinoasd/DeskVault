using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using DeskVault.Core.Infrastructure;

namespace DeskVault.App.Services;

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

        app.Resources["DV.FontFamily"] = new FontFamily(lang switch
        {
            CoreText.SimplifiedChinese => "Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI, Microsoft YaHei",
            CoreText.English => "Segoe UI Variable Text, Segoe UI, Microsoft JhengHei UI",
            _ => "Segoe UI Variable Text, Segoe UI, Microsoft JhengHei UI, Microsoft JhengHei",
        });

        var culture = new CultureInfo(lang == CoreText.English ? "en-US" : lang);
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;
        CoreText.Language = lang;
        Current = lang;
        LanguageChanged?.Invoke(null, EventArgs.Empty);
    }

    private static ResourceDictionary Load(string lang) =>
        new() { Source = new Uri($"pack://application:,,,/DeskVault;component/Strings/Strings.{lang}.xaml", UriKind.Absolute) };

    public static string T(string key)
    {
        var value = Application.Current?.TryFindResource(key) as string;
        return value ?? key;
    }

    public static string F(string key, params object?[] args) => string.Format(CultureInfo.CurrentCulture, T(key), args);
}
