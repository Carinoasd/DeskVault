using System.Diagnostics;
using System.Runtime.InteropServices;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using Microsoft.Win32;

namespace DeskVault.Win32;

/// <summary>
/// The built-in "Recycle Bin" and "This PC" shelf items: their real shell icons (empty / full for the bin), opening
/// them in Explorer, and emptying the bin. Emptying is only ever called after DeskVault's own confirmation dialog.
/// </summary>
public static class VirtualShellItems
{
    public const string RecycleBinClsid = "{645FF040-5081-101B-9F08-00AA002F954E}";
    public const string ThisPcClsid = "{20D04FE0-3AEA-1069-A2D8-08002B30309D}";

    // shellapi.h packs its structures to 1 byte on 32-bit Windows and leaves them naturally aligned on 64-bit: the
    // counters start at offset 4 there (20 bytes) and at offset 8 here (24 bytes). Any other cbSize is E_INVALIDARG.
    [StructLayout(LayoutKind.Sequential)]
    private struct SHQUERYRBINFO64
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    private struct SHQUERYRBINFO32
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHQueryRecycleBinW")]
    private static extern int SHQueryRecycleBin64(string? rootPath, ref SHQUERYRBINFO64 info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHQueryRecycleBinW")]
    private static extern int SHQueryRecycleBin32(string? rootPath, ref SHQUERYRBINFO32 info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? rootPath, uint flags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHDefExtractIcon(string iconFile, int index, uint flags, out IntPtr large, out IntPtr small, uint iconSize);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHSTOCKICONINFO
    {
        public uint cbSize;
        public IntPtr hIcon;
        public int iSysImageIndex;
        public int iIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szPath;
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetStockIconInfo(uint siid, uint flags, ref SHSTOCKICONINFO info);

    private const uint SHERB_NOCONFIRMATION = 0x00000001;
    private const uint SHGSI_ICON = 0x000000100;
    private const uint SHGSI_LARGEICON = 0x000000000;
    private const uint SIID_RECYCLER = 31;
    private const uint SIID_RECYCLERFULL = 32;
    private const uint SIID_DESKTOPPC = 94;

    public readonly record struct RecycleBinState(bool Known, long Items, long Bytes)
    {
        public bool IsEmpty => Known && Items == 0;
    }

    /// <summary>Items and size in every drive's Recycle Bin (may take a moment: call off the UI thread).</summary>
    public static RecycleBinState QueryRecycleBin()
    {
        if (Environment.Is64BitProcess)
        {
            var info = new SHQUERYRBINFO64 { cbSize = Marshal.SizeOf<SHQUERYRBINFO64>() };
            return SHQueryRecycleBin64(null, ref info) == 0 ? new RecycleBinState(true, info.i64NumItems, info.i64Size) : default;
        }
        var info32 = new SHQUERYRBINFO32 { cbSize = Marshal.SizeOf<SHQUERYRBINFO32>() };
        return SHQueryRecycleBin32(null, ref info32) == 0 ? new RecycleBinState(true, info32.i64NumItems, info32.i64Size) : default;
    }

    /// <summary>
    /// Empties every Recycle Bin. DeskVault asks first with its own dialog, so the shell's second prompt is skipped;
    /// the shell's progress window and sound remain.
    /// </summary>
    /// <returns>True on success (also when the bin was already empty).</returns>
    public static bool EmptyRecycleBinAfterConfirmation(IntPtr owner)
    {
        var hr = SHEmptyRecycleBin(owner, null, SHERB_NOCONFIRMATION);
        // E_UNEXPECTED is returned for an already empty bin.
        if (hr == 0 || hr == unchecked((int)0x8000FFFF)) return true;
        AppLogger.Warn($"SHEmptyRecycleBin failed (0x{hr:X8})");
        return false;
    }

    public static bool Open(ShelfItemKind kind)
    {
        var target = kind switch
        {
            ShelfItemKind.RecycleBin => "shell:RecycleBinFolder",
            ShelfItemKind.ThisPc => "shell:MyComputerFolder",
            _ => null,
        };
        if (target == null) return false;
        try
        {
            using var _ = Process.Start(new ProcessStartInfo("explorer.exe", target) { UseShellExecute = true });
            return true;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AppLogger.Warn("Opening " + target + " failed", ex);
            return false;
        }
    }

    /// <summary>
    /// The icon Explorer shows for the item (a customised desktop icon wins), at <paramref name="sizePx"/>.
    /// <paramref name="full"/> selects the full Recycle Bin.
    /// </summary>
    public static IconPixels? GetIcon(ShelfItemKind kind, bool full, int sizePx)
    {
        sizePx = Math.Clamp(sizePx, 16, 256);
        var (clsid, value, stock) = kind switch
        {
            ShelfItemKind.RecycleBin => (RecycleBinClsid, full ? "Full" : "Empty", full ? SIID_RECYCLERFULL : SIID_RECYCLER),
            ShelfItemKind.ThisPc => (ThisPcClsid, "", SIID_DESKTOPPC),
            _ => (null, "", 0u),
        };
        if (clsid == null) return null;
        var location = IconLocation(clsid, value);
        if (location is { } loc)
        {
            var px = Extract(loc.File, loc.Index, sizePx);
            if (px != null) return px;
        }
        return StockIcon(stock);
    }

    /// <summary>"%SystemRoot%\System32\imageres.dll,-55" from the per-user override or the class registration.</summary>
    internal static (string File, int Index)? IconLocation(string clsid, string valueName)
    {
        foreach (var (hive, path) in new[]
                 {
                     (Registry.CurrentUser, $@"Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID\{clsid}\DefaultIcon"),
                     (Registry.ClassesRoot, $@"CLSID\{clsid}\DefaultIcon"),
                 })
        {
            try
            {
                using var key = hive.OpenSubKey(path);
                if (key?.GetValue(valueName) is string raw && ParseIconLocation(raw) is { } parsed) return parsed;
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                AppLogger.Warn("Icon location unreadable: " + path, ex);
            }
        }
        return null;
    }

    /// <summary>Parses "file,index" (index may be negative = resource id); environment variables are expanded.</summary>
    public static (string File, int Index)? ParseIconLocation(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var text = raw.Trim().Trim('"');
        var comma = text.LastIndexOf(',');
        var index = 0;
        if (comma > 0 && int.TryParse(text[(comma + 1)..].Trim(), out var parsed))
        {
            index = parsed;
            text = text[..comma];
        }
        var file = Environment.ExpandEnvironmentVariables(text.Trim().Trim('"'));
        return file.Length == 0 ? null : (file, index);
    }

    private static IconPixels? Extract(string file, int index, int size)
    {
        if (SHDefExtractIcon(file, index, 0, out var large, out var small, (uint)size) != 0) return null;
        try
        {
            return large == IntPtr.Zero ? null : ShellIconExtractor.FromIcon(large);
        }
        finally
        {
            if (large != IntPtr.Zero) NativeMethods.DestroyIcon(large);
            if (small != IntPtr.Zero) NativeMethods.DestroyIcon(small);
        }
    }

    private static IconPixels? StockIcon(uint siid)
    {
        var info = new SHSTOCKICONINFO { cbSize = (uint)Marshal.SizeOf<SHSTOCKICONINFO>() };
        if (SHGetStockIconInfo(siid, SHGSI_ICON | SHGSI_LARGEICON, ref info) != 0 || info.hIcon == IntPtr.Zero) return null;
        try
        {
            return ShellIconExtractor.FromIcon(info.hIcon);
        }
        finally
        {
            NativeMethods.DestroyIcon(info.hIcon);
        }
    }
}
