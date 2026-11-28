using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;

namespace DeskVault.Core.Updates;

/// <summary>An update source that breaks a security rule (host, size, hash, file type). Never retried.</summary>
public sealed class UpdateSecurityException : Exception
{
    public UpdateSecurityException(string message) : base(message) { }
}

/// <summary>
/// Talks to GitHub over HTTPS only: the latest-release API (10 s timeout) and the release download, with every redirect
/// followed by hand and checked against <see cref="UpdatePolicy.IsAllowedDownloadUri"/>.
/// </summary>
public sealed class UpdateClient : IDisposable
{
    public const int MaxRedirects = 5;
    private const long MaxApiResponse = 1024 * 1024;
    private readonly HttpClient _api;
    private readonly HttpClient _download;

    /// <param name="handler">Test seam; the real handler never follows redirects on its own.</param>
    public UpdateClient(string currentVersion, HttpMessageHandler? handler = null)
    {
        var h = handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.All };
        _api = new HttpClient(h, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(10) };
        _download = new HttpClient(h, disposeHandler: handler == null) { Timeout = Timeout.InfiniteTimeSpan };
        foreach (var c in new[] { _api, _download })
        {
            c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("DeskVault", string.IsNullOrWhiteSpace(currentVersion) ? "1.0" : currentVersion));
            c.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("(+https://github.com/Carinoasd/DeskVault)"));
        }
        _api.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        _api.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
    }

    /// <returns>Null when the repository has no published release yet.</returns>
    public async Task<ReleaseInfo?> GetLatestReleaseAsync(CancellationToken cancel = default)
    {
        using var response = await _api.GetAsync(UpdatePolicy.LatestReleaseApi, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound) return null;
        response.EnsureSuccessStatusCode();
        var json = await ReadBoundedStringAsync(response, MaxApiResponse, cancel).ConfigureAwait(false);
        return ReleaseInfo.Parse(json);
    }

    /// <summary>SHA256SUMS.txt (small text file) through the same checked download path.</summary>
    public async Task<string?> GetChecksumFileAsync(ReleaseAsset asset, CancellationToken cancel = default)
    {
        if (asset.Size > UpdatePolicy.MaxChecksumFileSize) return null;
        using var response = await SendCheckedAsync(asset.DownloadUrl, cancel).ConfigureAwait(false);
        return await ReadBoundedStringAsync(response, UpdatePolicy.MaxChecksumFileSize, cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// Downloads <paramref name="asset"/> into <paramref name="targetDir"/>, refusing anything that does not match
    /// <paramref name="expectedSha256"/> exactly or is not a 64-bit Windows executable. Returns the verified file.
    /// </summary>
    public async Task<string> DownloadVerifiedAsync(ReleaseAsset asset, string expectedSha256, string targetDir, IProgress<double>? progress = null,
        CancellationToken cancel = default)
    {
        if (string.IsNullOrWhiteSpace(expectedSha256) || expectedSha256.Length != 64) throw new UpdateSecurityException("No published SHA-256 for this download.");
        if (asset.Size > UpdatePolicy.MaxExeSize) throw new UpdateSecurityException("The download is larger than allowed.");
        Directory.CreateDirectory(targetDir);
        var partial = Path.Combine(targetDir, "download-" + Guid.NewGuid().ToString("N") + ".partial");
        try
        {
            using var response = await SendCheckedAsync(asset.DownloadUrl, cancel).ConfigureAwait(false);
            var declared = response.Content.Headers.ContentLength;
            if (declared is > UpdatePolicy.MaxExeSize) throw new UpdateSecurityException("The download is larger than allowed.");
            string actual;
            long total = 0;
            await using (var input = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false))
            await using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
            {
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[81920];
                int read;
                while ((read = await input.ReadAsync(buffer, cancel).ConfigureAwait(false)) > 0)
                {
                    total += read;
                    if (total > UpdatePolicy.MaxExeSize) throw new UpdateSecurityException("The download is larger than allowed.");
                    sha.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), cancel).ConfigureAwait(false);
                    var expectedLength = declared ?? (asset.Size > 0 ? asset.Size : 0);
                    if (expectedLength > 0) progress?.Report(Math.Min(1, (double)total / expectedLength));
                }
                actual = Convert.ToHexString(sha.GetHashAndReset());
            }
            if (!string.Equals(actual, expectedSha256, StringComparison.OrdinalIgnoreCase))
                throw new UpdateSecurityException("SHA-256 does not match the published value.");
            await using (var check = File.OpenRead(partial))
                if (!UpdatePolicy.LooksLikeWindowsExe(check, total)) throw new UpdateSecurityException("The download is not a 64-bit Windows executable.");
            var final = Path.Combine(targetDir, "DeskVault-update-" + actual[..12] + ".exe");
            File.Move(partial, final, overwrite: true);
            return final;
        }
        finally
        {
            if (File.Exists(partial)) File.Delete(partial);
        }
    }

    /// <summary>GET with redirects followed by hand: every hop must pass the download allow-list.</summary>
    private async Task<HttpResponseMessage> SendCheckedAsync(string url, CancellationToken cancel)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || !UpdatePolicy.IsAllowedInitialDownloadUri(uri))
            throw new UpdateSecurityException("Download address is not an official GitHub release link: " + url);
        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            var response = await _download.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancel).ConfigureAwait(false);
            if ((int)response.StatusCode is >= 300 and < 400)
            {
                var location = response.Headers.Location;
                response.Dispose();
                if (location == null) throw new UpdateSecurityException("Redirect without a target.");
                var next = location.IsAbsoluteUri ? location : new Uri(uri, location);
                if (!UpdatePolicy.IsAllowedDownloadUri(next)) throw new UpdateSecurityException("Redirected to a host that is not GitHub: " + next.Host);
                uri = next;
                continue;
            }
            if (!response.IsSuccessStatusCode)
            {
                var code = response.StatusCode;
                response.Dispose();
                throw new HttpRequestException("Download failed: " + (int)code, null, code);
            }
            return response;
        }
        throw new UpdateSecurityException("Too many redirects.");
    }

    private static async Task<string> ReadBoundedStringAsync(HttpResponseMessage response, long max, CancellationToken cancel)
    {
        if (response.Content.Headers.ContentLength is { } len && len > max) throw new UpdateSecurityException("Response is too large.");
        await using var stream = await response.Content.ReadAsStreamAsync(cancel).ConfigureAwait(false);
        using var ms = new MemoryStream();
        var buffer = new byte[16384];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancel).ConfigureAwait(false)) > 0)
        {
            if (ms.Length + read > max) throw new UpdateSecurityException("Response is too large.");
            ms.Write(buffer, 0, read);
        }
        return Encoding.UTF8.GetString(ms.ToArray());
    }

    public void Dispose()
    {
        _api.Dispose();
        _download.Dispose();
    }
}
