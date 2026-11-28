using DeskVault.Core.Engine;
using DeskVault.Core.Models;
using DeskVault.Core.Search;

namespace DeskVault.Core.Tests;

public class SearchTests : IDisposable
{
    private readonly Sandbox _sb = new();
    public void Dispose() => _sb.Dispose();

    [Theory]
    [InlineData("远程桌面连接", "yc")]
    [InlineData("遠程桌面連接", "yc")]
    [InlineData("远程桌面连接", "yczm")]
    [InlineData("微信", "wx")]
    [InlineData("網盤", "wp")]
    public void PinyinInitials_Match(string text, string query) => Assert.True(PinyinHelper.MatchesInitials(text, query));

    [Fact]
    public void PinyinFull_AndMixedText()
    {
        Assert.True(PinyinHelper.MatchesFull("远程桌面连接", "yuancheng"));
        Assert.StartsWith("qqyin", PinyinHelper.GetKey("QQ音乐").Full);
        Assert.StartsWith("qqy", PinyinHelper.GetKey("QQ音乐").Initials);
        Assert.False(PinyinHelper.MatchesInitials("微信", "zz"));
    }

    [Fact]
    public void Matcher_RanksPrefixAboveSubstringAbovePinyinAboveFuzzy()
    {
        var prefix = SearchMatcher.Score("put", "PuTTY");
        var sub = SearchMatcher.Score("tty", "PuTTY");
        var py = SearchMatcher.Score("yc", "远程桌面连接");
        var fuzzy = SearchMatcher.Score("pty", "PuTTY");
        Assert.True(prefix > sub && sub > py && py > fuzzy && fuzzy > 0);
        Assert.Equal(0, SearchMatcher.Score("zzz", "PuTTY"));
    }

    [Fact]
    public void Frecency_RecentAndFrequentWins()
    {
        var now = DateTime.Now;
        var hot = new UsageRecord("a", 10, now.AddHours(-1));
        var cold = new UsageRecord("b", 10, now.AddDays(-60));
        Assert.True(FrecencyRanker.Score(hot, now) > FrecencyRanker.Score(cold, now));
        Assert.Equal(0, FrecencyRanker.Boost(null, now));
        Assert.True(FrecencyRanker.Boost(hot, now) <= 45);
    }

    [Fact]
    public void UnifiedSearch_CoversThreeSources_DedupesAndRanks()
    {
        var desk = _sb.Dir("Desktop");
        var archive = _sb.Dir("Archive");
        var tool = _sb.File(@"Tools\putty.exe");
        _sb.File(@"Desktop\putty notes.txt");
        var deskDup = _sb.File(@"Desktop\远程桌面连接.lnk");
        var archived = _sb.File(@"Archive\putty_manual.pdf");
        var gone = Path.Combine(archive, "missing.pdf");

        var shelfItems = new List<ShelfItem>
        {
            new() { Id = 1, Path = tool, Alias = "SSH 工具" },
            new() { Id = 2, Path = deskDup },
        };
        var svc = new UnifiedSearchService(new ISearchSource[]
        {
            new ShelfSearchSource(() => shelfItems),
            new DirectorySearchSource(() => new[] { desk }),
            new ArchivedFilesSearchSource(() => new[] { archived, gone }),
        });

        var results = svc.Search("putty");
        Assert.Equal(3, results.Count);
        Assert.Equal(SearchSourceKind.Shelf, results[0].Candidate.Source);
        Assert.Contains(results, r => r.Candidate.Source == SearchSourceKind.Desktop);
        Assert.Contains(results, r => r.Candidate.Source == SearchSourceKind.Archive);
        Assert.DoesNotContain(results, r => r.Candidate.Path == gone);

        // Duplicate path (shelf + desktop) appears once, as shelf.
        var yc = svc.Search("yc");
        Assert.True(yc.Count == 1, string.Join(" ; ", yc.Select(r => r.Candidate.Path + "=" + r.MatchScore)));
        var hit = yc[0];
        Assert.Equal(SearchSourceKind.Shelf, hit.Candidate.Source);

        // Alias search.
        Assert.Equal(tool, svc.Search("ssh")[0].Candidate.Path);
    }

    [Fact]
    public void UnifiedSearch_FrecencyChangesOrder()
    {
        var a = _sb.File(@"d\alpha tool.exe");
        var b = _sb.File(@"d\alpha.exe");
        var usage = new Dictionary<string, UsageRecord>(StringComparer.OrdinalIgnoreCase);
        var svc = new UnifiedSearchService(new ISearchSource[] { new DirectorySearchSource(() => new[] { Path.GetDirectoryName(a)! }) },
            k => usage.GetValueOrDefault(k));
        Assert.Equal(b, svc.Search("alpha")[0].Candidate.Path);
        usage[a] = new UsageRecord(a, 30, DateTime.Now);
        svc.Invalidate();
        Assert.Equal(a, svc.Search("alpha")[0].Candidate.Path);
        Assert.Equal(a, svc.Search("")[0].Candidate.Path);
    }

    [Fact]
    public void Debouncer_CollapsesBurstIntoSingleCall()
    {
        var calls = 0;
        using var done = new ManualResetEventSlim();
        using var d = new Debouncer(TimeSpan.FromMilliseconds(150), () => { Interlocked.Increment(ref calls); done.Set(); });
        for (var i = 0; i < 10; i++)
        {
            d.Trigger();
            Thread.Sleep(20);
        }
        Assert.True(done.Wait(3000));
        Thread.Sleep(300);
        Assert.Equal(1, calls);
        Assert.False(d.IsPending);
    }

    [Fact]
    public void Debouncer_CancelAndFlush()
    {
        var calls = 0;
        using var d = new Debouncer(TimeSpan.FromSeconds(10), () => Interlocked.Increment(ref calls));
        d.Trigger();
        d.Cancel();
        d.Flush();
        Assert.Equal(0, calls);
        d.Trigger();
        d.Flush();
        Assert.Equal(1, calls);
    }

    [Fact]
    public void FileWatcher_DebouncesFolderChanges()
    {
        var dir = _sb.Dir("watched");
        var events = 0;
        using var signal = new ManualResetEventSlim();
        using var w = new FileWatcherService(TimeSpan.FromMilliseconds(300));
        w.Changed += (_, _) => { Interlocked.Increment(ref events); signal.Set(); };
        w.Watch(new[] { dir });
        for (var i = 0; i < 5; i++) File.WriteAllText(Path.Combine(dir, $"f{i}.txt"), "x");
        Assert.True(signal.Wait(5000));
        Thread.Sleep(600);
        Assert.Equal(1, events);
        w.Stop();
    }
}
