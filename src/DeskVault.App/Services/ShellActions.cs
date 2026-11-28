using System.IO;
using System.Windows;
using DeskVault.App.Views;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Win32;

namespace DeskVault.App.Services;

/// <summary>Launching, revealing and clipboard helpers shared by boxes, search and the drop shelf.</summary>
public static class ShellActions
{
    public static void Launch(string path, ShelfItem? item = null, bool forceAdmin = false)
    {
        if (VirtualItems.IsVirtual(path))
        {
            if (VirtualShellItems.Open(VirtualItems.KindOf(path))) AppHost.Current.RecordUsage(path);
            return;
        }
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            ToastService.ShowInfo(Loc.T("S.Toast.OfflineTitle"), path);
            return;
        }
        LaunchResult result;
        if (item != null && !string.IsNullOrWhiteSpace(item.CustomOpener))
            result = ProcessLauncher.OpenWith(item.CustomOpener!, path, forceAdmin || item.CustomOpenerAsAdmin);
        else
            result = ProcessLauncher.Open(path, forceAdmin || (item?.RunAsAdmin ?? false));
        Report(result, path);
    }

    public static void LaunchToolWithFiles(string tool, IReadOnlyList<string> files, bool admin)
    {
        Report(ProcessLauncher.LaunchWithFiles(tool, files, admin), tool);
    }

    public static void Reveal(string path)
    {
        if (VirtualItems.IsVirtual(path))
        {
            VirtualShellItems.Open(VirtualItems.KindOf(path));
            return;
        }
        Report(ProcessLauncher.RevealInExplorer(path), path);
    }

    public static void OpenFolder(string folder) => Report(ProcessLauncher.OpenFolder(folder), folder);

    public static void CopyPath(string path)
    {
        try
        {
            Clipboard.SetText(path);
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            AppLogger.Warn("Clipboard busy", ex);
        }
    }

    public static bool CopyFilesToClipboard(IReadOnlyCollection<string> paths)
    {
        try
        {
            var list = new System.Collections.Specialized.StringCollection();
            foreach (var p in paths.Where(p => File.Exists(p) || Directory.Exists(p))) list.Add(p);
            if (list.Count == 0) return false;
            Clipboard.SetFileDropList(list);
            return true;
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            AppLogger.Warn("Clipboard busy", ex);
            return false;
        }
    }

    private static void Report(LaunchResult result, string path)
    {
        if (result.Success)
        {
            AppHost.Current.RecordUsage(path);
            return;
        }
        if (result.Cancelled) return;
        ToastService.ShowInfo(Loc.T("S.Toast.LaunchFailed"), $"{Path.GetFileName(path)}\n{result.Error}");
    }
}
