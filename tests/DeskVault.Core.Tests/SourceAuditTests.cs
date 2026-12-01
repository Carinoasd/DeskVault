using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace DeskVault.Core.Tests;

/// <summary>
/// Static audits of the WPF project: every UI string key exists in all ten language dictionaries,
/// the dictionaries stay in sync, and no placeholder code (TODO / NotImplementedException) ships.
/// </summary>
public class SourceAuditTests
{
    private static string RepoRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static string AppDir => Path.Combine(RepoRoot(), "src", "DeskVault.App");

    private static readonly string[] Languages = { "zh-TW", "zh-CN", "en", "ja", "ko", "de", "ru", "es", "pt-BR", "fr" };

    private static readonly Lazy<IReadOnlyList<Theming.AccentPalette>> Palettes = new(() =>
        new[] { Theming.AccentPalette.Classic }.Concat(ThemingTests.TortureColours().Select(Theming.AccentPalette.Derive)).ToList());

    /// <summary>The classic palette and one derived from every colour of the wheel and the extreme colours (1.3 accents).</summary>
    internal static IReadOnlyList<Theming.AccentPalette> AccentPalettes() => Palettes.Value;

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

    /// <summary>Keys whose Chinese text is legitimately Latin only (product names, key names, unit symbols).</summary>
    private static readonly HashSet<string> AllowedLatin = new(StringComparer.Ordinal)
    {
        "S.App.Name",
        "S.RuleTest.UnitMB",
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
                     "TextOnAccentFillColorPrimaryBrush", "TextOnAccentFillColorSecondaryBrush",
                     "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed",
                 })
            Assert.Matches(new Regex(@"Set\(""" + Regex.Escape(key) + @""", ""#[0-9A-F]{6}"", ""#[0-9A-F]{6}""\)"), theme);
        // 1.3: the accent fills come from the accent palette (opaque in both themes), applied on every theme change.
        Assert.Contains("foreach (var (key, (light, darkColor)) in accent.ThemeResources) Set(key, light, darkColor);", theme);
        foreach (var key in new[] { "AccentFillColorDefaultBrush", "AccentFillColorSecondaryBrush", "AccentFillColorTertiaryBrush",
                     "AccentButtonBackground", "AccentButtonBackgroundPointerOver", "AccentButtonBackgroundPressed" })
        {
            Assert.DoesNotContain($"Set(\"{key}\"", theme);
            foreach (var palette in AccentPalettes())
            {
                Assert.Matches(@"^#[0-9A-F]{6}$", palette.ThemeResources[key].Light);
                Assert.Matches(@"^#[0-9A-F]{6}$", palette.ThemeResources[key].Dark);
            }
        }

        // Text on the accent buttons must be readable on every accent shade (WCAG AA, 4.5:1) in both themes, for the
        // classic blue and for every colour of the wheel.
        static double Luminance(string hex)
        {
            double Channel(int i)
            {
                var c = Convert.ToInt32(hex.Substring(1 + i * 2, 2), 16) / 255.0;
                return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Channel(0) + 0.7152 * Channel(1) + 0.0722 * Channel(2);
        }
        (string Light, string Dark) Colors(string key)
        {
            var m = Regex.Match(theme, @"Set\(""" + Regex.Escape(key) + @""", ""(#[0-9A-F]{6})"", ""(#[0-9A-F]{6})""\)");
            return (m.Groups[1].Value, m.Groups[2].Value);
        }
        foreach (var foreground in new[] { "AccentButtonForeground", "AccentButtonForegroundPointerOver", "AccentButtonForegroundPressed" })
        {
            var text = Colors(foreground);
            foreach (var palette in AccentPalettes())
                foreach (var background in new[] { "AccentButtonBackground", "AccentButtonBackgroundPointerOver", "AccentButtonBackgroundPressed", "AccentFillColorDefaultBrush" })
                {
                    var bg = palette.ThemeResources[background];
                    foreach (var (fg, back) in new[] { (text.Light, bg.Light), (text.Dark, bg.Dark) })
                    {
                        var ratio = (Luminance(fg) + 0.05) / (Luminance(back) + 0.05);
                        Assert.True(ratio >= 4.5, $"{palette.BaseHex} {background}: {fg} on {back} is only {ratio:0.00}:1");
                    }
                }
        }
        var app = File.ReadAllText(Path.Combine(AppDir, "App.xaml.cs"));
        Assert.Contains("FluentWindowTheming.RegisterGlobally()", app);
        Assert.Contains("FluentWindowTheming.Attach(this, Nav)", File.ReadAllText(Path.Combine(AppDir, "Views", "DashboardWindow.xaml.cs")));
    }

    /// <summary>
    /// Segoe MDL2 icon glyphs live in the Unicode private-use area. Written as raw characters they are invisible in
    /// editors and tools and were once lost as empty strings (the box's roll-up arrow and every menu icon vanished).
    /// The App project must spell them as ASCII escapes (backslash-u in C#, &amp;#x…; in XAML) and never pass an
    /// empty glyph to a menu item, an icon button or <c>MenuBuilder.Glyph</c>.
    /// </summary>
    [Fact]
    public void IconGlyphs_AreAsciiEscapes_AndNeverEmpty()
    {
        const string empty = "\"\"";
        var privateUse = new Regex("[" + (char)0xE000 + "-" + (char)0xF8FF + "]");
        var emptyGlyphInCode = new Regex(@"\.(?:Item|Sub)\(\s*[^,()]+,\s*" + empty + @"|Glyph\(\s*" + empty + @"\s*\)|\.Content\s*=\s*[^;]*" + empty);
        var emptyContentInXaml = new Regex("Content=" + empty);
        var offenders = new List<string>();
        foreach (var file in SourceFiles("*.cs").Concat(SourceFiles("*.xaml")))
        {
            var isCode = file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase);
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                if (privateUse.IsMatch(line)) offenders.Add($"{Path.GetFileName(file)}:{i + 1} raw private-use glyph");
                if (isCode ? emptyGlyphInCode.IsMatch(line) : emptyContentInXaml.IsMatch(line))
                    offenders.Add($"{Path.GetFileName(file)}:{i + 1} empty glyph");
            }
        }
        Assert.True(offenders.Count == 0, "Icon glyph problems: " + string.Join("; ", offenders));

        // The restored glyphs themselves: roll-up arrows and the shelf menus.
        var shelf = File.ReadAllText(Path.Combine(AppDir, "Views", "ShelfBoxWindow.xaml.cs"));
        var bs = "\\";
        Assert.Contains("CollapseButton.Content = collapsed ? \"" + bs + "uE70D\" : \"" + bs + "uE70E\";", shelf);
        Assert.True(Regex.Matches(shelf, @"\.(?:Item|Sub)\(""S\.[A-Za-z.]+"", ""\\u[0-9A-F]{4}""").Count >= 36,
            "The shelf box menus lost their icons again.");
    }

    /// <summary>The tray "Exit" and the capture runs go through the guarded exit; failures while exiting end the process.</summary>
    [Fact]
    public void ExitApplication_IsGuarded()
    {
        var app = File.ReadAllText(Path.Combine(AppDir, "App.xaml.cs"));
        Assert.Contains("new ExitGuard(", app);
        Assert.Contains("_exitGuard?.ShutdownFailed(e.Exception)", app);
        Assert.Contains("terminate: () => Environment.Exit(0)", app);
        Assert.DoesNotContain("Current.Shutdown();\n    }", app.Replace("\r\n", "\n"));
    }

    /// <summary>
    /// 1.1 dark switches: WPF-UI's dark theme draws a black knob on its light accent. Every "on" state must use the
    /// same bright blue track as the primary buttons with a white knob, readable (WCAG AA, 4.5:1) in both themes.
    /// </summary>
    /// <summary>
    /// The .deskvault association writes HKEY_CURRENT_USER\Software\Classes only (never HKLM), never in a sandboxed run,
    /// and a launch with a backup file only reaches the restore confirmation. The pipe that hands a file to the running
    /// instance is per user, registered with the exit guard and disposed on exit.
    /// </summary>
    [Fact]
    public void BackupAssociation_IsPerUser_SandboxSafe_AndConfirmed()
    {
        var registry = File.ReadAllText(Path.Combine(RepoRoot(), "src", "DeskVault.Win32", "BackupFileAssociationRegistry.cs"));
        Assert.DoesNotContain("LocalMachine", registry);
        Assert.DoesNotContain("ClassesRoot", registry);
        Assert.Contains("Registry.CurrentUser.CreateSubKey(BackupFileAssociation.ClassesKey", registry);

        var commands = File.ReadAllText(Path.Combine(AppDir, "Services", "FullBackupCommands.cs"));
        var set = MethodBody(commands, "public static bool SetAssociation(bool enabled)");
        Assert.True(set.IndexOf("DataPaths.IsSandboxed", StringComparison.Ordinal) < set.IndexOf("BackupFileAssociationRegistry", StringComparison.Ordinal));
        Assert.Contains("DataPaths.IsSandboxed", MethodBody(commands, "public static void RefreshAssociation()"));
        // Explorer and the settings page share one path: full validation, then the danger confirmation.
        Assert.Contains("RestoreFileAsync(file, Loc.F(\"S.Backup.RestoreFileConfirm\"", commands);
        var check = MethodBody(commands, "private static async Task RestoreCheckedAsync(string file, string question)");
        Assert.True(check.IndexOf("FullBackup.OpenForRestore", StringComparison.Ordinal) < check.IndexOf("InputDialog.Confirm", StringComparison.Ordinal));
        Assert.True(check.IndexOf("InputDialog.Confirm", StringComparison.Ordinal) < check.IndexOf("repo.RestoreFrom", StringComparison.Ordinal));

        var pipe = File.ReadAllText(Path.Combine(AppDir, "Services", "OpenRequestListener.cs"));
        Assert.Contains("PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly", pipe);
        Assert.Contains("new NamedPipeClientStream(\".\", name, PipeDirection.Out, PipeOptions.CurrentUserOnly)", pipe);
        Assert.Contains("ExitResources.Shared.Register(", pipe);
        Assert.Contains("BackupFileAssociation.BackupArgument(new[] { text })", pipe);
        var app = File.ReadAllText(Path.Combine(AppDir, "App.xaml.cs"));
        Assert.Contains("_openRequests?.Dispose();", MethodBody(app, "private void CleanUp()"));
    }

    /// <summary>
    /// Dashboard scrolling: WPF-UI's NavigationView already wraps every page in its DynamicScrollViewer, so a page that
    /// adds its own ScrollViewer gets an endless height, never scrolls and swallows the mouse wheel. No page may wrap
    /// its content in a scroll viewer (or opt out of the navigation view's one); any scrolling element inside a page
    /// needs a height limit. The dashboard passes the wheel on from scroll viewers that cannot move and opens every
    /// page at its top. In boxes and the drop shelf only the tab strip turns the wheel into a tab switch.
    /// </summary>
    [Fact]
    public void DashboardPages_ScrollInOneContainer_AndTheWheelIsNeverSwallowed()
    {
        string[] scrolling = { "ScrollViewer", "DynamicScrollViewer", "ListBox", "ListView", "DataGrid", "TreeView" };
        var pages = Directory.EnumerateFiles(Path.Combine(AppDir, "Views", "Pages"), "*.xaml").ToList();
        Assert.Equal(9, pages.Count);
        foreach (var page in pages)
        {
            var root = XDocument.Load(page).Root!;
            var name = Path.GetFileName(page);
            Assert.Equal("Page", root.Name.LocalName);
            var content = root.Elements().FirstOrDefault(e => !e.Name.LocalName.Contains('.'));
            Assert.True(content != null && !scrolling.Contains(content.Name.LocalName), $"{name}: the page content is wrapped in a {content?.Name.LocalName}");
            Assert.DoesNotContain(root.Attributes(), a => a.Name.LocalName == "ScrollViewer.CanContentScroll");
            foreach (var element in root.Descendants().Where(e => scrolling.Contains(e.Name.LocalName)))
                Assert.True(element.Attribute("Height") != null || element.Attribute("MaxHeight") != null,
                    $"{name}: a {element.Name.LocalName} without a height limit would swallow the wheel");
        }

        var dashboard = File.ReadAllText(Path.Combine(AppDir, "Views", "DashboardWindow.xaml.cs"));
        Assert.Contains("Controls.WheelRouting.Attach(this);", dashboard);
        Assert.Contains("Nav.Navigated += (_, _) => ContentScrollViewer()?.ScrollToTop();", dashboard);
        var routing = File.ReadAllText(Path.Combine(AppDir, "Controls", "WheelRouting.cs"));
        Assert.Contains("if (!CanScroll(viewer, e.Delta)) continue;", routing);

        foreach (var window in new[] { "ShelfBoxWindow.xaml", "DropShelfWindow.xaml" })
        {
            var xaml = XDocument.Load(Path.Combine(AppDir, "Views", window));
            var wheel = xaml.Descendants().Where(e => e.Attribute("PreviewMouseWheel") != null || e.Attribute("MouseWheel") != null).ToList();
            var strip = Assert.Single(wheel);
            Assert.Equal("TabStrip", strip.Attribute(XName.Get("Name", "http://schemas.microsoft.com/winfx/2006/xaml"))?.Value);
            Assert.Equal("OnTabStripWheel", strip.Attribute("PreviewMouseWheel")?.Value);
            // The lists scroll in their own scroll viewers, which nothing above them intercepts.
            Assert.DoesNotContain(xaml.Descendants().Where(e => e.Name.LocalName == "ScrollViewer"),
                e => e.Ancestors().Any(a => a.Attribute("PreviewMouseWheel") != null));
        }
    }

    /// <summary>
    /// The app's multi-row writes run in one SQLite transaction each (TransactionTests count the commits of the
    /// repository and engine paths): a desktop intake burst, a note with its edited to-do items, rule priorities,
    /// fitted and snapshot geometry, new boxes and tabs, the Recycle Bin / This PC tile and a settings import.
    /// </summary>
    [Fact]
    public void MultiRowWrites_InTheApp_AreOneTransaction()
    {
        string Read(params string[] parts) => File.ReadAllText(Path.Combine(new[] { AppDir }.Concat(parts).ToArray()));
        Assert.Contains("AppHost.Current.Repository.RunInTransaction(() => ProcessCore(created, deleted, renamed))", Read("Services", "DesktopIntakeService.cs"));
        Assert.Contains("repo.RunInTransaction(", MethodBody(Read("ViewModels", "NoteViewModels.cs"), "public void Flush()"));
        Assert.Contains("repo.RunInTransaction(", MethodBody(Read("ViewModels", "Dashboard", "TidyPageViewModel.cs"), "private void Renumber(List<TidyRule> ordered)"));
        Assert.Contains("Repository.RunInTransaction(", MethodBody(Read("Services", "ShelfWindowManager.cs"), "private void FitPending("));
        Assert.Contains("Repository.RunInTransaction(", MethodBody(Read("Services", "DesktopServices.cs"), "public void Apply(LayoutSnapshot snapshot)"));
        var commands = Read("Services", "ShelfCommands.cs");
        foreach (var method in new[] { "public static ShelfBox CreateBox(", "public static void AddTab(", "public static void DeleteTab(",
                     "public static void ConvertToVirtual(", "public static void SetVirtualItem(" })
            Assert.Contains("Repo.RunInTransaction(", MethodBody(commands, method));
        Assert.Contains("ReplaceSettings(backup.Settings, () => AppHost.Current.Repository.ReplaceRules(backup.Rules))",
            Read("ViewModels", "Dashboard", "HistorySettingsViewModels.cs"));
    }

    /// <summary>
    /// Dashboard pages are built anew every time the dashboard opens. Their view models subscribe to long-lived events
    /// (settings, theme, language, repository) only through EventSubscriptions and are disposable; the dashboard
    /// disposes every page when it closes (a running scan stops), and AppHost stops the quiet-mode timer on exit.
    /// </summary>
    [Fact]
    public void DashboardPages_ReleaseTheirLongLivedSubscriptions()
    {
        // "x.Changed += handler" outside EventSubscriptions ("_events.Add(h => x.Changed += h, ...)" is the allowed form).
        var direct = new Regex(@"\b(AppHost\.Current|ThemeService|Loc|CountdownEvents|Repository|NativeIcons|host|repo)(\.[A-Za-z]+)*\s*\+=(?!\s*h\b)");
        var files = Directory.EnumerateFiles(Path.Combine(AppDir, "ViewModels", "Dashboard"), "*.cs").ToList();
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            var hits = direct.Matches(text).Select(m => m.Value.Trim()).ToList();
            Assert.True(hits.Count == 0, $"{Path.GetFileName(file)} subscribes directly: {string.Join(" | ", hits)}");
            if (text.Contains("_events.Add(", StringComparison.Ordinal))
            {
                Assert.Contains("IDisposable", text);
                Assert.Contains("_events.Dispose()", text);
            }
        }
        var cleaners = File.ReadAllText(Path.Combine(AppDir, "ViewModels", "Dashboard", "CleanerViewModels.cs"));
        Assert.Contains("public void Dispose() => _cts?.Cancel();", cleaners);

        var window = File.ReadAllText(Path.Combine(AppDir, "Views", "DashboardWindow.xaml.cs"));
        Assert.Contains("Closed += (_, _) => _pages.DisposeAll();", window);
        Assert.Contains("DataContext: IDisposable vm }) vm.Dispose();", window);
        var host = File.ReadAllText(Path.Combine(AppDir, "Services", "AppHost.cs"));
        Assert.Contains("Quiet?.Dispose();", host);
        // The resource check that cycles every window only runs in a sandbox.
        var app = File.ReadAllText(Path.Combine(AppDir, "App.xaml.cs"));
        Assert.Contains("if (DataPaths.IsSandboxed && int.TryParse(ArgValue(e.Args, \"--leakcheck\")", app);
    }

    /// <summary>
    /// WCAG AA: every text colour of the dashboard palette and the floating pop-ups reaches 4.5:1 on the surfaces it is
    /// drawn on, in the light and the dark theme. The pop-up background is about 96 % opaque, so it is checked over a
    /// white and a black desktop; white text on the accent (drag-all handle, count badge) and on the note badge too.
    /// </summary>
    [Fact]
    public void ThemeTextColours_MeetWcagAA_InBothThemes()
    {
        var theme = File.ReadAllText(Path.Combine(AppDir, "Services", "ThemeService.cs"));
        var literal = Regex.Matches(theme, @"Set\(""([\w.]+)"", ""(#[0-9A-F]{6}(?:[0-9A-F]{2})?)"", ""(#[0-9A-F]{6}(?:[0-9A-F]{2})?)""\)")
            .ToDictionary(m => m.Groups[1].Value, m => new[] { m.Groups[2].Value, m.Groups[3].Value });
        // 1.3: the accent keys come from the accent palette; the surfaces stay literal. Every pairing is checked with the
        // classic palette and with one derived from every colour of the wheel and the extreme colours.
        foreach (var accent in AccentPalettes())
        {
            var palette = new Dictionary<string, string[]>(literal);
            foreach (var (key, (light, dark)) in accent.ThemeResources)
            {
                Assert.False(literal.ContainsKey(key), key + " is set both literally and from the accent palette");
                palette[key] = new[] { light, dark };
            }
            CheckThemeTextColours(palette, accent.BaseHex, alsoNoteBadge: accent.IsClassic);
        }
    }

    private static void CheckThemeTextColours(Dictionary<string, string[]> palette, string accentHex, bool alsoNoteBadge)
    {
        var failures = new List<string>();

        static (double A, double R, double G, double B) Parse(string hex)
        {
            var argb = hex.Length == 9 ? hex[1..] : "FF" + hex[1..];
            double Byte(int i) => Convert.ToInt32(argb.Substring(i * 2, 2), 16) / 255.0;
            return (Byte(0), Byte(1), Byte(2), Byte(3));
        }
        static double Luminance((double R, double G, double B) c)
        {
            static double Channel(double v) => v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
        }
        static (double R, double G, double B) Over(string hex, double backdrop)
        {
            var c = Parse(hex);
            return (c.R * c.A + backdrop * (1 - c.A), c.G * c.A + backdrop * (1 - c.A), c.B * c.A + backdrop * (1 - c.A));
        }
        void Check(string text, string surface, string what)
        {
            Assert.Equal(1.0, Parse(text).A);
            foreach (var backdrop in new[] { 0.0, 1.0 })
            {
                var (l1, l2) = (Luminance(Over(text, 0)), Luminance(Over(surface, backdrop)));
                var ratio = (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
                if (ratio < 4.5) failures.Add($"accent {accentHex}, {what}: {text} on {surface} = {ratio:0.00}:1");
            }
        }
        void Pair(string text, string surface)
        {
            Assert.True(palette.ContainsKey(surface), surface + " is not in the palette");
            for (var t = 0; t < 2; t++)
            {
                var textHex = text.StartsWith('#') ? text : palette[text][t];
                Check(textHex, palette[surface][t], $"{(t == 0 ? "light" : "dark")} {text} / {surface}");
            }
        }

        foreach (var surface in new[] { "DV.CardBackground", "DV.WindowBackground", "DV.CardHover" })
            foreach (var text in new[] { "DV.TextPrimary", "DV.TextSecondary", "DV.TextTertiary", "DV.Accent", "DV.Danger", "DV.Warning", "DV.Success" })
                Pair(text, surface);
        Pair("DV.TextPrimary", "DV.NavSelected");
        Pair("DV.TextPrimary", "DV.NavHover");
        Pair("DV.TextPrimary", "DV.PreviewBackground");
        Pair("DV.TextSecondary", "DV.PreviewBackground");
        Pair("DV.Accent", "DV.AccentSoft");
        Pair("DV.OnAccent", "DV.Accent");
        foreach (var text in new[] { "Popup.Text", "Popup.SubText" })
        {
            Pair(text, "Popup.Background");
            Pair(text, "Popup.Input");
        }
        Pair("#FFFFFF", "Popup.Accent");

        if (alsoNoteBadge)
        {
            var note = File.ReadAllText(Path.Combine(AppDir, "Views", "StickyNoteWindow.xaml"));
            var badge = Regex.Match(note, @"Background=""(#[0-9A-F]{8})""\s+Visibility=""\{Binding AttentionCount");
            Assert.True(badge.Success, "the attention badge colour is not found");
            Check("#FFFFFF", badge.Groups[1].Value, "note attention badge");
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    /// <summary>
    /// Switches and check boxes: a white knob and a white tick on the primary button's accent fill in every state and
    /// both themes (WCAG AA), for the classic blue (#005FB8 / #1B75D0 as in 1.2) and every derived accent.
    /// </summary>
    [Fact]
    public void ToggleSwitches_UseTheBrightBlueTrack_AndAWhiteKnob_WithEnoughContrast()
    {
        var theme = File.ReadAllText(Path.Combine(AppDir, "Services", "ThemeService.cs"));
        var found = new Dictionary<string, (string Light, string Dark)>(StringComparer.Ordinal);
        (string Light, string Dark) Literal(string key)
        {
            if (found.TryGetValue(key, out var known)) return known;
            var m = Regex.Match(theme, @"Set\(""" + Regex.Escape(key) + @""", ""(#[0-9A-F]{6})"", ""(#[0-9A-F]{6})""\)");
            Assert.True(m.Success, key + " is not set to opaque #RRGGBB colours in both themes");
            return found[key] = (m.Groups[1].Value, m.Groups[2].Value);
        }
        Assert.Equal(("#005FB8", "#1B75D0"), Theming.AccentPalette.Classic.ThemeResources["ToggleSwitchFillOn"]);
        foreach (var accent in AccentPalettes())
            CheckSwitches(accent.ThemeResources, Literal);
    }

    private static void CheckSwitches(IReadOnlyDictionary<string, (string Light, string Dark)> accent, Func<string, (string Light, string Dark)> literal)
    {
        (string Light, string Dark) Colors(string key) => accent.TryGetValue(key, out var c) ? c : literal(key);
        static double Luminance(string hex)
        {
            double Channel(int i)
            {
                var c = Convert.ToInt32(hex.Substring(1 + i * 2, 2), 16) / 255.0;
                return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Channel(0) + 0.7152 * Channel(1) + 0.0722 * Channel(2);
        }
        static double Ratio(string a, string b)
        {
            var (l1, l2) = (Luminance(a), Luminance(b));
            return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
        }
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
        {
            var fill = Colors("ToggleSwitchFillOn" + state);
            var knob = Colors("ToggleSwitchKnobFillOn" + state);
            Assert.Equal(("#FFFFFF", "#FFFFFF"), knob);
            Assert.Equal(fill, Colors("ToggleSwitchStrokeOn" + state));
            Assert.True(Ratio(knob.Light, fill.Light) >= 4.5, $"light {state}: {Ratio(knob.Light, fill.Light):0.00}:1");
            Assert.True(Ratio(knob.Dark, fill.Dark) >= 4.5, $"dark {state}: {Ratio(knob.Dark, fill.Dark):0.00}:1");
        }
        // The switches share the primary button's blue.
        Assert.Equal(Colors("AccentButtonBackground"), Colors("ToggleSwitchFillOn"));
        // Check boxes: the same blue with a white tick.
        var tick = Colors("CheckBoxCheckGlyphForeground");
        Assert.Equal(("#FFFFFF", "#FFFFFF"), tick);
        foreach (var state in new[] { "", "PointerOver", "Pressed" })
        {
            var fill = Colors("CheckBoxCheckBackgroundFillChecked" + state);
            Assert.Equal(fill, Colors("ToggleSwitchFillOn" + state));
            Assert.True(Ratio(tick.Dark, fill.Dark) >= 4.5 && Ratio(tick.Light, fill.Light) >= 4.5, "check box " + state);
        }
    }

    /// <summary>
    /// Licensing: GPL-3.0 LICENSE with the copyright line, a THIRD-PARTY-NOTICES.txt that names every bundled package
    /// (checked against the PackageReferences, so a new dependency cannot ship unlisted), both embedded in the exe,
    /// and the sponsor QR code shipped byte-identical in the app and the README.
    /// </summary>
    [Fact]
    public void Licenses_AndThirdPartyNotices_AreComplete()
    {
        var root = RepoRoot();
        var license = File.ReadAllText(Path.Combine(root, "LICENSE"));
        Assert.Contains("Copyright (c) 2026 Carinoasd", license);
        Assert.Contains("GNU GENERAL PUBLIC LICENSE", license);
        Assert.Contains("Version 3, 29 June 2007", license);
        Assert.Contains("END OF TERMS AND CONDITIONS", license);

        var notices = File.ReadAllText(Path.Combine(root, "THIRD-PARTY-NOTICES.txt"));
        var packageRef = new Regex(@"<PackageReference\s+Include=""([^""]+)""");
        var shipped = ShippingFiles("*.csproj").SelectMany(f => packageRef.Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value)).Distinct().ToList();
        Assert.NotEmpty(shipped);
        var noticeNames = new Dictionary<string, string> { ["WPF-UI"] = "WPF-UI", ["CommunityToolkit.Mvvm"] = "CommunityToolkit.Mvvm",
            ["Microsoft.Data.Sqlite"] = "Microsoft.Data.Sqlite", ["TinyPinyin"] = "TinyPinyin" };
        foreach (var package in shipped)
            Assert.True(notices.Contains(noticeNames.GetValueOrDefault(package, package), StringComparison.Ordinal), $"{package} is missing from THIRD-PARTY-NOTICES.txt");
        foreach (var component in new[] { ".NET 8", "WPF", "SQLitePCLRaw", "SQLite", "Apache License", "MIT License", "Public Domain" })
            Assert.Contains(component, notices);

        var csproj = File.ReadAllText(Path.Combine(AppDir, "DeskVault.App.csproj"));
        Assert.Contains(@"<EmbeddedResource Include=""..\..\THIRD-PARTY-NOTICES.txt"" LogicalName=""DeskVault.THIRD-PARTY-NOTICES.txt"" />", csproj);
        Assert.Contains(@"<EmbeddedResource Include=""..\..\LICENSE"" LogicalName=""DeskVault.LICENSE.txt"" />", csproj);
        Assert.Contains(@"<Resource Include=""Assets\SponsorQr.jpg"" />", csproj);

        var appQr = File.ReadAllBytes(Path.Combine(AppDir, "Assets", "SponsorQr.jpg"));
        var docsQr = File.ReadAllBytes(Path.Combine(root, "docs", "sponsor-qr.jpg"));
        Assert.Equal(appQr, docsQr);
        Assert.Equal(new byte[] { 0xFF, 0xD8 }, appQr[..2]);
        Assert.Equal(new byte[] { 0xFF, 0xD9 }, appQr[^2..]);

        Assert.Contains("<Copyright>Copyright (c) 2026 Carinoasd</Copyright>", File.ReadAllText(Path.Combine(root, "Directory.Build.props")));
    }

    private static IEnumerable<string> ShippingFiles(string pattern) =>
        Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src"), pattern, SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                        && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar));

    /// <summary>
    /// 1.1 hooks and listeners: every file that installs one also removes it and registers it with ExitResources, and
    /// the app releases ExitResources on the normal exit and on the guarded (watchdog) exit.
    /// </summary>
    [Fact]
    public void NativeHooksAndListeners_AreReleasedOnEveryExitPath()
    {
        var pairs = new[]
        {
            ("SetWinEventHook(", "UnhookWinEvent("), ("SetWindowsHookEx(", "UnhookWindowsHookEx("), ("AddClipboardFormatListener(", "RemoveClipboardFormatListener("),
        };
        var installers = 0;
        foreach (var file in ShippingFiles("*.cs"))
        {
            var text = File.ReadAllText(file);
            foreach (var (install, remove) in pairs)
            {
                if (!text.Contains(install, StringComparison.Ordinal)) continue;
                installers++;
                Assert.True(text.Contains(remove, StringComparison.Ordinal), $"{Path.GetFileName(file)} installs {install} without {remove}");
                Assert.True(text.Contains("ExitResources.Shared.Register(", StringComparison.Ordinal), $"{Path.GetFileName(file)} does not register with ExitResources");
            }
        }
        Assert.Equal(4, installers);

        var app = File.ReadAllText(Path.Combine(AppDir, "App.xaml.cs")).Replace("\r\n", "\n");
        Assert.Contains("ExitResources.Shared.ReleaseAll()", app);
        foreach (var method in new[] { "private void CleanUp()", "private static void RestoreNativeIconsDirectly()" })
        {
            var start = app.IndexOf(method, StringComparison.Ordinal);
            Assert.True(start >= 0, method + " is missing");
            var end = app.IndexOf("\n    }\n", start, StringComparison.Ordinal);
            Assert.Contains("ReleaseNativeResources();", app[start..end]);
        }
    }

    /// <summary>
    /// No injection into Explorer or any other process: only low-level / out-of-context hooks, no remote-memory or
    /// remote-thread APIs, no list-view messages to the desktop.
    /// </summary>
    [Fact]
    public void NoInjection_OnlyLowLevelAndOutOfContextHooks()
    {
        var forbidden = new Regex(@"CreateRemoteThread|WriteProcessMemory|ReadProcessMemory|VirtualAllocEx|NtCreateThreadEx|QueueUserAPC|\bLVM_[A-Z]+|SetWindowsHookEx\(\s*WH_(?!MOUSE_LL|KEYBOARD_LL)");
        var hookCall = new Regex(@"SetWindowsHookEx\(\s*([A-Z_]+)");
        // Calls only: a name inside a string (log message) is not a call.
        var winEventCall = new Regex(@"(?<![""\w])SetWinEventHook\(\s*EVENT_[^;""]*;");
        foreach (var file in ShippingFiles("*.cs"))
        {
            var text = File.ReadAllText(file);
            Assert.False(forbidden.IsMatch(text), $"{Path.GetFileName(file)} uses an injection-style API");
            foreach (Match m in hookCall.Matches(text))
                Assert.True(m.Groups[1].Value is "WH_MOUSE_LL" or "WH_KEYBOARD_LL", $"{Path.GetFileName(file)}: {m.Value} would inject a DLL");
            foreach (Match m in winEventCall.Matches(text))
            {
                Assert.Contains("WINEVENT_OUTOFCONTEXT", m.Value);
                Assert.Contains("WINEVENT_SKIPOWNPROCESS", m.Value);
            }
        }
    }

    /// <summary>The clipboard reader decides on privacy from the format names before it reads any content.</summary>
    [Fact]
    public void ClipboardReader_ChecksPrivacyBeforeReadingData()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot(), "src", "DeskVault.Win32", "ClipboardMonitor.cs"));
        var check = text.IndexOf("ClipboardPolicy.Check(names", StringComparison.Ordinal);
        Assert.True(check > 0);
        Assert.True(check < text.IndexOf("ReadBytes(CF_UNICODETEXT", StringComparison.Ordinal));
        Assert.True(check < text.IndexOf("ReadBytes(format, MaxDibBytes", StringComparison.Ordinal));
        Assert.Contains("if (skip != ClipSkipReason.None) return", text);
    }

    /// <summary>Text of the method whose declaration contains <paramref name="signature"/> (up to its closing brace).</summary>
    private static string MethodBody(string text, string signature)
    {
        text = text.Replace("\r\n", "\n");
        var start = text.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature + " is missing");
        var end = text.IndexOf("\n    }\n", start, StringComparison.Ordinal);
        return text[start..end];
    }

    /// <summary>
    /// Shelf smoothness: plain tiles are a single image (no grey converter or opacity mask per tile), drag hovers reuse
    /// measured tile bounds and wait out the false DragLeave between child elements, the drag ghost is one reused
    /// window without a blur effect, and moving or resizing a box does no monitor or window query per mouse move.
    /// </summary>
    [Fact]
    public void ShelfBoxes_StaySmooth_WhileDrawingDraggingAndMoving()
    {
        var views = Path.Combine(AppDir, "Views");
        var xaml = File.ReadAllText(Path.Combine(views, "ShelfBoxWindow.xaml"));
        Assert.DoesNotContain("Grayscale", xaml);
        Assert.DoesNotContain("OpacityMask", xaml);
        Assert.Equal(2, Regex.Matches(xaml, @"<Image x:Name=""IconImage"" Source=""\{Binding DisplayIcon\}""").Count);

        var box = File.ReadAllText(Path.Combine(views, "ShelfBoxWindow.xaml.cs"));
        var dragOver = MethodBody(box, "private void OnBoxDragOver(");
        Assert.DoesNotContain("TileRects()", dragOver);
        Assert.DoesNotContain("TileRects()", MethodBody(box, "private DropPlan Evaluate("));
        Assert.DoesNotContain("TileRects()", MethodBody(box, "private void ShowDropFeedback("));
        Assert.Contains("_dragLeaveTimer.Start()", MethodBody(box, "private void OnBoxDragLeave("));
        Assert.Contains("DragGhostWindow.Present(", box);

        var ghost = File.ReadAllText(Path.Combine(AppDir, "Controls", "DragGhostWindow.cs"));
        Assert.DoesNotContain("DropShadowEffect", ghost);
        Assert.Contains("private DragGhostWindow()", ghost);
        Assert.Contains("if (cursor == _lastCursor) return;", ghost);

        var glass = File.ReadAllText(Path.Combine(AppDir, "Controls", "DesktopGlassWindow.cs"));
        var move = MethodBody(glass, "protected override void OnMouseMove(");
        // VisibleBounds() asks for the DPI scale (a monitor query) when the box is rolled up.
        foreach (var call in new[] { "MonitorFromPhysicalPoint", "WorkAreaAt(", "ScaleAt(", "OtherBounds", "GetWindowBounds", "GetMonitors", "VisibleBounds(" })
            Assert.DoesNotContain(call, move);
        // Dragging and resizing: pixel for pixel through MoveGesture / ResizeGesture (magnet only, no live grid), a
        // position-only MoveWindow for moves, and the grid applied once on release or when the capture is lost.
        Assert.Contains("if (_move?.MoveTo((cx, cy)) is not { } p) return;", move);
        Assert.Contains("DesktopLayerHelper.MoveWindow(_hwnd, p.X, p.Y);", move);
        Assert.Contains("if (_resize?.ResizeTo((cx, cy)) is not { } bounds) return;", move);
        Assert.DoesNotContain("SnapMove(", move);
        Assert.DoesNotContain("SnapEdges(", move);
        Assert.Contains("SettleGesture();", MethodBody(glass, "protected override void OnMouseLeftButtonUp("));
        Assert.Contains("SettleGesture();", MethodBody(glass, "protected override void OnLostMouseCapture("));
        Assert.Contains("move?.Release(GridSnap)", MethodBody(glass, "private void SettleMove()"));
        Assert.Contains("resize?.Release(GridSnap)", MethodBody(glass, "private void SettleResize()"));

        var layer = File.ReadAllText(Path.Combine(RepoRoot(), "src", "DeskVault.Win32", "DesktopLayerHelper.cs"));
        Assert.Contains("SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);", layer);
        var hook = MethodBody(layer, "public static bool HandleMessage(");
        Assert.Contains("DesktopZOrder.ShouldPinToBottom(pos.flags, pos.hwndInsertAfter)", hook);
        // A plain move keeps its SWP_NOZORDER: the window is never re-ordered on every pixel of a drag.
        Assert.DoesNotContain("~SWP_NOZORDER", hook);
    }

    /// <summary>
    /// Box interactions: marquee from the empty part of the list, arrow keys / F2 / Delete, the wheel over the tab
    /// strip, colour dots and the colour filter, new items only in folder views, the roll-up animation honouring the
    /// Windows animation setting, and the font size / corner radius applied live from the dashboard.
    /// </summary>
    [Fact]
    public void ShelfBoxes_OfferMarqueeKeyboardColoursAndShape()
    {
        var views = Path.Combine(AppDir, "Views");
        var xaml = File.ReadAllText(Path.Combine(views, "ShelfBoxWindow.xaml"));
        foreach (var hook in new[] { "PreviewMouseLeftButtonDown=\"OnContentMouseDown\"", "PreviewMouseWheel=\"OnTabStripWheel\"", "x:Name=\"Marquee\"",
                     "x:Name=\"ColorFilters\"", "Fill=\"{Binding ColorBrush}\"", "FontSize=\"{DynamicResource Glass.ItemFontSize}\"",
                     "CornerRadius=\"{DynamicResource Glass.CornerRadius}\"" })
            Assert.Contains(hook, xaml);
        var box = File.ReadAllText(Path.Combine(views, "ShelfBoxWindow.xaml.cs"));
        var keys = MethodBody(box, "protected override void OnPreviewKeyDown(");
        foreach (var key in new[] { "Key.F2", "Key.Delete", "Key.Left", "Key.Down", "Key.Enter", "Key.Space" }) Assert.Contains(key, keys);
        Assert.Contains("ShelfCommands.RemoveItems(stored)", MethodBody(box, "private void RemoveSelectedEntries("));
        Assert.Contains("ShelfCommands.RecycleEntries(files)", MethodBody(box, "private void RemoveSelectedEntries("));
        Assert.Contains("_vm.CurrentFolder is { } folder", MethodBody(box, "private MenuBuilder BuildBoxMenu("));

        var glass = File.ReadAllText(Path.Combine(AppDir, "Controls", "DesktopGlassWindow.cs"));
        Assert.Contains("SystemParameters.ClientAreaAnimation", MethodBody(glass, "private void AnimateRoll("));
        var page = File.ReadAllText(Path.Combine(views, "Pages", "ShelvesPage.xaml"));
        Assert.Contains("Value=\"{Binding BoxFontSize}\"", page);
        Assert.Contains("Value=\"{Binding BoxCornerRadius}\"", page);
        Assert.Contains("ThemeService.ApplyBoxShape(settings.BoxFontSize, settings.BoxCornerRadius);", File.ReadAllText(Path.Combine(AppDir, "App.xaml.cs")));
    }

    /// <summary>
    /// Quiet mode reaches every noisy part (edge strips, wallpaper double click, pop-up notifications) and can be
    /// switched from the tray and the settings page; the Alt+Q calculator never evaluates code; the rule test box,
    /// the statistics cards and the note colour / Markdown export / to-do dragging are wired where promised.
    /// </summary>
    [Fact]
    public void QuietMode_Calculator_RuleTest_Statistics_AndNotes_AreWired()
    {
        string Svc(string name) => File.ReadAllText(Path.Combine(AppDir, "Services", name));
        Assert.Contains("AppHost.Current.Quiet?.IsQuiet == true", MethodBody(Svc("ToastService.cs"), "public static void Show("));
        Assert.Contains("AppHost.Current.Quiet?.IsQuiet == true", MethodBody(Svc("DesktopBehaviorService.cs"), "private void OnDoubleClick("));
        Assert.Contains("t.Hide()", MethodBody(Svc("DropShelfService.cs"), "public void SetQuiet("));
        Assert.Contains("Quiet.Changed += (_, _) => DropShelf?.SetQuiet(Quiet.IsQuiet);", Svc("AppHost.cs"));
        Assert.Contains(".Sub(\"S.Quiet.Menu\"", Svc("TrayService.cs"));
        Assert.Contains("IsChecked=\"{Binding QuietOnFullScreen}\"", File.ReadAllText(Path.Combine(AppDir, "Views", "Pages", "SettingsPage.xaml")));

        var calc = File.ReadAllText(Path.Combine(RepoRoot(), "src", "DeskVault.Core", "Search", "Calculator.cs")) + Svc("QuickRows.cs");
        foreach (var forbidden in new[] { "CSharpScript", "Compute(", "CodeDom", "Assembly.Load", "Process.Start", "Expression.Lambda" })
            Assert.DoesNotContain(forbidden, calc);
        Assert.Contains("Calculator.Evaluate(expression)", Svc("QuickRows.cs"));

        var pages = Path.Combine(AppDir, "Views", "Pages");
        Assert.Contains("<ctl:RuleTestBox x:Name=\"RuleTest\" />", File.ReadAllText(Path.Combine(pages, "TidyPage.xaml")));
        Assert.Contains("<ctl:RuleTestBox x:Name=\"TestBox\" />", File.ReadAllText(Path.Combine(AppDir, "Views", "RuleEditorDialog.xaml")));
        Assert.Contains("<ctl:CleanupStatsCards", File.ReadAllText(Path.Combine(pages, "TidyPage.xaml")));
        Assert.Contains("<ctl:CleanupStatsCards", File.ReadAllText(Path.Combine(pages, "HistoryPage.xaml")));

        var note = File.ReadAllText(Path.Combine(AppDir, "Views", "StickyNoteWindow.xaml.cs"));
        Assert.Contains(".Sub(\"S.Note.Color\"", note);
        Assert.Contains("NoteCommands.ExportMarkdown(note)", note);
        Assert.Contains("_vm.SaveChecklistOrder()", note);
        Assert.Contains("PreviewMouseLeftButtonDown=\"OnTodoGripDown\"", File.ReadAllText(Path.Combine(AppDir, "Views", "StickyNoteWindow.xaml")));
    }

    /// <summary>
    /// The drop shelf floats above other programs: it uses the nearly opaque pop-up palette (94–96 %, following the
    /// dashboard theme, readable text), never the translucent desktop glass of the boxes.
    /// </summary>
    [Fact]
    public void DropShelf_UsesTheOpaquePopupPalette()
    {
        var theme = File.ReadAllText(Path.Combine(AppDir, "Services", "ThemeService.cs"));
        var m = Regex.Match(theme, @"Set\(""Popup\.Background"", ""#([0-9A-F]{2})([0-9A-F]{6})"", ""#([0-9A-F]{2})([0-9A-F]{6})""\)");
        Assert.True(m.Success);
        foreach (var alpha in new[] { m.Groups[1].Value, m.Groups[3].Value })
        {
            var opacity = Convert.ToInt32(alpha, 16) / 255.0;
            Assert.InRange(opacity, 0.94, 0.965);
        }
        static double Luminance(string rgb)
        {
            double Channel(int i)
            {
                var c = Convert.ToInt32(rgb.Substring(i * 2, 2), 16) / 255.0;
                return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Channel(0) + 0.7152 * Channel(1) + 0.0722 * Channel(2);
        }
        var text = Regex.Match(theme, @"Set\(""Popup\.Text"", ""#([0-9A-F]{6})"", ""#([0-9A-F]{6})""\)");
        Assert.True(text.Success);
        foreach (var (fg, bg) in new[] { (text.Groups[1].Value, m.Groups[2].Value), (text.Groups[2].Value, m.Groups[4].Value) })
        {
            var (hi, lo) = (Math.Max(Luminance(fg), Luminance(bg)), Math.Min(Luminance(fg), Luminance(bg)));
            Assert.True((hi + 0.05) / (lo + 0.05) >= 7, $"#{fg} on #{bg}");
        }

        var shelf = File.ReadAllText(Path.Combine(AppDir, "Views", "DropShelfWindow.xaml.cs"));
        Assert.Contains("ThemeService.ApplyPopupPalette(this);", shelf);
        Assert.Contains("ThemeService.ThemeChanged += OnThemeChanged;", shelf);
        Assert.Contains("DragMove();", MethodBody(shelf, "private void OnHeaderMouseDown("));
        var shelfXaml = File.ReadAllText(Path.Combine(AppDir, "Views", "DropShelfWindow.xaml"));
        Assert.Contains("MouseLeftButtonDown=\"OnHeaderMouseDown\"", shelfXaml);
        Assert.Contains("{DynamicResource S.Drop.EmptyHint}", shelfXaml);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NaturalRecycleBinInfo { public int CbSize; public long Size; public long Items; }

    /// <summary>SHQueryRecycleBin rejects a wrongly sized SHQUERYRBINFO; on 64-bit it is naturally aligned (24 bytes).</summary>
    [Fact]
    public void RecycleBinQuery_UsesTheNaturallyAlignedLayoutOn64Bit()
    {
        var text = File.ReadAllText(Path.Combine(RepoRoot(), "src", "DeskVault.Win32", "VirtualShellItems.cs")).Replace("\r\n", "\n");
        Assert.Contains("[StructLayout(LayoutKind.Sequential)]\n    private struct SHQUERYRBINFO64", text);
        Assert.Contains("if (Environment.Is64BitProcess)", text);
        if (Environment.Is64BitProcess) Assert.Equal(24, Marshal.SizeOf<NaturalRecycleBinInfo>());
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

    private static (string Light, string Dark) DangerColours(string theme, string key)
    {
        var m = Regex.Match(theme, @"Set\(""" + Regex.Escape(key) + @""", ""(#[0-9A-F]{6})"", ""(#[0-9A-F]{6})""\)");
        Assert.True(m.Success, key + " is not set to opaque #RRGGBB colours in both themes");
        return (m.Groups[1].Value, m.Groups[2].Value);
    }

    private static double DangerRatio(string a, string b)
    {
        static double Luminance(string hex)
        {
            double Channel(int i)
            {
                var c = Convert.ToInt32(hex.Substring(1 + i * 2, 2), 16) / 255.0;
                return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Channel(0) + 0.7152 * Channel(1) + 0.0722 * Channel(2);
        }
        var (l1, l2) = (Luminance(a), Luminance(b));
        return (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05);
    }

    /// <summary>
    /// Destructive buttons (empty the Recycle Bin, delete, recycle duplicates) are white on a deep red in every state
    /// and both themes (WCAG AA), never WPF-UI's Danger appearance with black text on bright red.
    /// </summary>
    [Fact]
    public void DangerButtons_AreWhiteOnDeepRed_InEveryStateAndTheme()
    {
        var theme = File.ReadAllText(Path.Combine(AppDir, "Services", "ThemeService.cs"));
        var text = DangerColours(theme, "DV.OnDanger");
        Assert.Equal(("#FFFFFF", "#FFFFFF"), text);
        Assert.Equal(("#C42B1C", "#C42B1C"), DangerColours(theme, "DV.DangerFill"));
        foreach (var key in new[] { "DV.DangerFill", "DV.DangerFillHover", "DV.DangerFillPressed" })
        {
            var fill = DangerColours(theme, key);
            Assert.True(DangerRatio(text.Light, fill.Light) >= 4.5, $"light {key}: {DangerRatio(text.Light, fill.Light):0.00}:1");
            Assert.True(DangerRatio(text.Dark, fill.Dark) >= 4.5, $"dark {key}: {DangerRatio(text.Dark, fill.Dark):0.00}:1");
        }

        // The style: red fill and border in each state, white text that stays white when pressed.
        var xaml = File.ReadAllText(Path.Combine(AppDir, "Themes", "Dashboard.xaml")).Replace("\r\n", "\n");
        var start = xaml.IndexOf("x:Key=\"DV.DangerButton\"", StringComparison.Ordinal);
        Assert.True(start >= 0, "DV.DangerButton is missing");
        var style = xaml[start..xaml.IndexOf("</Style>", start, StringComparison.Ordinal)];
        foreach (var (property, value) in new[]
                 {
                     ("Background", "DV.DangerFill"), ("BorderBrush", "DV.DangerFill"), ("Foreground", "DV.OnDanger"),
                     ("MouseOverBackground", "DV.DangerFillHover"), ("MouseOverBorderBrush", "DV.DangerFillHover"),
                     ("PressedBackground", "DV.DangerFillPressed"), ("PressedBorderBrush", "DV.DangerFillPressed"),
                     ("PressedForeground", "DV.OnDanger"),
                 })
            Assert.Contains($"<Setter Property=\"{property}\" Value=\"{{DynamicResource {value}}}\" />", style);
        // Secondary: WPF-UI's Danger appearance is what drew black text on bright red.
        Assert.Contains("<Setter Property=\"Appearance\" Value=\"Secondary\" />", style);
    }

    [Fact]
    public void NoButtonUsesWpfUisDangerAppearance_TheDangerStyleIsUsedInstead()
    {
        var files = SourceFiles("*.xaml").Concat(SourceFiles("*.cs")).ToList();
        Assert.NotEmpty(files);
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            Assert.False(text.Contains("Appearance=\"Danger\"", StringComparison.Ordinal), file);
            Assert.False(text.Contains("ControlAppearance.Danger", StringComparison.Ordinal), file);
            Assert.False(text.Contains("Appearance=\"Caution\"", StringComparison.Ordinal), file);
        }
        // The two destructive confirmations: the recycle-bin / delete dialog and the duplicates clean-up.
        var input = File.ReadAllText(Path.Combine(AppDir, "Views", "InputDialog.xaml.cs"));
        Assert.Contains("FindResource(\"DV.DangerButton\")", input);
        Assert.Contains("OkButton.Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary;", input);
        Assert.Contains("Style=\"{StaticResource DV.DangerButton}\" Command=\"{Binding RecycleSelectedCommand}\"",
            File.ReadAllText(Path.Combine(AppDir, "Views", "Pages", "DuplicatesPage.xaml")));
    }
}
