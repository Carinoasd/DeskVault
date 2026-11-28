using System.Runtime.InteropServices;
using DeskVault.Core.Backup;
using Microsoft.Win32;

namespace DeskVault.Win32;

/// <summary>
/// Writes or removes the ".deskvault" association under HKEY_CURRENT_USER\Software\Classes only (see
/// <see cref="BackupFileAssociation"/>). Removing it never deletes an extension key another program owns: the
/// default value is cleared only while it still names DeskVault's ProgID.
/// </summary>
public static class BackupFileAssociationRegistry
{
    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    private const int SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0;

    public static void Register(string exePath, string description)
    {
        var values = BackupFileAssociation.Values(exePath, description);
        using var classes = Registry.CurrentUser.CreateSubKey(BackupFileAssociation.ClassesKey, true);
        foreach (var v in values)
        {
            using var key = classes.CreateSubKey(v.SubKey, true);
            key.SetValue(v.Name, v.Value, RegistryValueKind.String);
        }
        Notify();
    }

    public static void Unregister()
    {
        using var classes = Registry.CurrentUser.OpenSubKey(BackupFileAssociation.ClassesKey, true);
        if (classes == null) return;
        classes.DeleteSubKeyTree(BackupFileAssociation.ProgId, throwOnMissingSubKey: false);
        using (var ext = classes.OpenSubKey(FullBackup.Extension, true))
        {
            if (ext != null)
            {
                if (string.Equals(ext.GetValue("") as string, BackupFileAssociation.ProgId, StringComparison.Ordinal)) ext.DeleteValue("", false);
                using (var openWith = ext.OpenSubKey("OpenWithProgids", true)) openWith?.DeleteValue(BackupFileAssociation.ProgId, false);
                DeleteIfEmpty(ext, "OpenWithProgids");
            }
        }
        DeleteIfEmpty(classes, FullBackup.Extension);
        Notify();
    }

    /// <summary>True when .deskvault opens with <paramref name="exePath"/> through DeskVault's ProgID.</summary>
    public static bool IsRegistered(string exePath)
    {
        using var ext = Registry.CurrentUser.OpenSubKey(BackupFileAssociation.ClassesKey + "\\" + FullBackup.Extension, false);
        using var command = Registry.CurrentUser.OpenSubKey(BackupFileAssociation.ClassesKey + "\\" + BackupFileAssociation.ProgId + @"\shell\open\command", false);
        return string.Equals(ext?.GetValue("") as string, BackupFileAssociation.ProgId, StringComparison.Ordinal)
               && string.Equals(command?.GetValue("") as string, BackupFileAssociation.OpenCommand(exePath), StringComparison.OrdinalIgnoreCase);
    }

    private static void DeleteIfEmpty(RegistryKey parent, string name)
    {
        using (var key = parent.OpenSubKey(name, false))
        {
            if (key == null || key.ValueCount > 0 || key.SubKeyCount > 0) return;
        }
        parent.DeleteSubKey(name, throwOnMissingSubKey: false);
    }

    /// <summary>Explorer refreshes the icon and the "open" verb of .deskvault files.</summary>
    private static void Notify() => SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
}
