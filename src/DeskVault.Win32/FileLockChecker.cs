using System.Runtime.InteropServices;
using DeskVault.Core.Engine;
using Microsoft.Win32.SafeHandles;

namespace DeskVault.Win32;

/// <summary>
/// Exclusive-open probe (CreateFile with share mode 0). Files that are still being written
/// (downloads, editors) report as locked and are postponed to the next scan.
/// </summary>
public sealed class FileLockChecker : IFileLockChecker
{
    private const uint GENERIC_READ = 0x80000000;
    private const uint OPEN_EXISTING = 3;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x80;
    private const int ERROR_SHARING_VIOLATION = 32;
    private const int ERROR_LOCK_VIOLATION = 33;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    public bool IsLocked(string path)
    {
        if (!File.Exists(path)) return false;
        using var handle = CreateFile(path, GENERIC_READ, 0, IntPtr.Zero, OPEN_EXISTING, FILE_ATTRIBUTE_NORMAL, IntPtr.Zero);
        if (!handle.IsInvalid) return false;
        var err = Marshal.GetLastWin32Error();
        return err is ERROR_SHARING_VIOLATION or ERROR_LOCK_VIOLATION;
    }

    /// <summary>Convenience wrapper for the safe move used by drag &amp; drop and radar actions.</summary>
    public static void SafeMove(string source, string destination) => SafeFileMover.Move(source, destination);
}
