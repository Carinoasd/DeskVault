using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DeskVault.Core.Tests;

/// <summary>
/// Static audits of the WPF project: every UI string key exists in all three language dictionaries,
/// the dictionaries stay in sync, and no placeholder code (TODO / NotImplementedException) ships.
/// </summary>
public class SourceAuditTests
{
    private static string RepoRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static string AppDir => Path.Combine(RepoRoot(), "src", "DeskVault.App");

    private static readonly string[] Languages = { "zh-TW", "zh-CN", "en" };

    private static Dictionary<string, string> LoadDictionary(string lang)
    {
        var file = Path.Combine(AppDir, "Strings", $"Strings.{lang}.xaml");
        var doc = XDocument.Load(file);
        XNamespace x = "http://schemas.microsoft.com/winfx/2006/xaml";
        return doc.Root!.Elements()
            .Where(e => e.Attribute(x + "Key") != null)
            .ToDictionary(e => e.Attribute(x + "Key")!.Value, e => e.Value);
    }

    private static IEnumerable<string> SourceFiles(string pattern) =>
        Directory.EnumerateFiles(AppDir, pattern, SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                        && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar));

    private static HashSet<string> UsedKeys()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var xamlRegex = new Regex(@"(?:DynamicResource|StaticResource)\s+(S\.[A-Za-z0-9_.]+)");
        var csRegex = new Regex(@"""(S\.[A-Z][A-Za-z0-9_]*(?:\.[A-Za-z0-9_]+)+)""");
        foreach (var f in SourceFiles("*.xaml").Where(f => !f.Contains(Path.DirectorySeparatorChar + "Strings" + Path.DirectorySeparatorChar)))
            foreach (Match m in xamlRegex.Matches(File.ReadAllText(f))) keys.Add(m.Groups[1].Value);
        foreach (var f in SourceFiles("*.cs"))
            foreach (Match m in csRegex.Matches(File.ReadAllText(f))) keys.Add(m.Groups[1].Value);
        return keys;
    }

    [Fact]
    public void AllLanguageDictionaries_HaveIdenticalKeys()
    {
        var tw = LoadDictionary("zh-TW").Keys.ToHashSet();
        Assert.NotEmpty(tw);
        foreach (var lang in Languages.Skip(1))
        {
            var other = LoadDictionary(lang).Keys.ToHashSet();
            Assert.True(tw.SetEquals(other),
                $"{lang} differs. Missing: {string.Join(", ", tw.Except(other))}; Extra: {string.Join(", ", other.Except(tw))}");
        }
    }

    [Fact]
    public void EveryUsedKey_ExistsInEveryLanguage()
    {
        var used = UsedKeys();
        Assert.NotEmpty(used);
        foreach (var lang in Languages)
        {
            var dict = LoadDictionary(lang);
            var missing = used.Where(k => !dict.ContainsKey(k)).OrderBy(k => k).ToList();
            Assert.True(missing.Count == 0, $"{lang} is missing: {string.Join(", ", missing)}");
        }
    }

    /// <summary>Keys composed at runtime from enum names ("S.Rule.Field." + field, ...).</summary>
    [Fact]
    public void DynamicKeyFamilies_AreComplete()
    {
        var expected = new List<string>();
        expected.AddRange(Enum.GetNames<Models.ConditionField>().Select(n => "S.Rule.Field." + n));
        expected.AddRange(Enum.GetNames<Models.RuleActionType>().Select(n => "S.Rule.Action." + n));
        expected.AddRange(Enum.GetNames<Models.HistoryOp>().Select(n => "S.Hist.Op." + n));
        expected.AddRange(Enum.GetNames<Models.HistoryEntryStatus>().Select(n => "S.Hist.Status." + n));
        expected.AddRange(Enum.GetNames<Models.HistorySource>().Select(n => "S.Hist.Source." + n));
        expected.AddRange(new[] { "size", "partial", "full", "scan" }.Select(s => "S.Clean.Stage." + s));
        expected.AddRange(Enum.GetNames<Search.SearchSourceKind>().Select(n => "S.Search.Source." + n));
        foreach (var lang in Languages)
        {
            var dict = LoadDictionary(lang);
            var missing = expected.Where(k => !dict.ContainsKey(k)).ToList();
            Assert.True(missing.Count == 0, $"{lang} is missing: {string.Join(", ", missing)}");
        }
    }

    [Fact]
    public void NoEmptyTranslations_AndFormatPlaceholdersMatch()
    {
        var tw = LoadDictionary("zh-TW");
        var placeholder = new Regex(@"\{\d+\}");
        foreach (var lang in Languages)
        {
            var dict = LoadDictionary(lang);
            foreach (var (key, value) in dict)
            {
                Assert.False(string.IsNullOrWhiteSpace(value), $"{lang}:{key} is empty");
                var expected = placeholder.Matches(tw[key]).Select(m => m.Value).OrderBy(v => v);
                var actual = placeholder.Matches(value).Select(m => m.Value).OrderBy(v => v);
                Assert.True(expected.SequenceEqual(actual), $"{lang}:{key} placeholders differ");
            }
        }
    }

    [Fact]
    public void ChineseDictionaries_AreActuallyChinese()
    {
        foreach (var lang in new[] { "zh-TW", "zh-CN" })
        {
            var dict = LoadDictionary(lang);
            var untranslated = dict.Where(kv => !kv.Value.Any(c => c >= 0x4E00 && c <= 0x9FFF)
                                                 && kv.Value.Any(char.IsLetter)
                                                 && !AllowedLatin.Contains(kv.Key))
                .Select(kv => kv.Key).ToList();
            Assert.True(untranslated.Count == 0, $"{lang} has untranslated entries: {string.Join(", ", untranslated)}");
        }
    }

    /// <summary>Keys whose Chinese text is legitimately Latin only (product names, key names).</summary>
    private static readonly HashSet<string> AllowedLatin = new(StringComparer.Ordinal)
    {
        "S.App.Name",
    };

    [Fact]
    public void NoPlaceholderCode_InShippingProjects()
    {
        var src = Path.Combine(RepoRoot(), "src");
        var offenders = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(src, "*.xaml", SearchOption.AllDirectories))
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                        && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .Where(f =>
            {
                var text = File.ReadAllText(f);
                return Regex.IsMatch(text, @"\bTODO\b|\bFIXME\b|NotImplementedException|HACK:");
            })
            .ToList();
        Assert.True(offenders.Count == 0, "Placeholder code found in: " + string.Join(", ", offenders));
    }

    /// <summary>
    /// Dark-mode regression guard: without a backdrop, WPF-UI's translucent surfaces showed a stale light window
    /// background (white panes with white text). Both themes must use opaque colours (#RRGGBB, no alpha), and every
    /// Fluent window must be re-themed live.
    /// </summary>
    [Fact]
    public void ThemeService_UsesOpaqueSurfaces_AndEveryFluentWindowFollowsTheTheme()
    {
        var theme = File.ReadAllText(Path.Combine(AppDir, "Services", "ThemeService.cs"));
        foreach (var key in new[]
                 {
                     "ApplicationBackgroundBrush", "SolidBackgroundFillColorBaseBrush", "NavigationViewContentBackground", "LayerFillColorDefaultBrush",
                     "CardBackgroundFillColorDefaultBrush", "CardBackgroundFillColorSecondaryBrush", "CardStrokeColorDefaultBrush",
                     "ControlFillColorDefaultBrush", "TextFillColorPrimaryBrush", "TextFillColorSecondaryBrush", "DV.WindowBackground", "DV.NavBackground",
                 })
            Assert.Matches(new Regex(@"Set\(""" + Regex.Escape(key) + @""", ""#[0-9A-F]{6}"", ""#[0-9A-F]{6}""\)"), theme);
        var app = File.ReadAllText(Path.Combine(AppDir, "App.xaml.cs"));
        Assert.Contains("FluentWindowTheming.RegisterGlobally()", app);
        Assert.Contains("FluentWindowTheming.Attach(this, Nav)", File.ReadAllText(Path.Combine(AppDir, "Views", "DashboardWindow.xaml.cs")));
    }

    [Fact]
    public void NoWin11OnlyOrForbiddenApis()
    {
        var src = Path.Combine(RepoRoot(), "src");
        var forbidden = new Regex(@"WebView2|Windows\.UI\.Notifications|ToastNotificationManager|Microsoft\.UI\.Xaml|WindowBackdropType\.(Mica|Acrylic|Tabbed)|File\.Delete\(item|SetParent\(");
        var offenders = Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs") || f.EndsWith(".xaml") || f.EndsWith(".csproj"))
                        && !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                        && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .Where(f => forbidden.IsMatch(File.ReadAllText(f)))
            .ToList();
        Assert.True(offenders.Count == 0, "Forbidden API usage in: " + string.Join(", ", offenders));
    }
}
