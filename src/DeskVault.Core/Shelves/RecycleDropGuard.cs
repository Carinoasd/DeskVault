using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;

namespace DeskVault.Core.Shelves;

/// <summary>
/// Files dropped onto the Recycle Bin tile go to the system Recycle Bin, except things that must never be recycled
/// that way: drive roots, the desktops, the user profile and other system folders, the archive root, folder-portal
/// roots, and any folder that contains one of them. Virtual items are never files.
/// </summary>
public static class RecycleDropGuard
{
    public static bool IsProtected(string path, IEnumerable<string> protectedFolders)
    {
        if (string.IsNullOrWhiteSpace(path) || VirtualItems.IsVirtual(path)) return true;
        string full;
        try
        {
            full = Path.GetFullPath(path).TrimEnd('\\', '/');
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return true;
        }
        var root = Path.GetPathRoot(full)?.TrimEnd('\\', '/') ?? "";
        if (full.Length == 0 || string.Equals(full, root, StringComparison.OrdinalIgnoreCase)) return true;
        foreach (var folder in protectedFolders)
        {
            if (string.IsNullOrWhiteSpace(folder)) continue;
            string protectedFull;
            try
            {
                protectedFull = Path.GetFullPath(folder).TrimEnd('\\', '/');
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                continue;
            }
            if (string.Equals(full, protectedFull, StringComparison.OrdinalIgnoreCase)) return true;
            // An ancestor of a protected folder (C:\Users when the profile is protected).
            if (protectedFull.StartsWith(full + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    /// <summary>The folders that are always protected on this machine (plus the sandbox desktops when sandboxed).</summary>
    public static IReadOnlyList<string> SystemFolders()
    {
        var list = new List<string> { DataPaths.UserDesktop, DataPaths.PublicDesktop, DataPaths.Downloads, DataPaths.AppDataDir };
        foreach (var f in new[]
                 {
                     Environment.SpecialFolder.UserProfile, Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory,
                     Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.Windows, Environment.SpecialFolder.System,
                     Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.CommonApplicationData,
                     Environment.SpecialFolder.ApplicationData, Environment.SpecialFolder.LocalApplicationData,
                 })
        {
            var p = Environment.GetFolderPath(f);
            if (!string.IsNullOrWhiteSpace(p)) list.Add(p);
        }
        return list.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
