using System.Text.Json;
using System.Text.RegularExpressions;

namespace DeskVault.Core.Updates;

public sealed record ReleaseAsset(string Name, string DownloadUrl, long Size, string? Digest);

public sealed record ReleaseInfo(string TagName, string Name, string Body, string HtmlUrl, bool Draft, bool PreRelease, IReadOnlyList<ReleaseAsset> Assets)
{
    public SemVersion? Version => SemVersion.TryParse(TagName, out var v) ? v : null;

    /// <summary>GitHub's /releases/latest JSON (unknown fields ignored).</summary>
    public static ReleaseInfo Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        string S(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
        bool B(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
        var assets = new List<ReleaseAsset>();
        if (root.TryGetProperty("assets", out var list) && list.ValueKind == JsonValueKind.Array)
        {
            foreach (var a in list.EnumerateArray())
            {
                var size = a.TryGetProperty("size", out var sz) && sz.TryGetInt64(out var n) ? n : 0;
                var digest = S(a, "digest");
                assets.Add(new ReleaseAsset(S(a, "name"), S(a, "browser_download_url"), size, digest.Length > 0 ? digest : null));
            }
        }
        return new ReleaseInfo(S(root, "tag_name"), S(root, "name"), S(root, "body"), S(root, "html_url"), B(root, "draft"), B(root, "prerelease"), assets);
    }
}

/// <summary>Everything the updater is allowed to trust, in one place.</summary>
public static class UpdatePolicy
{
    public const string Owner = "Carinoasd";
    public const string Repository = "DeskVault";
    public static readonly Uri LatestReleaseApi = new("https://api.github.com/repos/Carinoasd/DeskVault/releases/latest");
    public static readonly Uri ReleasesPage = new("https://github.com/Carinoasd/DeskVault/releases");
    public const string AssetName = "DeskVault.exe";
    public const string ChecksumAssetName = "SHA256SUMS.txt";
    public const long MinExeSize = 1024 * 1024;
    public const long MaxExeSize = 400L * 1024 * 1024;
    public const long MaxChecksumFileSize = 64 * 1024;
    /// <summary>Hosts GitHub redirects release downloads to.</summary>
    public static readonly IReadOnlyList<string> RedirectHosts = new[] { "objects.githubusercontent.com", "release-assets.githubusercontent.com" };

    private static readonly string DownloadPrefix = $"/{Owner}/{Repository}/releases/download/";
    private static readonly Regex HexRegex = new(@"(?<![0-9A-Fa-f])[0-9A-Fa-f]{64}(?![0-9A-Fa-f])", RegexOptions.Compiled);

    /// <summary>
    /// https only, default port, no credentials, and either github.com/Carinoasd/DeskVault/releases/download/… or one of
    /// GitHub's release download hosts. Every redirect hop is checked with this, too.
    /// </summary>
    public static bool IsAllowedDownloadUri(Uri? uri)
    {
        if (!IsPlainHttps(uri)) return false;
        var host = uri!.IdnHost.ToLowerInvariant();
        if (host == "github.com") return uri.AbsolutePath.StartsWith(DownloadPrefix, StringComparison.OrdinalIgnoreCase);
        return RedirectHosts.Contains(host);
    }

    /// <summary>
    /// Where a download starts: DeskVault's own release link on github.com only. GitHub's download hosts are accepted
    /// solely as targets of github.com's redirects, never as the address taken from the release data.
    /// </summary>
    public static bool IsAllowedInitialDownloadUri(Uri? uri) =>
        IsAllowedDownloadUri(uri) && uri!.IdnHost.Equals("github.com", StringComparison.OrdinalIgnoreCase);

    /// <summary>The release page opened in the browser: only DeskVault's own releases on github.com.</summary>
    public static bool IsAllowedPageUri(Uri? uri) =>
        IsPlainHttps(uri) && uri!.IdnHost.Equals("github.com", StringComparison.OrdinalIgnoreCase)
                          && uri.AbsolutePath.StartsWith($"/{Owner}/{Repository}/releases", StringComparison.OrdinalIgnoreCase);

    private static bool IsPlainHttps(Uri? uri) =>
        uri is { IsAbsoluteUri: true } && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo);

    /// <summary>The page to open for a release (falls back to the releases list).</summary>
    public static Uri PageFor(ReleaseInfo release) =>
        Uri.TryCreate(release.HtmlUrl, UriKind.Absolute, out var u) && IsAllowedPageUri(u) ? u : ReleasesPage;

    /// <summary>The portable DeskVault.exe of a release (the exact name first, otherwise another DeskVault*.exe).</summary>
    public static ReleaseAsset? PickAsset(ReleaseInfo release) =>
        release.Assets.FirstOrDefault(a => a.Name.Equals(AssetName, StringComparison.OrdinalIgnoreCase))
        ?? release.Assets.FirstOrDefault(a => a.Name.StartsWith("DeskVault", StringComparison.OrdinalIgnoreCase)
                                              && a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));

    public static ReleaseAsset? ChecksumAsset(ReleaseInfo release) =>
        release.Assets.FirstOrDefault(a => a.Name.Equals(ChecksumAssetName, StringComparison.OrdinalIgnoreCase));

    public readonly record struct ExpectedHash(string? Sha256, bool Conflict);

    /// <summary>
    /// Collects the SHA-256 the release publishes for <paramref name="asset"/>: GitHub's asset digest, SHA256SUMS.txt and
    /// the release notes (a line naming the asset, or the only hash in the notes). All sources must agree; a release
    /// without any hash, or with conflicting ones, is never installed automatically.
    /// </summary>
    public static ExpectedHash ResolveExpectedHash(ReleaseInfo release, ReleaseAsset asset, string? checksumFile)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (asset.Digest is { } digest && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
        {
            var hex = digest["sha256:".Length..];
            if (HexRegex.IsMatch(hex) && hex.Length == 64) found.Add(hex);
        }
        if (!string.IsNullOrEmpty(checksumFile))
            foreach (var h in HashesForName(checksumFile, asset.Name, allowSingle: false)) found.Add(h);
        if (!string.IsNullOrEmpty(release.Body))
            foreach (var h in HashesForName(release.Body, asset.Name, allowSingle: true)) found.Add(h);
        return found.Count switch
        {
            0 => new ExpectedHash(null, false),
            1 => new ExpectedHash(found.First().ToUpperInvariant(), false),
            _ => new ExpectedHash(null, true),
        };
    }

    private static IEnumerable<string> HashesForName(string text, string assetName, bool allowSingle)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var named = lines.Where(l => l.Contains(assetName, StringComparison.OrdinalIgnoreCase))
            .SelectMany(l => HexRegex.Matches(l).Select(m => m.Value)).ToList();
        if (named.Count > 0) return named;
        if (!allowSingle) return Array.Empty<string>();
        var all = HexRegex.Matches(text).Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return all.Count == 1 ? all : Array.Empty<string>();
    }

    /// <summary>A 64-bit Windows executable: "MZ", a PE header at e_lfanew, machine AMD64, and a plausible size.</summary>
    public static bool LooksLikeWindowsExe(Stream stream, long length)
    {
        if (length < MinExeSize || length > MaxExeSize) return false;
        var header = new byte[64];
        stream.Position = 0;
        if (stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false) < header.Length) return false;
        if (header[0] != (byte)'M' || header[1] != (byte)'Z') return false;
        var peOffset = BitConverter.ToInt32(header, 0x3C);
        if (peOffset < 64 || peOffset > 4096 || peOffset + 6 > length) return false;
        stream.Position = peOffset;
        var pe = new byte[6];
        if (stream.ReadAtLeast(pe, pe.Length, throwOnEndOfStream: false) < pe.Length) return false;
        stream.Position = 0;
        return pe[0] == (byte)'P' && pe[1] == (byte)'E' && pe[2] == 0 && pe[3] == 0 && BitConverter.ToUInt16(pe, 4) == 0x8664;
    }

    /// <summary>"At most once a day": a check is due on a new calendar day (or after the clock went backwards).</summary>
    public static bool IsCheckDue(DateTime? lastCheck, DateTime now) =>
        lastCheck is not { } last || now.Date > last.Date || now < last;

    /// <summary>A newer, published, non-draft release (pre-releases only when the running version is one too).</summary>
    public static bool IsUpdate(ReleaseInfo release, SemVersion current) =>
        !release.Draft && release.Version is { } v && v > current && (!v.IsPreRelease || current.IsPreRelease);

    /// <summary>First lines of the release notes for the update dialog.</summary>
    public static string NotesSummary(string? body, int maxLines = 12, int maxChars = 900)
    {
        if (string.IsNullOrWhiteSpace(body)) return "";
        var lines = body.Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0).Take(maxLines);
        var text = string.Join("\n", lines);
        return text.Length > maxChars ? text[..maxChars].TrimEnd() + "…" : text;
    }
}
