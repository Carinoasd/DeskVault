using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace DeskVault.Core.Tests;

/// <summary>
/// 1.3 ten languages in the WPF app: the seven new dictionaries are written in their own script (not English left in
/// place), every language has its font, the language pickers of the settings page and the welcome wizard list the ten
/// languages by their own names, and the published exe carries the framework's own texts for each language.
/// </summary>
public class I18nAppAuditTests
{
    private static string RepoRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static string App(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { RepoRoot(), "src", "DeskVault.App" }.Concat(parts).ToArray())).Replace("\r\n", "\n");

    private static Dictionary<string, string> Dictionary(string lang)
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        var doc = XDocument.Load(Path.Combine(RepoRoot(), "src", "DeskVault.App", "Strings", $"Strings.{lang}.xaml"));
        return doc.Root!.Elements().Where(e => e.Attribute(x + "Key") != null).ToDictionary(e => e.Attribute(x + "Key")!.Value, e => e.Value);
    }

    private static bool IsJapanese(char c) => c is >= '぀' and <= 'ヿ' or >= '一' and <= '鿿' or >= '！' and <= '～';

    private static bool IsHangul(char c) => c is >= '가' and <= '힣';

    private static bool IsCyrillic(char c) => c is >= 'Ѐ' and <= 'ӿ';

    /// <summary>Entries that are product names, units, key names or numbers only, the same in every language.</summary>
    private static readonly HashSet<string> Universal = new(StringComparer.Ordinal)
    {
        "S.App.Name", "S.RuleTest.UnitMB", "S.Dock.Launchpad", "S.Tray.Launchpad", "S.Clean.ProgressOf", "S.RuleTest.Match",
        "S.Preview.Resolution", "S.Common.OK", "S.Drop.Zip",
    };

    [Theory]
    [InlineData("ja")]
    [InlineData("ko")]
    [InlineData("ru")]
    public void NewDictionaries_InAnotherScript_AreWrittenInIt(string lang)
    {
        Func<char, bool> script = lang switch { "ja" => IsJapanese, "ko" => IsHangul, _ => IsCyrillic };
        var dict = Dictionary(lang);
        var english = Dictionary("en");
        var latinOnly = dict.Where(kv => !kv.Value.Any(script) && kv.Value.Any(char.IsLetter) && !Universal.Contains(kv.Key) && !WrittenInLatin(lang).Contains(kv.Key))
            .Select(kv => $"{kv.Key} = {kv.Value}").ToList();
        Assert.True(latinOnly.Count == 0, $"{lang} entries without {lang} text: " + string.Join("; ", latinOnly));
        Assert.Equal(english.Keys.OrderBy(k => k), dict.Keys.OrderBy(k => k));
    }

    /// <summary>Names the language's own Windows writes in Latin letters (Japanese Windows calls This PC "PC").</summary>
    private static HashSet<string> WrittenInLatin(string lang) => lang switch
    {
        "ja" => new HashSet<string>(StringComparer.Ordinal) { "S.Virtual.ThisPc", "S.Dock.ThisPc" },
        _ => new HashSet<string>(StringComparer.Ordinal),
    };

    [Theory]
    [InlineData("de")]
    [InlineData("es")]
    [InlineData("pt-BR")]
    [InlineData("fr")]
    public void NewDictionaries_InLatinScript_AreNotEnglishLeftInPlace(string lang)
    {
        var dict = Dictionary(lang);
        var english = Dictionary("en");
        var same = dict.Where(kv => kv.Value == english[kv.Key] && kv.Value.Any(char.IsLetter) && !Universal.Contains(kv.Key) && !SameInEnglish(lang).Contains(kv.Key))
            .Select(kv => $"{kv.Key} = {kv.Value}").ToList();
        Assert.True(same.Count == 0, $"{lang} entries still in English: " + string.Join("; ", same));
        // Accented letters of the language are actually used.
        var accents = lang switch { "de" => "äöüßÄÖÜ", "es" => "áéíóúñ¿¡", "pt-BR" => "ãõçáéíóúâêô", _ => "éèàçêùôœ’" };
        Assert.True(dict.Values.Count(v => v.Any(accents.Contains)) > 100, lang + " looks unaccented");
    }

    /// <summary>Words a language really writes like English (checked by hand; Windows uses them too).</summary>
    private static HashSet<string> SameInEnglish(string lang) => lang switch
    {
        // German Windows writes Desktop, Downloads, Backup and Offline as they are; Material, Memo, Layout, Orange and
        // Genie are German words too.
        "de" => new HashSet<string>(StringComparer.Ordinal)
        {
            "S.Shelf.Material", "S.Note.Memo", "S.Dash.SnapshotDefaultName", "S.Scope.Desktop", "S.Scope.Downloads", "S.Set.Backup",
            "S.Search.Source.Desktop", "S.Color.Orange", "S.Dock.MinimizeEffect.Genie", "S.TopBar.Desktop", "S.Weather.Offline",
        },
        // "Material", "General", "Variables: {ArchiveRoot} …" are Spanish words too.
        "es" => new HashSet<string>(StringComparer.Ordinal) { "S.Shelf.Material", "S.Common.General", "S.Rule.Variables" },
        // "Type", "Orange", "Volume", "Indigo" are French words too (French Windows writes them so).
        "fr" => new HashSet<string>(StringComparer.Ordinal) { "S.Preview.Type", "S.Color.Orange", "S.TopBar.Volume", "S.Accent.Indigo" },
        _ => new HashSet<string>(StringComparer.Ordinal),
    };

    /// <summary>
    /// XAML trims the spaces around a plain sys:String and folds its line breaks into spaces, so rule summaries read
    /// "…jpgandName contains…". Every entry that needs its spaces or line breaks (the " and " / " or " joiners, the
    /// cooldown suffix, a two-line message) is marked xml:space="preserve", in every language.
    /// </summary>
    [Fact]
    public void SpacesAndLineBreaksThatMatter_ArePreserved_InEveryLanguage()
    {
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        foreach (var lang in I18nCoreTests.Ten)
        {
            var doc = XDocument.Load(Path.Combine(RepoRoot(), "src", "DeskVault.App", "Strings", $"Strings.{lang}.xaml"), LoadOptions.PreserveWhitespace);
            foreach (var e in doc.Root!.Elements().Where(e => e.Attribute(x + "Key") != null))
            {
                var key = e.Attribute(x + "Key")!.Value;
                var needsIt = e.Value != e.Value.Trim() || e.Value.Contains('\n')
                              || key is "S.Rule.And" or "S.Rule.Or" or "S.Rule.CooldownShort" or "S.Set.SharedFolderDetail";
                if (needsIt) Assert.True(e.Attribute(XNamespace.Xml + "space")?.Value == "preserve", $"{lang}:{key} needs xml:space=\"preserve\"");
            }
        }
    }

    [Fact]
    public void EveryLanguage_HasItsFont()
    {
        var loc = App("Services", "Loc.cs");
        foreach (var expected in new[]
                 {
                     "CoreText.Japanese => \"Segoe UI Variable Text, Segoe UI, Yu Gothic UI, Meiryo UI\"",
                     "CoreText.Korean => \"Segoe UI Variable Text, Segoe UI, Malgun Gothic\"",
                     "_ => \"Segoe UI Variable Text, Segoe UI\"",
                     "CoreText.TraditionalChinese => \"Segoe UI Variable Text, Segoe UI, Microsoft JhengHei UI, Microsoft JhengHei\"",
                     "CoreText.SimplifiedChinese => \"Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI, Microsoft YaHei\"",
                     "app.Resources[\"DV.FontFamily\"] = new FontFamily(FontStack(lang));",
                 })
            Assert.Contains(expected, loc);
        // Dashboard pages live in a navigation frame, which stops inherited values: each page takes the font itself,
        // otherwise it would draw in the system message font of whatever Windows language is installed.
        Assert.Contains("SetResourceReference(System.Windows.Documents.TextElement.FontFamilyProperty, \"DV.FontFamily\")",
            App("Views", "DashboardWindow.xaml.cs"));
    }

    [Fact]
    public void LanguagePickers_ListTheTenLanguagesByTheirOwnNames()
    {
        var loc = App("Services", "Loc.cs");
        foreach (var (code, name) in new[]
                 {
                     ("TraditionalChinese", "繁體中文"), ("SimplifiedChinese", "简体中文"), ("English", "English"), ("Japanese", "日本語"), ("Korean", "한국어"),
                     ("German", "Deutsch"), ("Russian", "Русский"), ("Spanish", "Español"), ("BrazilianPortuguese", "Português (Brasil)"), ("French", "Français"),
                 })
            Assert.Contains($"new LanguageOption(CoreText.{code}, \"{name}\")", loc);
        Assert.Contains("public IReadOnlyList<LanguageOption> Languages => Loc.Languages;", App("ViewModels", "Dashboard", "HistorySettingsViewModels.cs"));
        Assert.Contains("ItemsSource=\"{Binding Languages}\" DisplayMemberPath=\"Name\" SelectedValuePath=\"Code\" SelectedValue=\"{Binding Language}\"",
            App("Views", "Pages", "SettingsPage.xaml"));
        // The welcome wizard: a compact picker next to the step dots, on every step, switching at once.
        var wizard = App("Views", "OnboardingWizard.xaml");
        Assert.Contains("x:Name=\"LanguagePicker\" DockPanel.Dock=\"Right\" ItemsSource=\"{Binding Languages}\" DisplayMemberPath=\"Name\" SelectedValuePath=\"Code\"", wizard);
        Assert.Contains("SelectedValue=\"{Binding Language}\"", wizard);
        Assert.True(wizard.IndexOf("LanguagePicker", StringComparison.Ordinal) < wizard.IndexOf("x:Name=\"Dot1\"", StringComparison.Ordinal));
        var vm = App("ViewModels", "OnboardingViewModel.cs");
        var changed = DockAppAuditTests.MethodBody(vm, "partial void OnLanguageChanged(string value)");
        foreach (var step in new[] { "host.Settings.Language = value;", "Loc.Apply(value);", "host.SaveSettings();", "LoadDrives();", "Categorize.Load(skipAlreadyShelved: true);" })
            Assert.Contains(step, changed);
    }

    [Fact]
    public void PublishedExe_CarriesTheFrameworkTextsOfTheTenLanguages()
    {
        var csproj = App("DeskVault.App.csproj");
        Assert.Contains("<SatelliteResourceLanguages>en;zh-Hans;zh-Hant;ja;ko;de;ru;es;pt-BR;fr</SatelliteResourceLanguages>", csproj);
        // The target framework stays as it was.
        Assert.Contains("<TargetFramework>net8.0-windows</TargetFramework>", csproj);
    }
}
