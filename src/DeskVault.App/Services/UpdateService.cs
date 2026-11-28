using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows.Threading;
using DeskVault.App.Views;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Updates;

namespace DeskVault.App.Services;

/// <summary>
/// GitHub Releases update check (HTTPS only, 10 s timeout, at most once a day when automatic) and the safe self
/// update: the download must come from DeskVault's GitHub releases, match the published SHA-256 and be a 64-bit
/// Windows executable; the swap runs in a helper script after the guarded exit and restores the old exe on failure.
/// </summary>
public sealed class UpdateService : IDisposable
{
    private readonly DispatcherTimer _startupCheck = new() { Interval = TimeSpan.FromSeconds(20) };
    private bool _checking;

    public UpdateService()
    {
        _startupCheck.Tick += async (_, _) =>
        {
            _startupCheck.Stop();
            await CheckAsync(manual: false);
        };
    }

    public static SemVersion CurrentVersion =>
        SemVersion.TryParse(typeof(UpdateService).Assembly.GetName().Version?.ToString(3), out var v) ? v : new SemVersion(0, 0, 0);

    /// <summary>
    /// Only the published single-file DeskVault.exe replaces itself: never a sandboxed run (tests, screenshots) and
    /// never a development build running from its bin folder.
    /// </summary>
    public static bool CanSelfUpdate =>
        !DataPaths.IsSandboxed
        && Environment.ProcessPath is { } p && p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
        // A development build runs next to its DeskVault.dll; the published single file has none.
        && !File.Exists(Path.Combine(AppContext.BaseDirectory, "DeskVault.dll"));

    public void Start()
    {
        ReportPreviousUpdate();
        CleanDownloads();
        var s = AppHost.Current.Settings;
        if (s.AutoCheckUpdates && !DataPaths.IsSandboxed && UpdatePolicy.IsCheckDue(s.LastUpdateCheck, DateTime.Now)) _startupCheck.Start();
    }

    /// <param name="manual">The "Check for updates" button: also reports "up to date" and errors.</param>
    public async Task CheckAsync(bool manual)
    {
        if (_checking) return;
        _checking = true;
        try
        {
            using var client = new UpdateClient(CurrentVersion.ToString());
            var release = await client.GetLatestReleaseAsync();
            AppHost.Current.Settings.LastUpdateCheck = DateTime.Now;
            AppHost.Current.SaveSettings();
            if (release == null || !UpdatePolicy.IsUpdate(release, CurrentVersion))
            {
                if (manual) ToastService.ShowInfo(Loc.T("S.Update.Latest"), Loc.F("S.Update.Current", CurrentVersion));
                return;
            }
            if (manual)
            {
                UpdateDialog.ShowFor(release);
                return;
            }
            ToastService.Show(Loc.F("S.Update.Available", release.Version), UpdatePolicy.NotesSummary(release.Body, 2, 120),
                new[] { new ToastAction(Loc.T("S.Update.View"), () => UpdateDialog.ShowFor(release), true) }, TimeSpan.FromSeconds(12));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or UpdateSecurityException or JsonException or IOException)
        {
            AppLogger.Warn("Update check failed", ex);
            if (manual) ToastService.ShowInfo(Loc.T("S.Update.CheckFailed"), ex.Message);
        }
        finally
        {
            _checking = false;
        }
    }

    /// <summary>
    /// Downloads and verifies the release, then hands over to the helper script and exits. Throws
    /// <see cref="UpdateSecurityException"/> when the release offers no verifiable download.
    /// </summary>
    public static async Task InstallAsync(ReleaseInfo release, IProgress<double> progress, CancellationToken cancel)
    {
        if (!CanSelfUpdate) throw new UpdateSecurityException(Loc.T("S.Update.ManualOnly"));
        var asset = UpdatePolicy.PickAsset(release) ?? throw new UpdateSecurityException(Loc.T("S.Update.NoAsset"));
        using var client = new UpdateClient(CurrentVersion.ToString());
        string? sums = null;
        if (UpdatePolicy.ChecksumAsset(release) is { } sumsAsset) sums = await client.GetChecksumFileAsync(sumsAsset, cancel);
        var expected = UpdatePolicy.ResolveExpectedHash(release, asset, sums);
        if (expected.Sha256 == null) throw new UpdateSecurityException(Loc.T(expected.Conflict ? "S.Update.HashConflict" : "S.Update.NoHash"));
        var file = await client.DownloadVerifiedAsync(asset, expected.Sha256, DataPaths.UpdatesDir, progress, cancel);
        StartSwap(file, expected.Sha256);
    }

    /// <summary>Writes the ASCII helper script, passes every path through the environment, starts it hidden and exits.</summary>
    private static void StartSwap(string newExe, string sha256)
    {
        var dir = DataPaths.UpdatesDir;
        var script = Path.Combine(dir, UpdateScript.FileName);
        File.WriteAllText(script, UpdateScript.Content, Encoding.ASCII);
        var target = Environment.ProcessPath!;
        var backup = Path.Combine(dir, $"DeskVault-{CurrentVersion}.bak.exe");
        var result = Path.Combine(dir, UpdateScript.ResultFileName);
        // cmd.exe by its full path in the system folder: never one found through the working folder or PATH.
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = dir,
            Arguments = "/d /s /c \"\"" + script + "\"\"",
        };
        foreach (var (key, value) in UpdateScript.Environment(Environment.ProcessId, target, newExe, backup, sha256, result, Environment.SystemDirectory))
            psi.Environment[key] = value;
        using (Process.Start(psi))
        {
        }
        AppLogger.Info($"Update to a verified download started (SHA-256 {sha256[..12]}…); exiting");
        App.ExitApplication();
    }

    /// <summary>The previous run started an update: tell the user how it went.</summary>
    private static void ReportPreviousUpdate()
    {
        var resultFile = Path.Combine(DataPaths.UpdatesDir, UpdateScript.ResultFileName);
        if (UpdateScript.ReadResult(resultFile) is not { } result) return;
        try
        {
            File.Delete(resultFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLogger.Warn("Update result cleanup failed", ex);
        }
        if (result.Succeeded) ToastService.ShowInfo(Loc.F("S.Update.Done", CurrentVersion), "");
        else if (result.Detail.Equals(UpdateScript.RollbackFailed, StringComparison.OrdinalIgnoreCase))
            ToastService.ShowInfo(Loc.T("S.Update.Failed"), Loc.F("S.Update.RollbackFailed", NewestBackup() ?? DataPaths.UpdatesDir));
        else ToastService.ShowInfo(Loc.T("S.Update.Failed"), result.Detail);
    }

    private static string? NewestBackup()
    {
        try
        {
            return new DirectoryInfo(DataPaths.UpdatesDir).GetFiles("DeskVault-*.bak.exe").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()?.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Removes finished downloads; keeps the newest backup of the previous version.</summary>
    private static void CleanDownloads()
    {
        try
        {
            var dir = new DirectoryInfo(DataPaths.UpdatesDir);
            foreach (var f in dir.GetFiles("DeskVault-update-*.exe").Concat(dir.GetFiles("download-*.partial"))) f.Delete();
            foreach (var old in dir.GetFiles("DeskVault-*.bak.exe").OrderByDescending(f => f.LastWriteTimeUtc).Skip(1)) old.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLogger.Warn("Update folder cleanup failed", ex);
        }
    }

    public void Dispose() => _startupCheck.Stop();
}
