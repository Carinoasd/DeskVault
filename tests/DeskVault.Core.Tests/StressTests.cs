using System.Collections.ObjectModel;
using System.Diagnostics;
using DeskVault.Core.Cleaners;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Layout;
using DeskVault.Core.Models;
using DeskVault.Core.Search;
using DeskVault.Core.Shelves;
using DeskVault.Core.Storage;

namespace DeskVault.Core.Tests;

/// <summary>
/// A big desktop: 500 items filtered and searched (pinyin included), large selections re-ordered, lists reconciled,
/// duplicates found among hundreds of files, and thousands of random calculator inputs. Time limits are generous
/// (they catch accidental quadratic work, not micro-performance).
/// </summary>
public class StressTests : IDisposable
{
    private readonly Sandbox _sb = new();

    public void Dispose() => _sb.Dispose();

    private static readonly string[] Words =
    {
        "報價單", "會議紀錄", "專案資料", "週報", "測試紀錄", "PuTTY", "WinSCP", "Visual Studio Code", "微信", "office-server",
        "firmware", "Snipaste", "發票", "合約", "設計稿", "部署腳本", "日誌", "備份", "網管工具", "螢幕截圖",
    };

    private static string Name(int i) => $"{Words[i % Words.Length]} {i:D3}{(i % 3 == 0 ? ".pdf" : i % 3 == 1 ? ".lnk" : ".txt")}";

    /// <summary>
    /// CI runners (CI=true, e.g. GitHub's Windows runners) are several times slower in CPU and disk than a desktop PC;
    /// the limits there get 4× the room, still far below what accidental quadratic work would take.
    /// </summary>
    private static readonly int Slack = string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase) ? 4 : 1;

    private static void Within(int milliseconds, Action action, string what)
    {
        var limit = milliseconds * Slack;
        var sw = Stopwatch.StartNew();
        action();
        sw.Stop();
        Assert.True(sw.ElapsedMilliseconds < limit, $"{what} took {sw.ElapsedMilliseconds} ms (limit {limit} ms)");
    }

    [Fact]
    public void FiveHundredNames_FilterWithPinyinInitials()
    {
        var names = Enumerable.Range(0, 500).Select(Name).ToList();
        List<string> hits = new();
        Within(2000, () =>
        {
            for (var round = 0; round < 10; round++)
                hits = names.Where(n => SearchMatcher.Score("bjd", n) >= 45).ToList();
        }, "10 filters over 500 names");
        Assert.Equal(25, hits.Count);
        Assert.All(hits, h => Assert.StartsWith("報價單", h));
        Assert.Equal(25, names.Count(n => SearchMatcher.Score("weixin", n) >= 45));
    }

    [Fact]
    public void FiveHundredShelfItems_AreSearchedQuickly()
    {
        var items = Enumerable.Range(0, 500).Select(i => new ShelfItem { Id = i + 1, Path = Path.Combine(@"C:\Desk", Name(i)) }).ToList();
        var search = new UnifiedSearchService(new ISearchSource[] { new ShelfSearchSource(() => items) });
        IReadOnlyList<SearchResult> results = Array.Empty<SearchResult>();
        Within(3000, () =>
        {
            foreach (var q in new[] { "hyjl", "會議", "putty", "zhb", "vsc", "fp" }) results = search.Search(q, 30);
        }, "six searches over 500 items");
        Assert.NotEmpty(search.Search("hyjl", 30));
        Assert.All(search.Search("hyjl", 30), r => Assert.StartsWith("會議紀錄", r.Candidate.Name));
    }

    [Fact]
    public void LargeSelections_AreReorderedAndReconciled()
    {
        var current = Enumerable.Range(1, 500).Select(i => (long)i).ToList();
        var moving = Enumerable.Range(1, 500).Where(i => i % 2 == 0).Select(i => (long)i).Reverse().ToList();
        List<long> result = new();
        Within(1000, () => result = ItemOrdering.MoveBlock(current, moving, 10), "moving 250 of 500 items");
        Assert.Equal(500, result.Count);
        Assert.Equal(500, result.Distinct().Count());
        Assert.Equal(moving.OrderBy(i => i), result.Skip(5).Take(250));

        var tiles = Enumerable.Range(0, 500).Select(i => new object()).ToList();
        var list = new ObservableCollection<object>(tiles);
        var reversed = tiles.AsEnumerable().Reverse().ToList();
        Within(2000, () => ListSync.Apply(list, reversed), "reconciling 500 reversed tiles");
        Assert.Equal(reversed, list);

        var rects = Enumerable.Range(0, 500).Select(i => new PixelRect(i % 10 * 84, i / 10 * 94, 80, 90)).ToList();
        Within(1000, () =>
        {
            var at = 0;
            for (var step = 0; step < 200; step++) at = GridNavigation.Next(rects, at, step % 2 == 0 ? NavDirection.Down : NavDirection.Right);
            Assert.InRange(at, 0, 499);
            Assert.Equal(500, GridNavigation.Hits(rects, new PixelRect(0, 0, 1000, 5000)).Count);
        }, "200 arrow keys and a marquee over 500 tiles");
    }

    [Fact]
    public void FiveHundredItems_InOneTab_StayFast_AndKeepTheirOrder()
    {
        var repo = new SqliteRepository(Path.Combine(_sb.Dir("db"), "deskvault.db"));
        var box = new ShelfBox { Name = "Big" };
        repo.InsertBox(box);
        var tab = new ShelfTab { BoxId = box.Id, Name = "All" };
        repo.InsertTab(tab);
        // Dropping 500 files is one transaction: one disk sync instead of 500 (row by row this took 16.6 s on a CI runner).
        var commits = repo.CommittedTransactions;
        Within(3000, () => repo.AddPathsToTab(tab.Id, Enumerable.Range(0, 500).Select(i => Path.Combine(@"C:\Desk", Name(i))).ToList()), "dropping 500 files");
        Assert.Equal(1, repo.CommittedTransactions - commits);
        List<long> ids = new();
        Within(2000, () => ids = repo.GetItems(tab.Id).Select(i => i.Id).ToList(), "reading 500 items");
        Assert.Equal(500, ids.Count);
        var block = ids.Where((_, i) => i % 5 == 0).ToList();
        Within(3000, () => repo.PlaceItems(tab.Id, block, 0), "placing 100 of 500 items");
        var after = repo.GetItems(tab.Id).Select(i => i.Id).ToList();
        Assert.Equal(block, after.Take(100));
        Assert.Equal(500, after.Distinct().Count());
        Within(2000, () => repo.SetItemsColor(block, ItemColor.Blue), "colouring 100 of 500 items");
        Assert.Equal(100, repo.GetItems(tab.Id).Count(i => i.Color == ItemColor.Blue));
    }

    [Fact]
    public void Duplicates_AreFoundAmongHundredsOfFiles_IncludingTheBoundaries()
    {
        var root = _sb.Dir("dups");
        var rng = new Random(11);
        // 300 unique files, then 40 exact copies, 20 empty files and pairs that only differ in their middle bytes.
        for (var i = 0; i < 300; i++)
        {
            var data = new byte[200 + rng.Next(5000)];
            rng.NextBytes(data);
            File.WriteAllBytes(Path.Combine(root, $"u{i}.bin"), data);
        }
        for (var i = 0; i < 40; i++) File.Copy(Path.Combine(root, $"u{i}.bin"), Path.Combine(root, $"copy{i}.bin"));
        for (var i = 0; i < 20; i++) File.WriteAllBytes(Path.Combine(root, $"empty{i}.bin"), Array.Empty<byte>());
        var big = new byte[20000];
        rng.NextBytes(big);
        File.WriteAllBytes(Path.Combine(root, "big-a.bin"), big);
        big[10000] ^= 0xFF;
        File.WriteAllBytes(Path.Combine(root, "big-b.bin"), big);

        List<DuplicateGroup> groups = new();
        Within(20000, () => groups = DuplicateScanner.Scan(new[] { root }), "scanning 382 files");
        Assert.Equal(40, groups.Count(g => g.Size > 0 && g.Files.Count == 2));
        Assert.DoesNotContain(groups, g => g.Files.Any(f => Path.GetFileName(f.Path).StartsWith("big-", StringComparison.Ordinal)));
        Assert.DoesNotContain(groups, g => g.Size == 0);
    }

    [Fact]
    public void Calculator_SurvivesThousandsOfRandomInputs()
    {
        const string alphabet = "0123456789+-*/%^().,xXbBeE _abc×÷";
        var rng = new Random(5);
        Within(5000, () =>
        {
            for (var i = 0; i < 20000; i++)
            {
                var chars = new char[rng.Next(0, 80)];
                for (var j = 0; j < chars.Length; j++) chars[j] = alphabet[rng.Next(alphabet.Length)];
                var result = Calculator.Evaluate(new string(chars));
                if (result.Ok) Assert.True(double.IsFinite(result.Value));
            }
        }, "20000 random expressions");
    }
}
