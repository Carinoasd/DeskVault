using System.Runtime.InteropServices;
using DeskVault.Core.Engine;
using DeskVault.Core.Infrastructure;

namespace DeskVault.Win32;

/// <summary>Every delete in DeskVault goes through here: SHFileOperation FO_DELETE + FOF_ALLOWUNDO.</summary>
public sealed class RecycleBinHelper : IRecycleBin
{
    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;
    private const ushort FOF_WANTNUKEWARNING = 0x4000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT op);

    public bool SendToRecycleBin(string path, out string? error)
    {
        error = null;
        if (!File.Exists(path) && !Directory.Exists(path))
        {
            error = CoreText.Get("Msg.NotFound");
            return false;
        }
        var op = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = Path.GetFullPath(path) + "\0\0",
            // FOF_WANTNUKEWARNING: if the item cannot go to the bin, Windows asks instead of silently deleting.
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI | FOF_WANTNUKEWARNING,
        };
        var result = SHFileOperation(ref op);
        if (result != 0 || op.fAnyOperationsAborted || File.Exists(path) || Directory.Exists(path))
        {
            error = CoreText.Get("Msg.RecycleFailed") + (result != 0 ? $" (0x{result:X})" : "");
            return false;
        }
        return true;
    }

    /// <summary>Restores the most recently recycled item whose original location equals <paramref name="originalPath"/>.</summary>
    public bool TryRestore(string originalPath)
    {
        if (File.Exists(originalPath) || Directory.Exists(originalPath)) return false;
        object? shell = null;
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            if (type == null) return false;
            shell = Activator.CreateInstance(type);
            dynamic sh = shell!;
            dynamic bin = sh.NameSpace(10); // CSIDL_BITBUCKET
            if (bin == null) return false;
            var name = Path.GetFileName(originalPath.TrimEnd('\\', '/'));
            var folder = Path.GetDirectoryName(originalPath.TrimEnd('\\', '/')) ?? "";
            dynamic? best = null;
            DateTime bestDate = DateTime.MinValue;
            foreach (dynamic item in bin.Items())
            {
                string itemName = item.Name;
                string? deletedFrom = item.ExtendedProperty("System.Recycle.DeletedFrom") as string;
                if (!string.Equals(deletedFrom?.TrimEnd('\\'), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) continue;
                // Display names omit known extensions when Explorer hides them.
                var displayMatch = string.Equals(itemName, name, StringComparison.OrdinalIgnoreCase)
                                   || string.Equals(Path.GetFileNameWithoutExtension(name), itemName, StringComparison.OrdinalIgnoreCase);
                if (!displayMatch) continue;
                var date = item.ExtendedProperty("System.Recycle.DateDeleted") is DateTime d ? d : DateTime.MinValue;
                if (best == null || date > bestDate)
                {
                    best = item;
                    bestDate = date;
                }
            }
            if (best == null) return false;
            best.InvokeVerb("undelete");
            for (var i = 0; i < 20 && !File.Exists(originalPath) && !Directory.Exists(originalPath); i++) Thread.Sleep(50);
            return File.Exists(originalPath) || Directory.Exists(originalPath);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or ArgumentException)
        {
            AppLogger.Warn("Recycle bin restore failed: " + originalPath, ex);
            return false;
        }
        finally
        {
            if (shell != null && Marshal.IsComObject(shell)) Marshal.ReleaseComObject(shell);
        }
    }
}
