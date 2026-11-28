using DeskVault.Core.Cleaners;
using DeskVault.Core.Engine;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Core.Rules;
using DeskVault.Core.Search;
using DeskVault.Core.Shelves;
using DeskVault.Core.Storage;

namespace DeskVault.Core.Tests;

/// <summary>
/// Edge cases: paths longer than MAX_PATH, file names with emoji, symbols and leading spaces, names Windows trims,
/// damaged or hand-edited settings JSON, and hostile calculator / conversion input. Nothing may throw out of the
/// engine, and no file may be lost.
/// </summary>
public class EdgeCaseTests : IDisposable
{
    private readonly Sandbox _sb = new();
    private readonly SqliteRepository _repo;
    private readonly SandboxRecycleBin _bin;

    public EdgeCaseTests()
    {
        _repo = new SqliteRepository(Path.Combine(_sb.Dir("db"), "edge.db"));
        _bin = new SandboxRecycleBin(_sb.Dir("_bin"));
    }

    public void Dispose()
    {
        // Files only reachable through \\?\ (trailing space or dot) would block the recursive delete.
        foreach (var f in Directory.EnumerateFiles(@"\\?\" + _sb.Root, "*", SearchOption.AllDirectories))
            if (f.EndsWith(' ') || f.EndsWith('.')) File.Delete(f);
        _sb.Dispose();
    }

    private TidyExecutor Exec() => new(_repo, _bin, new ManagedFileLockChecker(), _repo);

    private static List<TidyRule> Rules => DefaultRulePresets.Create("zh-TW");

    /// <summary>A new folder under <paramref name="under"/> whose full path is longer than <paramref name="length"/>.</summary>
    private static string LongDir(string under, int length)
    {
        var dir = under;
        for (var i = 0; dir.Length <= length; i++) dir = Path.Combine(dir, $"很長的資料夾名稱 {i:D2} " + new string('x', 24));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static byte[] Data(int seed, int size = 4096)
    {
        var data = new byte[size];
        new Random(seed).NextBytes(data);
        return data;
    }

    [Fact]
    public void PathsLongerThanMaxPath_AreTidied_Undone_AndScanned()
    {
        var desk = LongDir(_sb.Dir("Desktop"), 300);
        var archive = Path.Combine(LongDir(_sb.Dir("Archive"), 280), "DeskVault_Archive");
        var file = Path.Combine(desk, "報價單 2026 第一季（最終版）.pdf");
        File.WriteAllBytes(file, Data(1));
        Assert.True(file.Length > 300);
        var settings = new AppSettings { ArchiveRoot = archive, WatchFolders = { desk } };

        var plan = Exec().BuildPlan(new[] { desk }, Rules, settings, new TidyPlanOptions { ApplyCooldown = false });
        var item = Assert.Single(plan);
        Assert.StartsWith(archive, item.DestinationPath, StringComparison.OrdinalIgnoreCase);
        var batch = Exec().Execute(plan, HistorySource.ManualTidy);
        var entry = Assert.Single(batch.Entries);
        Assert.Equal(HistoryEntryStatus.Done, entry.Status);
        Assert.False(File.Exists(file));
        Assert.Equal(Data(1), File.ReadAllBytes(entry.DestPath!));
        Assert.True(entry.DestPath!.Length > 300);

        var undo = Exec().UndoBatch(batch.Id);
        Assert.Equal((1, 0), (undo.Restored, undo.Failed));
        Assert.Equal(Data(1), File.ReadAllBytes(file));

        // Duplicate scans and the "free name" helper work down there as well.
        File.WriteAllBytes(Path.Combine(desk, "副本.pdf"), Data(1));
        var group = Assert.Single(DuplicateScanner.Scan(new[] { desk }));
        Assert.Equal(2, group.Files.Count);
        Assert.Equal(Path.Combine(desk, "副本 (2).pdf"), NewItemNames.FreePath(desk, "副本.pdf", File.Exists));
    }

    /// <summary>
    /// An empty archive root (a damaged settings file) turns "{ArchiveRoot}\文件" into "\文件", a folder at the root of
    /// the current drive: nothing is ever planned there.
    /// </summary>
    [Fact]
    public void EmptyArchiveRoot_NeverSendsFilesToTheDriveRoot()
    {
        var desk = _sb.Dir("NoRootDesk");
        File.WriteAllBytes(Path.Combine(desk, "報價單.pdf"), Data(3));
        File.WriteAllBytes(Path.Combine(desk, "Snipaste_2026-11-20_10-15-02.png"), Data(4));
        foreach (var root in new[] { "", " ", "relative\\folder", "\\no-drive" })
        {
            var settings = new AppSettings { ArchiveRoot = root, WatchFolders = { desk } };
            var plan = Exec().BuildPlan(new[] { desk }, Rules, settings, new TidyPlanOptions { ApplyCooldown = false });
            Assert.Empty(plan);
            Assert.Equal(RuleTestOutcome.NoMatch, RuleTester.Test(Rules, settings, "報價單.pdf", 1000, 30, DateTime.Now).Outcome);
        }
    }

    [Theory]
    [InlineData("🚀 報價單 (final) #1 & 2.pdf")]
    [InlineData("  前面有兩個空白.pdf")]
    [InlineData("百分比 100% ^ ! ~ ` ' {x} [y] @ $ = +.pdf")]
    [InlineData("Ünïcödé — 測試 — テスト — 테스트.pdf")]
    [InlineData("家庭 👨‍👩‍👧‍👦 合照清單.pdf")]
    [InlineData("方向 \u202Efdp.exe 覆寫.pdf")]
    public void UnusualNames_AreMovedAndRestoredIntact(string name)
    {
        var desk = _sb.Dir("Desk");
        var archive = Path.Combine(_sb.Root, "Archive");
        var file = Path.Combine(desk, name);
        File.WriteAllBytes(file, Data(name.Length));
        var settings = new AppSettings { ArchiveRoot = archive, WatchFolders = { desk } };

        var item = Assert.Single(Exec().BuildPlan(new[] { desk }, Rules, settings, new TidyPlanOptions { ApplyCooldown = false }));
        Assert.Equal(name, Path.GetFileName(item.DestinationPath));
        var batch = Exec().Execute(new[] { item }, HistorySource.ManualTidy);
        var entry = Assert.Single(batch.Entries);
        Assert.Equal(HistoryEntryStatus.Done, entry.Status);
        Assert.Equal(name, Path.GetFileName(entry.DestPath));
        Assert.Equal(Data(name.Length), File.ReadAllBytes(entry.DestPath!));

        Assert.Equal(1, Exec().UndoBatch(batch.Id).Restored);
        Assert.Equal(Data(name.Length), File.ReadAllBytes(file));
        Assert.True(SearchMatcher.Score("報價", name) >= 0);
    }

    /// <summary>
    /// A trailing space or dot can only be written through \\?\ paths (another tool, a network share): DeskVault may
    /// fail to move such a file, but it never throws and never loses it.
    /// </summary>
    [Theory]
    [InlineData("結尾空白.pdf ")]
    [InlineData("結尾句點.pdf.")]
    [InlineData("結尾空白 ")]
    public void NamesWindowsTrims_AreNeverLost(string name)
    {
        var desk = _sb.Dir("TrimDesk");
        var archive = Path.Combine(_sb.Root, "TrimArchive");
        File.WriteAllText(@"\\?\" + Path.Combine(desk, name), "keep me");
        var settings = new AppSettings { ArchiveRoot = archive, WatchFolders = { desk } };

        var plan = Exec().BuildPlan(new[] { desk }, Rules, settings, new TidyPlanOptions { ApplyCooldown = false });
        Exec().Execute(plan, HistorySource.ManualTidy);
        var listed = Directory.EnumerateFileSystemEntries(desk).ToList();
        Exec().MovePathsToFolder(listed, Directory.CreateDirectory(archive).FullName, HistorySource.DragDrop, "edge");

        var copies = Directory.EnumerateFiles(@"\\?\" + _sb.Root, "*", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith(".db", StringComparison.OrdinalIgnoreCase) && !f.Contains("-wal") && !f.Contains("-shm"))
            .Where(f => File.ReadAllText(f) == "keep me")
            .ToList();
        Assert.Single(copies);
    }

    [Theory]
    [InlineData("🚀 新資料夾", true)]
    [InlineData("報告 (final) #2.md", true)]
    [InlineData("ok name.txt", true)]
    [InlineData("trailing space ", false)]
    [InlineData("trailing dot.", false)]
    [InlineData(" leading", false)]
    [InlineData("CON", false)]
    [InlineData("con.txt", false)]
    [InlineData("CON .txt", false)]
    [InlineData("LPT9.md", false)]
    [InlineData("tab\tname", false)]
    [InlineData("a:b", false)]
    [InlineData("a/b", false)]
    [InlineData("a\\b", false)]
    [InlineData("..", false)]
    [InlineData("", false)]
    public void NewItemNames_FollowWindowsRules(string name, bool ok) => Assert.Equal(ok, NewItemNames.IsValidName(name));

    [Fact]
    public void NewItemNames_LimitTheLength()
    {
        Assert.True(NewItemNames.IsValidName(new string('名', 200)));
        Assert.False(NewItemNames.IsValidName(new string('名', 201)));
    }

    [Theory]
    [InlineData("not json at all")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"Theme\":\"Dark\",\"IconSize\":")]
    [InlineData("{\"Theme\":\"Purple\"}")]
    [InlineData("{\"QuietUntil\":\"tomorrow\"}")]
    [InlineData("{\"IconSize\":1e999}")]
    [InlineData("{\"WatchFolders\":\"C:\\\\Users\"}")]
    public void UnreadableSettings_FallBackToDefaults(string json)
    {
        _repo.SetValue("app", json);
        var s = _repo.LoadSettings();
        var defaults = SqliteRepository.CreateDefaultSettings();
        Assert.Equal(defaults.ArchiveRoot, s.ArchiveRoot);
        Assert.Equal(defaults.WatchFolders, s.WatchFolders);
        Assert.Equal(ThemeMode.Light, s.Theme);
    }

    [Fact]
    public void DeeplyNestedSettings_AreRefused_WithoutAStackOverflow()
    {
        _repo.SetValue("app", "{\"x\":" + string.Concat(Enumerable.Repeat("[", 100_000)));
        Assert.Equal(SqliteRepository.CreateDefaultSettings().ArchiveRoot, _repo.LoadSettings().ArchiveRoot);
    }

    [Fact]
    public void ValidSettingsJson_WithImpossibleValues_IsRepaired()
    {
        _repo.SetValue("app", """
            {"Language":"fr","Theme":99,"Material":-1,"TidyMode":42,"LayoutStyle":7,"DropShelfEdge":9,"AutoIntakeStrategy":5,
             "BoxOpacity":-3,"IconSize":100000,"BoxFontSize":2,"BoxCornerRadius":99,"ScanIntervalMinutes":0,"ClipboardMaxItems":-1,
             "ArchiveRoot":"C:relative","WatchFolders":null,"WhitelistExtensions":[null,"  ",".lnk"],"WhitelistNames":null,"PinnedPaths":null,
             "UnreviewedWorkspaces":null,"HotkeySearch":null,"HotkeyDropShelf":null,"HotkeyToggleDesktop":null}
            """);
        var s = _repo.LoadSettings();
        var d = new AppSettings();
        Assert.Equal("", s.Language);
        Assert.Equal((d.Theme, d.Material, d.TidyMode, d.LayoutStyle, d.DropShelfEdge, d.AutoIntakeStrategy),
            (s.Theme, s.Material, s.TidyMode, s.LayoutStyle, s.DropShelfEdge, s.AutoIntakeStrategy));
        Assert.Equal((0.3, 72, 11.0, 16.0, 1), (s.BoxOpacity, s.IconSize, s.BoxFontSize, s.BoxCornerRadius, s.ScanIntervalMinutes));
        Assert.Equal(Clipboard.ClipboardPolicy.ClampMaxItems(-1), s.ClipboardMaxItems);
        Assert.Equal(DataPaths.DefaultArchiveRoot, s.ArchiveRoot);
        Assert.Empty(s.WatchFolders);
        Assert.Equal(new[] { ".lnk" }, s.WhitelistExtensions);
        Assert.Empty(s.WhitelistNames);
        Assert.Empty(s.PinnedPaths);
        Assert.Empty(s.UnreviewedWorkspaces);
        Assert.Equal((d.HotkeySearch, d.HotkeyDropShelf, d.HotkeyToggleDesktop), (s.HotkeySearch, s.HotkeyDropShelf, s.HotkeyToggleDesktop));
        // The engine copes with the repaired settings.
        Assert.Empty(new TidyCoordinator(Exec(), () => s, () => Rules, () => Array.Empty<string>()).GetWatchRoots());

        // Legal values pass through unchanged, and a language in another letter case is kept.
        _repo.SetValue("app", """{"Language":"ZH-cn","BoxOpacity":0.55,"IconSize":48,"Theme":"Dark"}""");
        var ok = _repo.LoadSettings();
        Assert.Equal(("zh-CN", 0.55, 48, ThemeMode.Dark), (ok.Language, ok.BoxOpacity, ok.IconSize, ok.Theme));

        // Imported settings files are repaired the same way.
        var imported = SettingsPorter.Import("""{"Version":1,"Settings":{"IconSize":-5,"WatchFolders":null},"Rules":null}""");
        Assert.Equal((24, 0), (imported.Settings.IconSize, imported.Settings.WatchFolders.Count));
    }

    [Theory]
    [InlineData("😀+1")]
    [InlineData("１＋１")]
    [InlineData("1\0+1")]
    [InlineData("\u202E1+1")]
    [InlineData("1e-400")]
    [InlineData("0b11111111111111111111111111111111111111111111111111111111111111111")]
    [InlineData("0xFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF")]
    [InlineData("99999999999999999999999 * 99999999999999999999999")]
    [InlineData("9^9^9")]
    [InlineData("-(-(-(-(-1))))")]
    [InlineData("((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((((1))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))))")]
    [InlineData("1/(0.1-0.1)")]
    [InlineData("0%0")]
    [InlineData("1,,,,2")]
    [InlineData("__1__")]
    [InlineData("1e")]
    [InlineData("1e+")]
    [InlineData(".")]
    [InlineData("()")]
    [InlineData("=")]
    public void Calculator_NeverThrows_AndNeverReturnsNonFiniteValues(string input)
    {
        var r = Calculator.Evaluate(input);
        if (r.Ok) Assert.True(double.IsFinite(r.Value), input);
        else Assert.NotEqual(Calculator.Error.None, r.Error);
        _ = Calculator.Format(r.Ok ? r.Value : 0);
    }

    [Fact]
    public void Calculator_BoundaryValues()
    {
        Assert.Equal(Calculator.Error.TooLong, Calculator.Evaluate(new string(' ', 10_000) + "1").Error);
        Assert.Equal(Calculator.Error.DivideByZero, Calculator.Evaluate("1/(0.1-0.1)").Error);
        Assert.Equal(0, Calculator.Evaluate("1e-400").Value);
        Assert.Equal(Calculator.Error.Overflow, Calculator.Evaluate("9^9^9").Error);
        foreach (var v in new[] { double.MaxValue, double.MinValue, double.Epsilon, -0.0, 1e15, 1e-15 })
            Assert.False(string.IsNullOrEmpty(Calculator.Format(v)));
    }

    [Fact]
    public void Conversions_SurviveHostileInput()
    {
        foreach (var input in new[]
                 {
                     "0x" + new string('F', 100), "0b" + new string('1', 200), "99999999999999999999999999 TB", "1e400 GB", "-5 GB",
                     "NaN GB", "Infinity MB", "512 XB", "512", "GB", " 0x ", "0b2", "１２ GB", "😀 GB", "\0", new string('9', 5000) + " KB",
                 })
        {
            var bases = NumberConversions.Bases(input);
            var sizes = NumberConversions.Sizes(input);
            Assert.All(bases ?? Array.Empty<ConversionRow>(), r => Assert.False(string.IsNullOrEmpty(r.Text)));
            Assert.All(sizes ?? Array.Empty<ConversionRow>(), r => Assert.DoesNotContain("NaN", r.Text));
            Assert.All(sizes ?? Array.Empty<ConversionRow>(), r => Assert.DoesNotContain("∞", r.Text));
        }
        var rng = new Random(9);
        const string alphabet = "0123456789xXbB .,_-+eEkKmMgGtTpPiIbB😀";
        for (var i = 0; i < 20_000; i++)
        {
            var chars = Enumerable.Range(0, rng.Next(0, 40)).Select(_ => alphabet[rng.Next(alphabet.Length)]).ToArray();
            var text = new string(chars);
            _ = NumberConversions.Bases(text);
            _ = NumberConversions.Sizes(text);
        }
    }
}
