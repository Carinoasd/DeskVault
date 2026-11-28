using System.IO;
using DeskVault.App.Views;
using DeskVault.Core.Backup;
using DeskVault.Core.Infrastructure;
using Microsoft.Win32;

namespace DeskVault.App.Services;

/// <summary>Settings and backup page: single-file .deskvault backup and restore.</summary>
public static class FullBackupCommands
{
    private const string Filter = "DeskVault (*.deskvault)|*.deskvault";

    public static async Task CreateAsync()
    {
        var dlg = new SaveFileDialog { FileName = $"DeskVault-{DateTime.Now:yyyyMMdd-HHmm}{FullBackup.Extension}", Filter = Filter, Title = Loc.T("S.Backup.Create") };
        if (dlg.ShowDialog() != true) return;
        var repo = AppHost.Current.Repository;
        var pinned = repo.GetPinnedClipImageFiles();
        try
        {
            await Task.Run(() => FullBackup.Create(repo, dlg.FileName, UpdateService.CurrentVersion.ToString(), DataPaths.ClipCacheDir, pinned));
            ToastService.ShowInfo(Loc.T("S.Backup.Created"), dlg.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
        {
            AppLogger.Warn("Full backup failed", ex);
            ToastService.ShowInfo(Loc.T("S.Backup.Failed"), ex.Message);
        }
    }

    /// <summary>
    /// Validates the whole file first (structure, Zip-Slip, hashes, versions, SQLite integrity), asks, saves an
    /// emergency backup of the current data, then replaces the database and reloads every window.
    /// </summary>
    public static async Task RestoreAsync()
    {
        var dlg = new OpenFileDialog { Filter = Filter, Title = Loc.T("S.Backup.Restore") };
        if (dlg.ShowDialog() != true) return;
        RestorePackage package;
        try
        {
            package = await Task.Run(() => FullBackup.OpenForRestore(dlg.FileName, DataPaths.TempDir));
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            AppLogger.Warn("Backup rejected: " + dlg.FileName, ex);
            ToastService.ShowInfo(Loc.T("S.Backup.Rejected"), ex.Message);
            return;
        }
        try
        {
            var m = package.Manifest;
            if (!InputDialog.Confirm(Loc.T("S.Backup.RestoreConfirm"), Loc.F("S.Backup.RestoreDetail", m.CreatedAt.ToString("g"), m.AppVersion),
                    Loc.T("S.Backup.Restore"), danger: true)) return;
            var repo = AppHost.Current.Repository;
            var emergency = Path.Combine(DataPaths.BackupsDir, $"pre-restore-{DateTime.Now:yyyyMMdd-HHmmss}{FullBackup.Extension}");
            var allImages = repo.GetClipImageFiles();
            await Task.Run(() => FullBackup.Create(repo, emergency, UpdateService.CurrentVersion.ToString(), DataPaths.ClipCacheDir, allImages));
            var previous = AppHost.Current.Settings;
            repo.RestoreFrom(package.DatabaseFile);
            foreach (var clip in package.ClipFiles)
            {
                var name = Path.GetFileName(clip);
                if (FullBackup.IsSafeClipName(name)) File.Copy(clip, Path.Combine(DataPaths.ClipCacheDir, name), overwrite: true);
            }
            AppHost.Current.ReloadAfterRestore(previous);
            ToastService.ShowInfo(Loc.T("S.Backup.Restored"), Loc.F("S.Backup.EmergencySaved", emergency));
            DashboardLauncher.Reopen(DashboardPage.Settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
        {
            AppLogger.Error("Restore failed", ex);
            ToastService.ShowInfo(Loc.T("S.Backup.Failed"), ex.Message);
        }
        finally
        {
            FullBackup.TryDeleteDir(package.StagingDir);
        }
    }
}
