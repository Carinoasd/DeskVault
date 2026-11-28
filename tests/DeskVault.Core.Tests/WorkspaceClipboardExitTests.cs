using DeskVault.Core.Clipboard;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Core.Storage;
using DeskVault.Core.Workspaces;

namespace DeskVault.Core.Tests;

/// <summary>Workspace launcher: only safe URLs, paths and arguments; placement back onto a connected monitor; storage.</summary>
public class WorkspaceTests : IDisposable
{
    private readonly Sandbox _sb = new();

    public void Dispose() => _sb.Dispose();

    [Theory]
    [InlineData("https://example.com/path?q=1#x", true)]
    [InlineData("http://10.0.0.5:8080/", true)]
    [InlineData("  https://example.com  ", true)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("file:///C:/Windows/System32/calc.exe", false)]
    [InlineData("ftp://example.com/", false)]
    [InlineData("ms-settings:display", false)]
    [InlineData("https://user:pass@example.com/", false)]
    [InlineData("https://%65xample.com/", false)]
    [InlineData("https://exa mple.com/", false)]
    [InlineData("https://example.com/\" & calc", false)]
    [InlineData("https://example.com/\r\nx", false)]
    [InlineData("example.com", false)]
    [InlineData("", false)]
    public void Urls(string url, bool ok) => Assert.Equal(ok, WorkspaceSafety.IsAllowedUrl(url, out _));

    [Fact]
    public void Urls_TooLong_AreRefused() => Assert.False(WorkspaceSafety.IsAllowedUrl("https://example.com/" + new string('a', 3000), out _));

    [Theory]
    [InlineData(@"C:\Tools\app.exe", "--profile \"Work 1\" -v", true)]
    [InlineData(@"C:\Tools\app.exe", "a\r\nb", false)]
    [InlineData(@"C:\Tools\app.exe", "a\0b", false)]
    [InlineData(@"C:\Tools\run.bat", "-v 1 --name x", true)]
    [InlineData(@"C:\Tools\run.bat", "x & calc", false)]
    [InlineData(@"C:\Tools\run.cmd", "%PATH%", false)]
    [InlineData(@"C:\Tools\run.cmd", "x | y", false)]
    [InlineData(@"C:\Tools\tool.lnk", "x > out.txt", false)]
    [InlineData(@"C:\Windows\System32\cmd.exe", "/c calc", true)]
    [InlineData(@"C:\Windows\System32\cmd.exe", "/c calc & notepad", false)]
    [InlineData(@"C:\Tools\app.exe", "", true)]
    public void Arguments(string target, string args, bool ok) => Assert.Equal(ok, WorkspaceSafety.AreArgumentsSafe(target, args));

    [Theory]
    [InlineData(@"C:\Tools\app.exe", true)]
    [InlineData(@"\\server\share\tool.exe", true)]
    [InlineData(@"D:\專案資料", true)]
    [InlineData(@"app.exe", false)]
    [InlineData(@"..\app.exe", false)]
    [InlineData(@"shell:startup", false)]
    [InlineData(@"ms-settings:", false)]
    [InlineData(@"https://example.com", false)]
    [InlineData(@"\\?\C:\Tools\app.exe", false)]
    [InlineData(@"\\.\PhysicalDrive0", false)]
    [InlineData(@"C:\Tools\app.exe:hidden", false)]
    [InlineData("C:\\Tools\\\"app.exe", false)]
    [InlineData("virtual://recycle-bin", false)]
    public void Paths(string path, bool ok) => Assert.Equal(ok, WorkspaceSafety.IsPlainPath(path));

    /// <summary>Direction overrides, zero-width and other invisible characters never reach anything that starts.</summary>
    [Fact]
    public void DeceptiveCharacters_AreRefused_InPathsUrlsAndArguments()
    {
        foreach (var code in new[] { 0x202E, 0x202A, 0x2066, 0x2069, 0x200B, 0x200E, 0x2028, 0x2029, 0xFEFF, 0x00AD, 0x0009 })
        {
            var c = ((char)code).ToString();
            Assert.True(WorkspaceSafety.HasDeceptiveCharacters("a" + c + "b"), code.ToString("X4"));
            Assert.False(WorkspaceSafety.IsPlainPath(@"C:\Tools\a" + c + "gpj.exe"), code.ToString("X4"));
            Assert.False(WorkspaceSafety.IsAllowedUrl("https://example.com/" + c + "x", out _), code.ToString("X4"));
            Assert.False(WorkspaceSafety.AreArgumentsSafe(@"C:\Tools\app.exe", "--file a" + c + "b"), code.ToString("X4"));
        }
        // An invisible tag character outside the BMP and a broken surrogate.
        Assert.True(WorkspaceSafety.HasDeceptiveCharacters("a" + char.ConvertFromUtf32(0xE0041) + "b"));
        Assert.True(WorkspaceSafety.HasDeceptiveCharacters("a" + (char)0xD800 + "b"));
        // Ordinary text in any script stays allowed.
        Assert.False(WorkspaceSafety.HasDeceptiveCharacters(@"D:\專案資料\報告 2026.docx"));
        Assert.False(WorkspaceSafety.HasDeceptiveCharacters("https://例子.测试/路径"));
        Assert.False(WorkspaceSafety.HasDeceptiveCharacters(null));
        Assert.Equal("S.Ws.Invalid.Path", WorkspaceSafety.Validate(new WorkspaceEntry { Kind = WorkspaceEntryKind.Program, Target = @"C:\Tools\a" + (char)0x202E + "txt.exe" }));
    }

    [Fact]
    public void Validate_PerKind()
    {
        Assert.Null(WorkspaceSafety.Validate(new WorkspaceEntry { Kind = WorkspaceEntryKind.Url, Target = "https://example.com" }));
        Assert.Equal("S.Ws.Invalid.Url", WorkspaceSafety.Validate(new WorkspaceEntry { Kind = WorkspaceEntryKind.Url, Target = @"C:\x.exe" }));
        Assert.Null(WorkspaceSafety.Validate(new WorkspaceEntry { Kind = WorkspaceEntryKind.Folder, Target = @"C:\Projects" }));
        Assert.Equal("S.Ws.Invalid.Path", WorkspaceSafety.Validate(new WorkspaceEntry { Kind = WorkspaceEntryKind.Folder, Target = "https://example.com" }));
        Assert.Equal("S.Ws.Invalid.Args", WorkspaceSafety.Validate(new WorkspaceEntry { Kind = WorkspaceEntryKind.Program, Target = @"C:\a.bat", Arguments = "&calc" }));
        Assert.Null(WorkspaceSafety.Validate(new WorkspaceEntry { Kind = WorkspaceEntryKind.Program, Target = @"C:\a.exe", Arguments = "-x" }));
        Assert.Equal("S.Ws.Invalid.Path", WorkspaceSafety.Validate(new WorkspaceEntry { Kind = (WorkspaceEntryKind)99, Target = @"C:\a.exe" }));
    }

    /// <summary>Restored workspaces are listed in full (path, arguments, admin) and confirmed before their first launch.</summary>
    [Fact]
    public void ImportedWorkspaces_AreDescribed_AndTrackedUntilReviewed()
    {
        Assert.Equal(@"C:\Tools\a.exe -x 1 (admin)", WorkspaceSafety.Describe(
            new WorkspaceEntry { Kind = WorkspaceEntryKind.Program, Target = @"C:\Tools\a.exe", Arguments = "-x 1", RunAsAdmin = true }, "(admin)"));
        Assert.Equal("https://example.com/", WorkspaceSafety.Describe(new WorkspaceEntry { Kind = WorkspaceEntryKind.Url, Target = "https://example.com/", RunAsAdmin = true }, "(admin)"));
        // A look-alike host (Cyrillic a) also shows the ASCII host it really reaches, even when that ASCII name is
        // placed in the path or the query to hide the hint.
        var host = (char)0x0430 + "pple.com";
        var puny = new System.Globalization.IdnMapping().GetAscii(host);
        string Url(string target) => WorkspaceSafety.Describe(new WorkspaceEntry { Kind = WorkspaceEntryKind.Url, Target = target }, "(admin)");
        Assert.Equal($"https://{host}/ ({puny})", Url($"https://{host}/"));
        Assert.Equal($"https://{host}/{puny} ({puny})", Url($"https://{host}/{puny}"));
        Assert.Equal($"https://{host}:8443/?r={puny} ({puny})", Url($"https://{host}:8443/?r={puny}"));
        // Plain hosts, upper case, ports and IP literals need no hint; a numeric shorthand shows the address it means.
        Assert.Equal("https://EXAMPLE.com:8443/a", Url("https://EXAMPLE.com:8443/a"));
        Assert.Equal("http://10.0.0.5:8080/", Url("http://10.0.0.5:8080/"));
        Assert.Equal("http://[::1]:8080/", Url("http://[::1]:8080/"));
        Assert.Equal("http://2130706433/ (127.0.0.1)", Url("http://2130706433/"));

        var s = new AppSettings { UnreviewedWorkspaces = { 3, 4 } };
        var copy = s.Clone();
        copy.UnreviewedWorkspaces.Remove(3);
        Assert.Equal(new long[] { 3, 4 }, s.UnreviewedWorkspaces);
        Assert.Empty(new AppSettings().UnreviewedWorkspaces);

        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var app = Path.Combine(root, "src", "DeskVault.App");
        Assert.Contains("restored.UnreviewedWorkspaces = Repository.GetWorkspaces()", File.ReadAllText(Path.Combine(app, "Services", "AppHost.cs")));
        var launcher = File.ReadAllText(Path.Combine(app, "Services", "WorkspaceLauncher.cs"));
        Assert.True(launcher.IndexOf("if (!ConfirmIfImported(profile)) return;", StringComparison.Ordinal)
                    < launcher.IndexOf("foreach (var entry in profile.Entries", StringComparison.Ordinal));
    }

    [Fact]
    public void Placement_ReturnsToTheSameMonitor_OrStaysOnScreen()
    {
        var left = new MonitorDescriptor(@"\\.\DISPLAY1", new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1040), true, 1);
        var right = new MonitorDescriptor(@"\\.\DISPLAY2", new PixelRect(1920, 0, 2560, 1440), new PixelRect(1920, 0, 2560, 1400), false, 1.25);
        var onRight = new PixelRect(2000, 100, 800, 600);
        Assert.Equal(onRight, WorkspaceSafety.Place(onRight, @"\\.\DISPLAY2", new[] { left, right }));
        // The right monitor was unplugged: pulled onto the remaining one.
        var placed = WorkspaceSafety.Place(onRight, @"\\.\DISPLAY2", new[] { left });
        Assert.True(placed.Right <= 1920 && placed.Bottom <= 1040 && placed.X >= 0);
        // Hanging over the bottom edge of its monitor: fitted inside.
        var low = WorkspaceSafety.Place(new PixelRect(100, 900, 800, 600), @"\\.\DISPLAY1", new[] { left, right });
        Assert.True(low.Bottom <= 1040);
        Assert.Equal(onRight, WorkspaceSafety.Place(onRight, null, Array.Empty<MonitorDescriptor>()));
    }

    [Fact]
    public void Workspaces_AreStored_WithTheirEntries()
    {
        var repo = new SqliteRepository(Path.Combine(_sb.Root, "w.db"));
        var changed = 0;
        repo.WorkspacesChanged += (_, _) => changed++;
        var dev = new WorkspaceProfile
        {
            Name = "開發模式", Color = "#0F7B0F",
            Entries =
            {
                new WorkspaceEntry { Kind = WorkspaceEntryKind.Program, Target = @"C:\Tools\code.exe", Arguments = "--new-window", RunAsAdmin = true,
                    FocusExisting = false, Bounds = new PixelRect(10, 20, 800, 600), Monitor = @"\\.\DISPLAY1" },
                new WorkspaceEntry { Kind = WorkspaceEntryKind.Folder, Target = @"D:\Projects" },
                new WorkspaceEntry { Kind = WorkspaceEntryKind.Url, Target = "https://github.com" },
            },
        };
        repo.SaveWorkspace(dev);
        var net = new WorkspaceProfile { Name = "網管巡檢" };
        repo.SaveWorkspace(net);

        var all = repo.GetWorkspaces();
        Assert.Equal(new[] { "開發模式", "網管巡檢" }, all.Select(w => w.Name));
        var code = all[0].Entries[0];
        Assert.Equal((WorkspaceEntryKind.Program, "--new-window", true, false), (code.Kind, code.Arguments, code.RunAsAdmin, code.FocusExisting));
        Assert.Equal(new PixelRect(10, 20, 800, 600), code.Bounds);
        Assert.Equal(@"\\.\DISPLAY1", code.Monitor);
        Assert.Null(all[0].Entries[1].Bounds);
        Assert.True(all[0].Entries[1].FocusExisting);
        Assert.Equal(new[] { 1, 2, 3 }, all[0].Entries.Select(e => e.SortOrder));

        // Saving again replaces the entry list.
        dev.Entries.RemoveAt(0);
        dev.Name = "Dev";
        repo.SaveWorkspace(dev);
        var reloaded = repo.GetWorkspace(dev.Id)!;
        Assert.Equal(("Dev", 2), (reloaded.Name, reloaded.Entries.Count));

        repo.ReorderWorkspaces(new[] { net.Id, dev.Id });
        Assert.Equal(new[] { "網管巡檢", "Dev" }, repo.GetWorkspaces().Select(w => w.Name));
        repo.DeleteWorkspace(dev.Id);
        Assert.Equal(new[] { "網管巡檢" }, repo.GetWorkspaces().Select(w => w.Name));
        Assert.True(changed >= 5);
    }
}

/// <summary>Alt+Q: typing a workspace name finds the workspace first.</summary>
public class WorkspaceSearchTests
{
    [Fact]
    public void WorkspaceNames_AreSearchable_AndRankFirst()
    {
        var profiles = new[] { new WorkspaceProfile { Id = 7, Name = "網管巡檢" }, new WorkspaceProfile { Id = 8, Name = "Dev mode" }, new WorkspaceProfile { Id = 9, Name = " " } };
        var shelf = new[] { new ShelfItem { Id = 1, Path = @"C:\Tools\Dev Tools.lnk" } };
        var engine = new Core.Search.UnifiedSearchService(new Core.Search.ISearchSource[]
        {
            new Core.Search.ShelfSearchSource(() => shelf), new Core.Search.WorkspaceSearchSource(() => profiles),
        });

        var dev = engine.Search("dev");
        Assert.Equal("workspace://8", dev[0].Candidate.Path);
        Assert.Equal(Core.Search.SearchSourceKind.Workspace, dev[0].Candidate.Source);
        // Pinyin initials of 網管巡檢.
        Assert.Equal("workspace://7", engine.Search("wgxj")[0].Candidate.Path);
        Assert.DoesNotContain(engine.Candidates, c => c.Path == "workspace://9");

        Assert.True(Core.Search.WorkspaceSearchSource.TryGetId("workspace://8", out var id));
        Assert.Equal(8, id);
        Assert.False(Core.Search.WorkspaceSearchSource.TryGetId("workspace://x", out _));
        Assert.False(Core.Search.WorkspaceSearchSource.TryGetId(@"C:\workspace\8", out _));
    }
}

/// <summary>Clipboard history: private content is never recorded; repeats merge; pinned snippets are never pruned.</summary>
public class ClipboardTests : IDisposable
{
    private readonly Sandbox _sb = new();

    public void Dispose() => _sb.Dispose();

    private static uint? NoFlags(string _) => null;

    [Fact]
    public void PasswordManagerFormats_AreNeverRecorded()
    {
        Assert.Equal(ClipSkipReason.PrivateFormat, ClipboardPolicy.Check(new[] { "CF_UNICODETEXT", ClipboardPolicy.ExcludeFormat }, NoFlags));
        Assert.Equal(ClipSkipReason.PrivateFormat, ClipboardPolicy.Check(new[] { "Clipboard Viewer Ignore", "CF_TEXT" }, NoFlags));
        Assert.Equal(ClipSkipReason.PrivateFormat, ClipboardPolicy.Check(new[] { "excludeclipboardcontentfrommonitorprocessing" }, NoFlags));
    }

    [Fact]
    public void HistoryOptOutFlags_AreRespected()
    {
        uint? Flags(string name) => name == ClipboardPolicy.CanIncludeInHistoryFormat ? 0u : 1u;
        Assert.Equal(ClipSkipReason.ExcludedFromHistory, ClipboardPolicy.Check(new[] { "CF_UNICODETEXT", ClipboardPolicy.CanIncludeInHistoryFormat }, Flags));
        Assert.Equal(ClipSkipReason.None, ClipboardPolicy.Check(new[] { ClipboardPolicy.CanIncludeInHistoryFormat }, _ => 1u));
        Assert.Equal(ClipSkipReason.ExcludedFromHistory, ClipboardPolicy.Check(new[] { ClipboardPolicy.CanUploadFormat }, _ => 0u));
        // Present but unreadable: treated as private.
        Assert.Equal(ClipSkipReason.ExcludedFromHistory, ClipboardPolicy.Check(new[] { ClipboardPolicy.CanIncludeInHistoryFormat }, NoFlags));
        Assert.Equal(ClipSkipReason.None, ClipboardPolicy.Check(new[] { "CF_UNICODETEXT", "HTML Format" }, NoFlags));
    }

    [Fact]
    public void TextRules_Preview_AndSearch()
    {
        Assert.Equal(ClipSkipReason.Empty, ClipboardPolicy.CheckText("  \r\n\t"));
        Assert.Equal(ClipSkipReason.TooLarge, ClipboardPolicy.CheckText(new string('x', ClipboardPolicy.MaxTextLength + 1)));
        Assert.Equal(ClipSkipReason.None, ClipboardPolicy.CheckText("ssh root@10.0.0.5"));
        Assert.Equal("a b c", ClipboardPolicy.Preview("  a\r\n  b\tc  "));
        Assert.Equal("abc…", ClipboardPolicy.Preview("abcdef", 3));

        var snippet = new ClipEntry { Kind = ClipKind.Text, Text = "常用指令 ssh root@10.0.0.5" };
        Assert.True(ClipboardPolicy.Matches(snippet, "ROOT"));
        Assert.True(ClipboardPolicy.Matches(snippet, "cyzl"));
        Assert.True(ClipboardPolicy.Matches(snippet, ""));
        Assert.False(ClipboardPolicy.Matches(snippet, "zzz"));
        Assert.False(ClipboardPolicy.Matches(new ClipEntry { Kind = ClipKind.Image, ImageFile = "a.png" }, "a"));

        Assert.Equal(ClipboardPolicy.HashText("x"), ClipboardPolicy.HashText("x"));
        Assert.NotEqual(ClipboardPolicy.HashImage(new byte[] { 1, 2 }, 1, 2), ClipboardPolicy.HashImage(new byte[] { 1, 2 }, 2, 1));
        var file = ClipboardPolicy.ImageFileName(ClipboardPolicy.HashImage(new byte[] { 9 }, 1, 1));
        Assert.True(Backup.FullBackup.IsSafeClipName(file));
        Assert.Equal(44, file.Length);
        Assert.Equal(".png", ClipboardPolicy.ImageFileName("i:zz"));
        Assert.Equal((5, 500, 50), (ClipboardPolicy.ClampMaxItems(1), ClipboardPolicy.ClampMaxItems(99999), ClipboardPolicy.ClampMaxItems(50)));
    }

    private static ClipEntry Text(string text, bool pinned = false) =>
        new() { Kind = ClipKind.Text, Text = text, Hash = ClipboardPolicy.HashText(text), IsPinned = pinned };

    [Fact]
    public void History_MergesRepeats_PrunesUnpinned_KeepsPinned()
    {
        var repo = new SqliteRepository(Path.Combine(_sb.Root, "c.db"));
        repo.AddClip(Text("pinned snippet", pinned: true), 2);
        repo.AddClip(Text("one"), 2);
        repo.AddClip(Text("two"), 2);
        var (_, removed) = repo.AddClip(new ClipEntry { Kind = ClipKind.Image, ImageFile = "IMG1.png", Hash = "i:1", ImageWidth = 4, ImageHeight = 3 }, 2);
        Assert.DoesNotContain("IMG1.png", removed);
        // "one" fell out of the two unpinned slots.
        Assert.Equal(new[] { "pinned snippet", null, "two" }, repo.GetClips().Select(c => c.Text));

        // A repeat moves "two" to the top of the unpinned entries instead of adding a row.
        Thread.Sleep(20);
        var (again, _) = repo.AddClip(Text("two"), 2);
        Assert.Equal("two", again.Text);
        Assert.Equal(3, repo.GetClips().Count);
        Assert.Equal("two", repo.GetClips()[1].Text);

        // Pushing more text removes the image entry and reports its file for deletion.
        var (_, removedImages) = repo.AddClip(Text("three"), 2);
        Assert.Equal(new[] { "IMG1.png" }, removedImages);
        Assert.Equal(new[] { "pinned snippet", "three", "two" }, repo.GetClips().Select(c => c.Text));

        // Clearing keeps pinned snippets.
        repo.AddClip(new ClipEntry { Kind = ClipKind.Image, ImageFile = "IMG2.png", Hash = "i:2" }, 10);
        Assert.Equal(new[] { "IMG2.png" }, repo.ClearUnpinnedClips());
        Assert.Equal(new[] { "pinned snippet" }, repo.GetClips().Select(c => c.Text));

        var pinned = repo.GetClips().Single();
        repo.SetClipPinned(pinned.Id, false);
        Assert.False(repo.GetClip(pinned.Id)!.IsPinned);
        Assert.Null(repo.DeleteClip(pinned.Id));
        Assert.Empty(repo.GetClips());
        Assert.Null(repo.DeleteClip(12345));
    }

    [Fact]
    public void ImageFiles_AreTracked()
    {
        var repo = new SqliteRepository(Path.Combine(_sb.Root, "c2.db"));
        repo.AddClip(new ClipEntry { Kind = ClipKind.Image, ImageFile = "A.png", Hash = "i:a", IsPinned = true }, 5);
        repo.AddClip(new ClipEntry { Kind = ClipKind.Image, ImageFile = "B.png", Hash = "i:b" }, 5);
        // The same image again under a new file name: the duplicate file is reported for deletion.
        var (_, removed) = repo.AddClip(new ClipEntry { Kind = ClipKind.Image, ImageFile = "B2.png", Hash = "i:b" }, 5);
        Assert.Equal(new[] { "B2.png" }, removed);
        Assert.Equal(new[] { "A.png", "B.png" }, repo.GetClipImageFiles().OrderBy(f => f));
        Assert.Equal(new[] { "A.png" }, repo.GetPinnedClipImageFiles());
    }
}

/// <summary>Hooks, the clipboard listener and timers are released exactly once on every exit path.</summary>
public class ExitResourcesTests
{
    [Fact]
    public void ReleaseAll_RunsEveryRelease_Once_NewestFirst_EvenWhenOneFails()
    {
        var r = new ExitResources();
        var log = new List<string>();
        r.Register("mouse hook", () => log.Add("mouse"));
        r.Register("clipboard listener", () => throw new InvalidOperationException("boom"));
        r.Register("win event hook", () => log.Add("winevent"));
        Assert.Equal(3, r.Count);
        Assert.Equal(new[] { "mouse hook", "clipboard listener", "win event hook" }, r.Names);

        Assert.Equal(3, r.ReleaseAll());
        Assert.Equal(new[] { "winevent", "mouse" }, log);
        Assert.Equal(0, r.Count);
        Assert.Equal(0, r.ReleaseAll());
    }

    [Fact]
    public void DisposingAToken_ReleasesEarly_AndNeverAgain()
    {
        var r = new ExitResources();
        var calls = 0;
        var token = r.Register("hook", () => calls++);
        token.Dispose();
        token.Dispose();
        Assert.Equal((1, 0), (calls, r.Count));
        Assert.Equal(0, r.ReleaseAll());
        Assert.Equal(1, calls);
    }

    [Fact]
    public void ConcurrentExitPaths_ReleaseOnlyOnce()
    {
        // Normal shutdown on the UI thread racing the watchdog thread of the guarded exit.
        for (var round = 0; round < 50; round++)
        {
            var r = new ExitResources();
            var calls = new int[20];
            var tokens = Enumerable.Range(0, calls.Length).Select(i => r.Register("r" + i, () => Interlocked.Increment(ref calls[i]))).ToList();
            var start = new ManualResetEventSlim();
            var threads = new[]
            {
                new Thread(() => { start.Wait(); r.ReleaseAll(); }),
                new Thread(() => { start.Wait(); r.ReleaseAll(); }),
                new Thread(() => { start.Wait(); foreach (var t in tokens) t.Dispose(); }),
            };
            foreach (var t in threads) t.Start();
            start.Set();
            foreach (var t in threads) t.Join();
            Assert.All(calls, c => Assert.Equal(1, c));
        }
    }

    [Fact]
    public void SharedRegistry_IsASingleton() => Assert.Same(ExitResources.Shared, ExitResources.Shared);

    /// <summary>The 1.0.3 failure mode (WPF's shutdown throws): the guarded exit's full cleanup unhooks everything.</summary>
    [Fact]
    public void GuardedExit_ReleasesHooks_WhenTheShutdownFails()
    {
        var r = new ExitResources();
        var unhooked = new List<string>();
        r.Register("SetWinEventHook", () => unhooked.Add("winevent"));
        r.Register("WH_MOUSE_LL", () => unhooked.Add("mouse"));
        r.Register("AddClipboardFormatListener", () => unhooked.Add("clipboard"));
        var terminated = 0;
        var guard = new ExitGuard(
            shutdown: () => throw new FileNotFoundException("System.Diagnostics.Tracing"),
            cleanup: () => r.ReleaseAll(),
            emergencyCleanup: () => r.ReleaseAll(),
            terminate: () => terminated++,
            grace: TimeSpan.FromMinutes(5));
        Assert.True(guard.Request());
        Assert.Equal(new[] { "clipboard", "mouse", "winevent" }, unhooked);
        Assert.Equal(1, terminated);
    }

    /// <summary>A shutdown that never finishes: the watchdog thread releases the hooks before ending the process.</summary>
    [Fact]
    public void GuardedExit_Watchdog_ReleasesHooks_WhenTheShutdownHangs()
    {
        var r = new ExitResources();
        var released = new ManualResetEventSlim();
        var threadOfRelease = 0;
        r.Register("WH_MOUSE_LL", () =>
        {
            threadOfRelease = Environment.CurrentManagedThreadId;
            released.Set();
        });
        var done = new ManualResetEventSlim();
        var guard = new ExitGuard(() => { }, () => r.ReleaseAll(), () => r.ReleaseAll(), done.Set, TimeSpan.FromMilliseconds(50));
        Assert.True(guard.Request());
        Assert.True(done.Wait(TimeSpan.FromSeconds(5)));
        Assert.True(released.IsSet);
        Assert.NotEqual(Environment.CurrentManagedThreadId, threadOfRelease);
        Assert.Equal(0, r.Count);
    }
}

/// <summary>Double click recognition used by the low-level mouse hook.</summary>
public class DoubleClickTrackerTests
{
    [Fact]
    public void TwoPresses_CloseInTimeAndSpace_AreADoubleClick()
    {
        var t = new DoubleClickTracker(500, 4);
        Assert.False(t.OnButtonDown(100, 100, 1000));
        Assert.True(t.OnButtonDown(103, 97, 1400));
        // A third press starts over.
        Assert.False(t.OnButtonDown(103, 97, 1500));
    }

    [Fact]
    public void TooSlow_TooFar_OrInterrupted_IsNot()
    {
        var t = new DoubleClickTracker(500, 4);
        t.OnButtonDown(100, 100, 1000);
        Assert.False(t.OnButtonDown(100, 100, 1501));
        Assert.False(t.OnButtonDown(105, 100, 1600));
        t.OnButtonDown(200, 200, 3000);
        t.Reset();
        Assert.False(t.OnButtonDown(200, 200, 3100));
        // The press after a reset is a new first click.
        Assert.True(t.OnButtonDown(200, 200, 3200));
    }

    [Fact]
    public void TickCounterWrapAround_IsHandled()
    {
        var t = new DoubleClickTracker(500, 4);
        Assert.False(t.OnButtonDown(0, 0, uint.MaxValue - 100));
        Assert.True(t.OnButtonDown(1, 1, 200));
        Assert.False(new DoubleClickTracker(0).OnButtonDown(0, 0, 1));
    }
}
