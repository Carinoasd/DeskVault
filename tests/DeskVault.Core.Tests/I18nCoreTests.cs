using System.Text.RegularExpressions;
using DeskVault.Core.Dock;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Core.Rules;
using DeskVault.Core.Storage;

namespace DeskVault.Core.Tests;

/// <summary>
/// 1.3 ten interface languages in the Core layer: language detection, every Core string in all ten languages, the
/// calendar tile, the top bar clock, the weather's place-name language and the language setting's round trips.
/// </summary>
public class I18nCoreTests : IDisposable
{
    private readonly Sandbox _sb = new();

    public void Dispose()
    {
        CoreText.Language = CoreText.TraditionalChinese;
        _sb.Dispose();
    }

    public static readonly string[] Ten = { "zh-TW", "zh-CN", "en", "ja", "ko", "de", "ru", "es", "pt-BR", "fr" };

    [Fact]
    public void TenLanguages_AreSupported_InAFixedOrder()
    {
        Assert.Equal(Ten, CoreText.SupportedLanguages);
        Assert.Equal(Ten, new[] { CoreText.TraditionalChinese, CoreText.SimplifiedChinese, CoreText.English, CoreText.Japanese, CoreText.Korean,
            CoreText.German, CoreText.Russian, CoreText.Spanish, CoreText.BrazilianPortuguese, CoreText.French });
    }

    [Theory]
    [InlineData("ja-JP", "ja")]
    [InlineData("ja", "ja")]
    [InlineData("ko-KR", "ko")]
    [InlineData("de-DE", "de")]
    [InlineData("de-AT", "de")]
    [InlineData("de-CH", "de")]
    [InlineData("ru-RU", "ru")]
    [InlineData("ru-UA", "ru")]
    [InlineData("es-ES", "es")]
    [InlineData("es-MX", "es")]
    [InlineData("es-419", "es")]
    [InlineData("pt-BR", "pt-BR")]
    [InlineData("pt-PT", "pt-BR")]
    [InlineData("pt", "pt-BR")]
    [InlineData("fr-FR", "fr")]
    [InlineData("fr-CA", "fr")]
    [InlineData("zh-Hans", "zh-CN")]
    [InlineData("zh-Hans-SG", "zh-CN")]
    [InlineData("zh-Hant-TW", "zh-TW")]
    [InlineData("zh-MO", "zh-TW")]
    [InlineData("zh", "zh-TW")]
    [InlineData("zh_CN", "zh-CN")]
    [InlineData("en-GB", "en")]
    [InlineData("it-IT", "en")]
    [InlineData("nl-NL", "en")]
    [InlineData("uk-UA", "en")]
    [InlineData("kok-IN", "en")]
    [InlineData("dsb-DE", "en")]
    [InlineData("frr-DE", "en")]
    [InlineData("", "en")]
    [InlineData("  ", "en")]
    public void Detection_MapsEveryCultureOfTheTenLanguages_AndKeepsEnglishForTheRest(string culture, string expected) =>
        Assert.Equal(expected, CoreText.DetectFromCulture(culture));

    [Fact]
    public void Normalize_AcceptsAnySpelling_AndSupportedIsExact()
    {
        Assert.Equal("pt-BR", CoreText.Normalize("PT-br"));
        Assert.Equal("ja", CoreText.Normalize("ja-JP"));
        Assert.Equal("ko", CoreText.Normalize(" KO "));
        Assert.Equal("en", CoreText.Normalize("xx"));
        Assert.Equal("zh-TW", CoreText.Normalize(""));
        Assert.Equal("ja", CoreText.Supported("JA"));
        Assert.Equal("pt-BR", CoreText.Supported("pt-br"));
        Assert.Null(CoreText.Supported("ja-JP"));
        Assert.Null(CoreText.Supported("pt"));
        Assert.Null(CoreText.Supported(null));
        foreach (var lang in Ten)
        {
            CoreText.Language = lang;
            Assert.Equal(lang, CoreText.Language);
        }
    }

    [Fact]
    public void EveryCoreString_HasTenTranslations_WithTheSamePlaceholders_InTheRightScript()
    {
        var placeholder = new Regex(@"\{\d+\}");
        var failures = new List<string>();
        foreach (var key in CoreText.Keys)
        {
            var tw = CoreText.Get(key, "zh-TW");
            var expected = placeholder.Matches(tw).Select(m => m.Value).OrderBy(v => v).ToList();
            foreach (var lang in Ten)
            {
                var text = CoreText.Get(key, lang);
                if (string.IsNullOrWhiteSpace(text) || text == key) failures.Add($"{lang}:{key} is missing");
                if (text != text.Trim()) failures.Add($"{lang}:{key} has surrounding spaces");
                if (!placeholder.Matches(text).Select(m => m.Value).OrderBy(v => v).SequenceEqual(expected)) failures.Add($"{lang}:{key} placeholders differ");
                var script = lang switch
                {
                    "zh-TW" or "zh-CN" => text.Any(c => c >= 0x4E00 && c <= 0x9FFF),
                    "ja" => text.Any(c => c >= 0x3040 && c <= 0x30FF || c >= 0x4E00 && c <= 0x9FFF) || key == "Virtual.ThisPc",
                    "ko" => text.Any(c => c >= 0xAC00 && c <= 0xD7A3),
                    "ru" => text.Any(c => c >= 0x0400 && c <= 0x04FF),
                    _ => text.All(c => c < 0x2E80),
                };
                if (!script) failures.Add($"{lang}:{key} \"{text}\" is not in the language's script");
            }
            // The seven new languages are real translations, not the English text copied over (product and unit names aside).
            foreach (var lang in new[] { "ja", "ko", "ru" })
                if (CoreText.Get(key, lang) == CoreText.Get(key, "en") && key != "Virtual.ThisPc") failures.Add($"{lang}:{key} is English");
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
        Assert.True(CoreText.Keys.Count() >= 50);
    }

    [Fact]
    public void FolderAndSuffixNames_AreValidFileNames_InEveryLanguage()
    {
        var invalid = Path.GetInvalidFileNameChars();
        foreach (var key in CoreText.Keys.Where(k => k.StartsWith("Folder.", StringComparison.Ordinal) || k is "Ext.Other" or "Suffix.Restored"))
            foreach (var lang in Ten)
            {
                var name = CoreText.Get(key, lang);
                Assert.DoesNotContain(name, c => invalid.Contains(c));
                Assert.False(name.EndsWith('.') || name.EndsWith(' '), $"{lang}:{key}");
            }
    }

    [Fact]
    public void DefaultNames_AreRecognisedInEveryLanguage()
    {
        var inbox = CoreText.AllTranslations(AutoCategorizer.Inbox).ToList();
        foreach (var lang in Ten) Assert.Contains(CoreText.Get(AutoCategorizer.Inbox, lang), inbox);
        Assert.Equal(inbox.Count, inbox.Distinct().Count());
        Assert.Contains("Eingang", inbox);
        Assert.Contains("受信トレイ", inbox);
        Assert.Empty(CoreText.AllTranslations("No.Such.Key"));
        // The default rules come in the interface language.
        foreach (var lang in Ten)
        {
            var rules = DefaultRulePresets.Create(lang);
            Assert.Contains(rules, r => r.Name == CoreText.Get("Rule.Images", lang) && r.Action.Target.Contains(CoreText.Get("Folder.Images", lang)));
        }
    }

    [Theory]
    [InlineData("zh-TW", "12月")]
    [InlineData("zh-CN", "12月")]
    [InlineData("en", "DEC")]
    [InlineData("ja", "12月")]
    [InlineData("ko", "12월")]
    [InlineData("de", "Dez.")]
    [InlineData("ru", "дек.")]
    [InlineData("es", "dic.")]
    [InlineData("pt-BR", "dez.")]
    [InlineData("fr", "déc.")]
    public void CalendarTile_ShowsTheMonthInEachLanguage(string lang, string december) =>
        Assert.Equal(december, DockCalendar.MonthLabel(new DateTime(2026, 12, 1), lang));

    [Fact]
    public void CalendarTile_MonthsAreShort_AndRussianIsNominative()
    {
        Assert.Equal("май", DockCalendar.MonthLabel(new DateTime(2026, 5, 4), "ru"));
        Assert.Equal("März", DockCalendar.MonthLabel(new DateTime(2026, 3, 4), "de"));
        Assert.Equal("févr.", DockCalendar.MonthLabel(new DateTime(2026, 2, 4), "fr"));
        foreach (var lang in Ten)
            for (var m = 1; m <= 12; m++)
                Assert.InRange(DockCalendar.MonthLabel(new DateTime(2026, m, 1), lang).Length, 2, 5);
    }

    [Theory]
    [InlineData("zh-TW", "12月1日 週二 11:34")]
    [InlineData("zh-CN", "12月1日 周二 11:34")]
    [InlineData("en", "Tue Dec 1 11:34")]
    [InlineData("ja", "12月1日(火) 11:34")]
    [InlineData("ko", "12월 1일 (화) 11:34")]
    [InlineData("de", "Di., 1. Dez. 11:34")]
    [InlineData("ru", "вт, 1 дек. 11:34")]
    [InlineData("es", "mar., 1 dic. 11:34")]
    [InlineData("pt-BR", "ter., 1 de dez. 11:34")]
    [InlineData("fr", "mar. 1 déc. 11:34")]
    public void TopBarClock_WritesTheDateAsEachLanguageDoes(string lang, string expected) =>
        Assert.Equal(expected, SystemMetricsFormatter.Clock(new DateTime(2026, 12, 1, 11, 34, 12), lang));

    [Fact]
    public void TopBarClock_UsesTheGenitiveInRussianDates_And24Hours()
    {
        Assert.Equal("пн, 4 мая 23:05", SystemMetricsFormatter.Clock(new DateTime(2026, 5, 4, 23, 5, 0), "ru"));
        Assert.Equal("So., 29. Nov. 08:45", SystemMetricsFormatter.Clock(new DateTime(2026, 11, 29, 8, 45, 0), "de"));
        Assert.Equal("dim. 29 nov. 08:45", SystemMetricsFormatter.Clock(new DateTime(2026, 11, 29, 8, 45, 0), "fr"));
        // Every weekday of every language (a week from Sunday 29 November 2026).
        foreach (var lang in Ten)
        {
            var texts = Enumerable.Range(0, 7).Select(d => SystemMetricsFormatter.Clock(new DateTime(2026, 11, 29).AddDays(d), lang)).ToList();
            Assert.Equal(7, texts.Distinct().Count());
            Assert.All(texts, t => Assert.EndsWith(" 00:00", t));
        }
    }

    [Theory]
    [InlineData("zh-TW", "zh")]
    [InlineData("zh-CN", "zh")]
    [InlineData("en", "en")]
    [InlineData("ja", "ja")]
    [InlineData("ko", "ko")]
    [InlineData("de", "de")]
    [InlineData("ru", "ru")]
    [InlineData("es", "es")]
    [InlineData("pt-BR", "pt")]
    [InlineData("fr", "fr")]
    [InlineData("", "en")]
    [InlineData(null, "en")]
    public void Weather_AsksForPlaceNamesInTheInterfaceLanguage(string? lang, string code)
    {
        Assert.Equal(code, WeatherModel.GeocodingLanguage(lang));
        if (lang is { Length: > 0 })
        {
            var uri = WeatherModel.GeocodingUri("Berlin", lang)!;
            Assert.Equal($"https://geocoding-api.open-meteo.com/v1/search?name=Berlin&count=1&language={code}&format=json", uri.AbsoluteUri);
            Assert.True(WeatherModel.IsAllowed(uri));
        }
    }

    [Fact]
    public void LanguageSetting_KeepsEachOfTheTen_AndDropsAnythingElse()
    {
        foreach (var lang in Ten)
        {
            Assert.Equal(lang, new AppSettings { Language = lang }.Normalize().Language);
            Assert.Equal(lang, new AppSettings { Language = lang.ToUpperInvariant() }.Normalize().Language);
        }
        foreach (var other in new[] { "it", "ja-JP", "pt", "xx", "" })
            Assert.Equal("", new AppSettings { Language = other }.Normalize().Language);
        Assert.Equal("", new AppSettings { Language = null! }.Normalize().Language);
    }

    [Fact]
    public void LanguageSetting_SurvivesTheDatabase_AndAnExport()
    {
        var repo = new SqliteRepository(Path.Combine(_sb.Dir("db"), "deskvault.db"));
        foreach (var lang in Ten)
        {
            var s = repo.LoadSettings();
            s.Language = lang;
            repo.SaveSettings(s);
            Assert.Equal(lang, repo.LoadSettings().Language);
            Assert.Equal(lang, SettingsPorter.Import(SettingsPorter.Export(s, Array.Empty<TidyRule>())).Settings.Language);
        }
    }
}
