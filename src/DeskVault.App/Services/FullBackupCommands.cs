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
            await Task.Run(() => FullBackup.Create(repo, dlg.FileName, UpdateService.CurrentVersion.ToString(), DataPaths.ClipCacheDir, pinned, includeUnpinnedClips: false));
            ToastService.ShowInfo(Loc.T("S.Backup.Created"), dlg.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Microsoft.Data.Sqlite.SqliteException)
        {
            AppLogger.Warn("Full backup failed", ex);
            ToastService.ShowInfo(Loc.T("S.Backup.Failed"), ex.Message);
        }
    }

    /// <summary>Settings and backup page: picks a .deskvault file, then restores it like <see cref="OpenFromShellAsync"/>.</summary>
    public static async Task RestoreAsync()
    {
        var dlg = new OpenFileDialog { Filter = Filter, Title = Loc.T("S.Backup.Restore") };
        if (dlg.ShowDialog() != true) return;
        await RestoreFileAsync(dlg.FileName, Loc.T("S.Backup.RestoreConfirm"));
    }

    /// <summary>
    /// A .deskvault opened from Explorer (file association, a file dropped on the exe) or handed over by a second
    /// DeskVault: exactly the same checks and confirmation as a restore from the settings page, naming the file.
    /// </summary>
    public static Task OpenFromShellAsync(string file) =>
        RestoreFileAsync(file, Loc.F("S.Backup.RestoreFileConfirm", Path.GetFileName(file)));

    private static bool _restoring;

    /// <summary>
    /// Validates the whole file first (structure, Zip-Slip, hashes, versions, SQLite integrity), asks, saves an
    /// emergency backup of the current data, then replaces the database and reloads every window. One at a time.
    /// </summary>
    private static async Task RestoreFileAsync(string file, string question)
    {
        if (_restoring)
        {
            ToastService.ShowInfo(Loc.T("S.Backup.Busy"), Path.GetFileName(file));
            return;
        }
        _restoring = true;
        try
        {
            await RestoreCheckedAsync(file, question);
        }
        finally
        {
            _restoring = false;
        }
    }

    private static async Task RestoreCheckedAsync(string file, string question)
    {
        RestorePackage package;
        try
        {
            package = await Task.Run(() => FullBackup.OpenForRestore(file, DataPaths.TempDir));
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            AppLogger.Warn("Backup rejected: " + file, ex);
            ToastService.ShowInfo(Loc.T("S.Backup.Rejected"), ex.Message);
            return;
        }
        try
        {
            var m = package.Manifest;
            if (!InputDialog.Confirm(question, Loc.F("S.Backup.RestoreDetail", m.CreatedAt.ToString("g"), m.AppVersion),
                    Loc.T("S.Backup.Restore"), danger: true)) return;
            var repo = AppHost.Current.Repository;
            var emergency = Path.Combine(DataPaths.BackupsDir, $"pre-restore-{DateTime.Now:yyyyMMdd-HHmmss}{FullBackup.Extension}");
            var allImages = repo.GetClipImageFiles();
            // The emergency copy stays on this PC, so it keeps the whole clipboard history.
            await Task.Run(() => FullBackup.Create(repo, emergency, UpdateService.CurrentVersion.ToString(), DataPaths.ClipCacheDir, allImages, includeUnpinnedClips: true));
            var previous = AppHost.Current.Settings;
            repo.RestoreFrom(package.DatabaseFile);
            // Straight after the swap, before anything else can fail: settings (with every restored workspace still
            // unreviewed) follow the restored data.
            AppHost.Current.ReloadAfterRestore(previous);
            CopyClipImages(package.ClipFiles);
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

    /// <summary>
    /// The settings switch: writes or removes the per-user .deskvault association (HKCU\Software\Classes only). A
    /// sandboxed run never touches the registry.
    /// </summary>
    public static bool SetAssociation(bool enabled)
    {
        if (DataPaths.IsSandboxed)
        {
            AppLogger.Info("Sandbox: the .deskvault association is not written to the registry.");
            return true;
        }
        try
        {
            if (enabled) Win32.BackupFileAssociationRegistry.Register(AppHost.ExecutablePath, Loc.T("S.Backup.FileType"));
            else Win32.BackupFileAssociationRegistry.Unregister();
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException or ArgumentException)
        {
            AppLogger.Warn("The .deskvault association could not be changed", ex);
            ToastService.ShowInfo(Loc.T("S.Toast.ErrorTitle"), ex.Message);
            return false;
        }
    }

    /// <summary>Start-up: an association that is switched on follows DeskVault.exe after it was moved or renamed.</summary>
    public static void RefreshAssociation()
    {
        if (!AppHost.Current.Settings.AssociateBackupFiles || DataPaths.IsSandboxed) return;
        try
        {
            if (!Win32.BackupFileAssociationRegistry.IsRegistered(AppHost.ExecutablePath))
                Win32.BackupFileAssociationRegistry.Register(AppHost.ExecutablePath, Loc.T("S.Backup.FileType"));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException or ArgumentException)
        {
            AppLogger.Warn("The .deskvault association could not be refreshed", ex);
        }
    }

    /// <summary>A pinned snippet image that cannot be copied only loses its picture; the restore itself stands.</summary>
    private static void CopyClipImages(IReadOnlyList<string> clips)
    {
        foreach (var clip in clips)
        {
            var name = Path.GetFileName(clip);
            if (!FullBackup.IsSafeClipName(name)) continue;
            try
            {
                File.Copy(clip, Path.Combine(DataPaths.ClipCacheDir, name), overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLogger.Warn("Restored clipboard image could not be copied: " + name, ex);
            }
        }
    }
}
