using System.Net;
using System.Security.Cryptography;
using System.Text;
using DeskVault.Core.Updates;

namespace DeskVault.Core.Tests;

/// <summary>GitHub update checks: version order, the download allow-list, published hashes and executable checks.</summary>
public class UpdateTests : IDisposable
{
    private readonly Sandbox _sb = new();

    public void Dispose() => _sb.Dispose();

    private static SemVersion V(string s) => SemVersion.TryParse(s, out var v) ? v : throw new FormatException(s);

    [Theory]
    [InlineData("v1.1.0", "1.0.3")]
    [InlineData("1.0.10", "1.0.9")]
    [InlineData("2.0.0", "1.99.99")]
    [InlineData("1.1.0", "1.1.0-rc.1")]
    [InlineData("1.1.0-beta.2", "1.1.0-beta.1")]
    [InlineData("1.1.0-beta.10", "1.1.0-beta.2")]
    [InlineData("1.1.0-beta", "1.1.0-alpha")]
    [InlineData("1.1.0-alpha.1", "1.1.0-alpha")]
    [InlineData("1.1.0-alpha.beta", "1.1.0-alpha.1")]
    public void SemVer_Orders_AsSpecified(string newer, string older)
    {
        Assert.True(V(newer) > V(older));
        Assert.True(V(older) < V(newer));
    }

    [Fact]
    public void SemVer_ParsesAssemblyVersions_AndBuildMetadata()
    {
        Assert.Equal(V("1.0.3"), V("1.0.3.0"));
        Assert.Equal(0, V("1.1.0+abc123").CompareTo(V("1.1.0")));
        Assert.Equal(V("1.1.0"), V("1.1"));
        Assert.Equal("1.1.0-rc.1", V("V1.1.0-rc.1").ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("1")]
    [InlineData("1.x.0")]
    [InlineData("1.0.0-")]
    [InlineData("1.0.0-be ta")]
    [InlineData("-1.0.0")]
    [InlineData("1.0.0.0.0")]
    public void SemVer_RejectsGarbage(string text) => Assert.False(SemVersion.TryParse(text, out _));

    private static ReleaseInfo Release(string tag, bool draft = false, bool pre = false, string body = "", params ReleaseAsset[] assets) =>
        new(tag, tag, body, "https://github.com/Carinoasd/DeskVault/releases/tag/" + tag, draft, pre, assets);

    [Fact]
    public void OnlyNewerPublishedStableReleases_AreUpdates()
    {
        var current = V("1.1.0");
        Assert.True(UpdatePolicy.IsUpdate(Release("v1.1.1"), current));
        Assert.False(UpdatePolicy.IsUpdate(Release("v1.1.0"), current));
        Assert.False(UpdatePolicy.IsUpdate(Release("v1.0.3"), current));
        Assert.False(UpdatePolicy.IsUpdate(Release("v1.2.0", draft: true), current));
        Assert.False(UpdatePolicy.IsUpdate(Release("v1.2.0-beta.1"), current));
        Assert.True(UpdatePolicy.IsUpdate(Release("v1.2.0-beta.2"), V("1.2.0-beta.1")));
        Assert.False(UpdatePolicy.IsUpdate(Release("latest"), current));
    }

    [Theory]
    [InlineData("https://github.com/Carinoasd/DeskVault/releases/download/v1.1.0/DeskVault.exe", true)]
    [InlineData("https://github.com/carinoasd/deskvault/releases/download/v1.1.0/DeskVault.exe", true)]
    [InlineData("https://objects.githubusercontent.com/github-production-release-asset/1/2?x=y", true)]
    [InlineData("https://release-assets.githubusercontent.com/github-production-release-asset/1/2", true)]
    [InlineData("http://github.com/Carinoasd/DeskVault/releases/download/v1.1.0/DeskVault.exe", false)]
    [InlineData("https://github.com/Someone/DeskVault/releases/download/v1.1.0/DeskVault.exe", false)]
    [InlineData("https://github.com/Carinoasd/DeskVault/archive/refs/tags/v1.1.0.zip", false)]
    [InlineData("https://github.com/Carinoasd/DeskVault-evil/releases/download/v1/DeskVault.exe", false)]
    [InlineData("https://api.github.com/repos/Carinoasd/DeskVault/releases/assets/1", false)]
    [InlineData("https://github.com.evil.example/Carinoasd/DeskVault/releases/download/v1/DeskVault.exe", false)]
    [InlineData("https://objects.githubusercontent.com.evil.example/x", false)]
    [InlineData("https://evil.example/objects.githubusercontent.com/x", false)]
    [InlineData("https://user:pw@github.com/Carinoasd/DeskVault/releases/download/v1/DeskVault.exe", false)]
    [InlineData("https://github.com:8443/Carinoasd/DeskVault/releases/download/v1/DeskVault.exe", false)]
    [InlineData("file:///C:/DeskVault.exe", false)]
    public void DownloadAllowList(string url, bool allowed) => Assert.Equal(allowed, UpdatePolicy.IsAllowedDownloadUri(new Uri(url)));

    /// <summary>The address taken from the release data must be github.com itself; GitHub's download hosts only as its redirect targets.</summary>
    [Theory]
    [InlineData("https://github.com/Carinoasd/DeskVault/releases/download/v1.1.0/DeskVault.exe", true)]
    [InlineData("https://objects.githubusercontent.com/github-production-release-asset/1/2?x=y", false)]
    [InlineData("https://release-assets.githubusercontent.com/github-production-release-asset/1/2", false)]
    [InlineData("https://github.com/Someone/DeskVault/releases/download/v1.1.0/DeskVault.exe", false)]
    public void InitialDownloadAddress_IsGitHubItself(string url, bool allowed) =>
        Assert.Equal(allowed, UpdatePolicy.IsAllowedInitialDownloadUri(new Uri(url)));

    [Fact]
    public void ReleasePage_IsOnlyOurs()
    {
        Assert.True(UpdatePolicy.IsAllowedPageUri(new Uri("https://github.com/Carinoasd/DeskVault/releases/tag/v1.1.0")));
        Assert.False(UpdatePolicy.IsAllowedPageUri(new Uri("https://evil.example/Carinoasd/DeskVault/releases")));
        Assert.Equal(UpdatePolicy.ReleasesPage, UpdatePolicy.PageFor(new ReleaseInfo("v9", "", "", "javascript:alert(1)", false, false, Array.Empty<ReleaseAsset>())));
    }

    private const string HashA = "DCEB216F1A9BF623FF95AD991746E127BB601E5CCDF1A1B8A94EC12A9EBEA937";
    private const string HashB = "0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF0123456789ABCDEF";

    private static ReleaseAsset Exe(string? digest = null) =>
        new("DeskVault.exe", "https://github.com/Carinoasd/DeskVault/releases/download/v1.1.0/DeskVault.exe", 70_000_000, digest);

    [Fact]
    public void ExpectedHash_FromDigest_Sums_OrNotes()
    {
        Assert.Equal(HashA, UpdatePolicy.ResolveExpectedHash(Release("v1"), Exe("sha256:" + HashA.ToLowerInvariant()), null).Sha256);
        Assert.Equal(HashA, UpdatePolicy.ResolveExpectedHash(Release("v1"), Exe(), $"{HashA.ToLowerInvariant()}  DeskVault.exe\n{HashB}  other.zip").Sha256);
        Assert.Equal(HashA, UpdatePolicy.ResolveExpectedHash(Release("v1"), Exe(), $"{HashA} *DeskVault.exe").Sha256);
        // The 1.0.3 release notes: a single SHA-256 line that does not repeat the file name.
        var notes = "## 下載\n- `DeskVault.exe`：免安裝單一檔案\n- SHA-256：`" + HashA + "`\n";
        Assert.Equal(HashA, UpdatePolicy.ResolveExpectedHash(Release("v1", body: notes), Exe(), null).Sha256);
        // Digest, sums and notes agreeing is fine.
        Assert.Equal(HashA, UpdatePolicy.ResolveExpectedHash(Release("v1", body: notes), Exe("sha256:" + HashA), $"{HashA}  DeskVault.exe").Sha256);
    }

    /// <summary>
    /// The release workflow's notes, SHA256SUMS.txt line and GitHub's asset digest name one hash the updater accepts:
    /// the notes template is read from .github/workflows/release.yml and filled in like the workflow does.
    /// </summary>
    [Fact]
    public void ReleaseWorkflow_PublishesAHashTheUpdaterAccepts()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var yml = File.ReadAllText(Path.Combine(root, ".github", "workflows", "release.yml")).Replace("\r\n", "\n");
        var start = yml.IndexOf("$notes = @\"\n", StringComparison.Ordinal);
        var end = yml.IndexOf("\"@", start + 12, StringComparison.Ordinal);
        Assert.True(start > 0 && end > start, "release.yml builds the notes in a here-string");
        var lines = yml[(start + 12)..end].Split('\n').Select(l => l.Trim());
        var notes = string.Join("\n", lines)
            .Replace("``$env:SHA256``", "`" + HashA + "`")
            .Replace("${{ github.repository }}", "Carinoasd/DeskVault")
            .Replace("$tag", "v1.1.0");
        Assert.Contains(HashA, notes);
        Assert.Contains("Set-Content -Path out/SHA256SUMS.txt -Value \"$hash  DeskVault.exe\"", yml);
        var release = Release("v1.1.0", body: notes);
        Assert.Equal(HashA, UpdatePolicy.ResolveExpectedHash(release, Exe(), null).Sha256);
        Assert.Equal(HashA, UpdatePolicy.ResolveExpectedHash(release, Exe("sha256:" + HashA.ToLowerInvariant()), $"{HashA}  DeskVault.exe").Sha256);
    }

    [Fact]
    public void ExpectedHash_MissingOrConflicting_BlocksTheInstall()
    {
        var none = UpdatePolicy.ResolveExpectedHash(Release("v1", body: "no hash here"), Exe(), null);
        Assert.Equal((null, false), (none.Sha256, none.Conflict));
        var twoInNotes = UpdatePolicy.ResolveExpectedHash(Release("v1", body: $"{HashA}\n{HashB}"), Exe(), null);
        Assert.Null(twoInNotes.Sha256);
        var conflict = UpdatePolicy.ResolveExpectedHash(Release("v1", body: "SHA-256: " + HashB), Exe("sha256:" + HashA), null);
        Assert.Equal((null, true), (conflict.Sha256, conflict.Conflict));
        Assert.Null(UpdatePolicy.ResolveExpectedHash(Release("v1"), Exe("md5:abc"), $"{HashA}  OtherFile.exe").Sha256);
    }

    /// <summary>Bytes of a minimal 64-bit PE file of the given size.</summary>
    internal static byte[] FakePe(int size = 2 * 1024 * 1024, ushort machine = 0x8664)
    {
        var b = new byte[size];
        new Random(7).NextBytes(b);
        b[0] = (byte)'M';
        b[1] = (byte)'Z';
        BitConverter.GetBytes(0x80).CopyTo(b, 0x3C);
        b[0x80] = (byte)'P';
        b[0x81] = (byte)'E';
        b[0x82] = 0;
        b[0x83] = 0;
        BitConverter.GetBytes(machine).CopyTo(b, 0x84);
        return b;
    }

    [Fact]
    public void ExecutableCheck()
    {
        bool Check(byte[] bytes) => UpdatePolicy.LooksLikeWindowsExe(new MemoryStream(bytes), bytes.Length);
        Assert.True(Check(FakePe()));
        Assert.False(Check(FakePe(machine: 0x014C)));
        var noMz = FakePe();
        noMz[0] = (byte)'Z';
        Assert.False(Check(noMz));
        var badOffset = FakePe();
        BitConverter.GetBytes(int.MaxValue).CopyTo(badOffset, 0x3C);
        Assert.False(Check(badOffset));
        Assert.False(Check(FakePe(size: 4096)));
        Assert.False(Check(Encoding.UTF8.GetBytes("<html>not found</html>")));
    }

    [Fact]
    public void DailyCheck()
    {
        var now = new DateTime(2026, 11, 29, 9, 0, 0);
        Assert.True(UpdatePolicy.IsCheckDue(null, now));
        Assert.False(UpdatePolicy.IsCheckDue(now.AddHours(-8), now));
        Assert.True(UpdatePolicy.IsCheckDue(now.AddHours(-10), now));
        Assert.True(UpdatePolicy.IsCheckDue(now.AddDays(2), now));
    }

    [Fact]
    public void ReleaseJson_IsParsed()
    {
        const string json = """
        {"tag_name":"v1.1.0","name":"DeskVault 1.1.0","body":"notes","html_url":"https://github.com/Carinoasd/DeskVault/releases/tag/v1.1.0",
         "draft":false,"prerelease":false,"assets":[{"name":"DeskVault.exe","size":70864837,"digest":"sha256:abc",
         "browser_download_url":"https://github.com/Carinoasd/DeskVault/releases/download/v1.1.0/DeskVault.exe"},{"name":"SHA256SUMS.txt","size":90,
         "browser_download_url":"https://github.com/Carinoasd/DeskVault/releases/download/v1.1.0/SHA256SUMS.txt"}],"unknown":{"x":1}}
        """;
        var r = ReleaseInfo.Parse(json);
        Assert.Equal((V("1.1.0"), "notes", false), (r.Version!.Value, r.Body, r.Draft));
        Assert.Equal(70864837, UpdatePolicy.PickAsset(r)!.Size);
        Assert.Equal("sha256:abc", UpdatePolicy.PickAsset(r)!.Digest);
        Assert.NotNull(UpdatePolicy.ChecksumAsset(r));
        Assert.Equal("a\nb", UpdatePolicy.NotesSummary("a\r\n\r\nb\n"));
    }

    // ------------------------------------------------------------------ HTTP client with a fake GitHub

    private sealed class FakeGitHub : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;
        public FakeGitHub(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;
        public List<Uri> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(_respond(request));
        }
    }

    private static HttpResponseMessage Redirect(string to)
    {
        var r = new HttpResponseMessage(HttpStatusCode.Found);
        r.Headers.Location = new Uri(to);
        return r;
    }

    private static HttpResponseMessage Ok(byte[] body) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };

    [Fact]
    public async Task LatestRelease_SendsAUserAgent_AndHandlesNoRelease()
    {
        string? agent = null;
        using var handler = new FakeGitHub(req =>
        {
            agent = req.Headers.UserAgent.ToString();
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        using var client = new UpdateClient("1.1.0", handler);
        Assert.Null(await client.GetLatestReleaseAsync());
        Assert.Contains("DeskVault/1.1.0", agent);
        Assert.Equal(UpdatePolicy.LatestReleaseApi, handler.Requests.Single());
    }

    [Fact]
    public async Task Download_FollowsGitHubRedirects_AndVerifies()
    {
        var exe = FakePe();
        var hash = Convert.ToHexString(SHA256.HashData(exe));
        using var handler = new FakeGitHub(req => req.RequestUri!.Host == "github.com"
            ? Redirect("https://release-assets.githubusercontent.com/github-production-release-asset/1/2?sig=x")
            : Ok(exe));
        using var client = new UpdateClient("1.1.0", handler);
        var target = _sb.Dir("updates");
        var file = await client.DownloadVerifiedAsync(Exe(), hash, target);
        Assert.Equal(exe, File.ReadAllBytes(file));
        Assert.Equal(2, handler.Requests.Count);
        Assert.Single(Directory.GetFiles(target));
    }

    [Fact]
    public async Task Download_RedirectToAnotherHost_IsRefused()
    {
        var exe = FakePe();
        using var handler = new FakeGitHub(req => req.RequestUri!.Host == "github.com" ? Redirect("https://evil.example/DeskVault.exe") : Ok(exe));
        using var client = new UpdateClient("1.1.0", handler);
        var target = _sb.Dir("updates2");
        await Assert.ThrowsAsync<UpdateSecurityException>(() => client.DownloadVerifiedAsync(Exe(), Convert.ToHexString(SHA256.HashData(exe)), target));
        Assert.DoesNotContain(handler.Requests, u => u.Host == "evil.example");
        Assert.Empty(Directory.GetFiles(target));
    }

    [Fact]
    public async Task Download_WithTheWrongHash_OrNotAnExe_IsDeleted()
    {
        var exe = FakePe();
        using var handler = new FakeGitHub(_ => Ok(exe));
        using var client = new UpdateClient("1.1.0", handler);
        var target = _sb.Dir("updates3");
        await Assert.ThrowsAsync<UpdateSecurityException>(() => client.DownloadVerifiedAsync(Exe(), HashB, target));
        Assert.Empty(Directory.GetFiles(target));

        var notExe = Encoding.UTF8.GetBytes(new string('x', 2 * 1024 * 1024));
        using var handler2 = new FakeGitHub(_ => Ok(notExe));
        using var client2 = new UpdateClient("1.1.0", handler2);
        await Assert.ThrowsAsync<UpdateSecurityException>(() => client2.DownloadVerifiedAsync(Exe(), Convert.ToHexString(SHA256.HashData(notExe)), target));
        Assert.Empty(Directory.GetFiles(target));

        await Assert.ThrowsAsync<UpdateSecurityException>(() => client2.DownloadVerifiedAsync(Exe(), "", target));
        var foreign = Exe() with { DownloadUrl = "https://evil.example/DeskVault.exe" };
        await Assert.ThrowsAsync<UpdateSecurityException>(() => client2.DownloadVerifiedAsync(foreign, HashA, target));
    }

    [Fact]
    public async Task Download_StartingOnACdnHost_IsRefusedBeforeAnyRequest()
    {
        var exe = FakePe();
        using var handler = new FakeGitHub(_ => Ok(exe));
        using var client = new UpdateClient("1.1.0", handler);
        var cdn = Exe() with { DownloadUrl = "https://objects.githubusercontent.com/github-production-release-asset/1/2" };
        await Assert.ThrowsAsync<UpdateSecurityException>(() => client.DownloadVerifiedAsync(cdn, Convert.ToHexString(SHA256.HashData(exe)), _sb.Dir("updates4")));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public void UpdateScript_IsAscii_AndTakesEveryPathFromTheEnvironment()
    {
        var script = UpdateScript.Content;
        Assert.All(script, c => Assert.True(c < 128, "non-ASCII character in the script"));
        Assert.Contains("\r\n", script);
        foreach (var v in UpdateScript.Variables) Assert.Contains("%" + v + "%", script);
        Assert.DoesNotMatch(@"[A-Za-z]:\\", script);
        // The old exe is restored on every failure after the backup was made, and checked again: if even that fails
        // nothing is started.
        Assert.Contains("copy /Y \"%DV_BACKUP%\" \"%DV_TARGET%\" >nul\r\n\"%DV_SYS%\\fc.exe\" /B \"%DV_BACKUP%\" \"%DV_TARGET%\" >nul || goto norollback", script);
        Assert.Contains(":norollback\r\n> \"%DV_RESULT%\" echo " + UpdateScript.RollbackFailed + "\r\nexit /b 3", script);
        // Every external tool comes from the system folder, never through PATH or the current folder.
        Assert.DoesNotMatch(@"(?im)(^|[\s|(""'])(tasklist|find|ping|certutil|fc|cmd)(\.exe)?[\s""]", script);
        foreach (var tool in new[] { "tasklist.exe", "find.exe", "PING.EXE", "certutil.exe", "fc.exe" }) Assert.Contains("\"%DV_SYS%\\" + tool + "\"", script);

        var env = UpdateScript.Environment(42, @"C:\Apps\DeskVault.exe", @"C:\Users\使用者\AppData\Local\DeskVault\updates\new.exe",
            @"C:\Apps\DeskVault.bak.exe", "abc", @"C:\x\last-update.txt", @"C:\Windows\System32\");
        Assert.Equal(("42", "ABC", @"C:\Windows\System32"), (env["DV_PID"], env["DV_SHA256"], env["DV_SYS"]));
        Assert.Equal(UpdateScript.Variables.OrderBy(v => v), env.Keys.OrderBy(k => k));

        var result = Path.Combine(_sb.Root, UpdateScript.ResultFileName);
        Assert.Null(UpdateScript.ReadResult(result));
        File.WriteAllText(result, "ok\r\n");
        Assert.True(UpdateScript.ReadResult(result)!.Value.Succeeded);
        File.WriteAllText(result, "failed: hash\r\n");
        Assert.Equal((false, "failed: hash"), UpdateScript.ReadResult(result)!.Value);
    }
}
