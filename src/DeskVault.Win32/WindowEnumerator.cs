using System.Runtime.InteropServices;
using System.Text;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using static DeskVault.Win32.NativeMethods;

namespace DeskVault.Win32;

/// <summary>A normal visible application window (for "capture current windows" and window placement).</summary>
public sealed record AppWindowInfo(IntPtr Handle, string Title, string ExePath, PixelRect Bounds, string? Monitor, bool IsMinimized, int ProcessId);

/// <summary>
/// Lists ordinary top-level application windows (visible, not cloaked, unowned, with a title; never the shell,
/// DeskVault itself, or a window whose program cannot be identified) and moves them. Read-only queries plus
/// SetWindowPos / ShowWindow on the program's own window: nothing is injected anywhere.
/// </summary>
public static class WindowEnumerator
{
    private const int GWL_STYLE = -16;
    private const long WS_CHILD = 0x40000000;
    private const uint GW_OWNER = 4;
    private const int DWMWA_CLOAKED = 14;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const int SW_RESTORE = 9;

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPLACEMENT
    {
        public int length, flags, showCmd;
        public POINT ptMinPosition, ptMaxPosition;
        public RECT rcNormalPosition;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowPlacement(IntPtr hwnd, ref WINDOWPLACEMENT placement);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int size);

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    private static readonly HashSet<string> ShellClasses = new(StringComparer.Ordinal)
    {
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow", "ApplicationFrameWindow",
        "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland", "XamlExplorerHostIslandWindow", "MultitaskingViewFrame",
        "ForegroundStaging", "TaskManagerWindow", "#32768", "tooltips_class32",
    };

    /// <summary>Ordinary application windows in z-order (topmost first), excluding <paramref name="excludeProcessId"/>.</summary>
    public static IReadOnlyList<AppWindowInfo> GetAppWindows(int excludeProcessId)
    {
        var list = new List<AppWindowInfo>();
        var exeCache = new Dictionary<uint, string?>();
        EnumWindows((hwnd, _) =>
        {
            try
            {
                if (Describe(hwnd, excludeProcessId, exeCache) is { } info) list.Add(info);
            }
            catch (Exception ex) when (ex is ExternalException or InvalidOperationException)
            {
                AppLogger.Warn("Window enumeration skipped a window", ex);
            }
            return true;
        }, IntPtr.Zero);
        return list;
    }

    /// <summary>Open windows of a program (by executable path).</summary>
    public static IReadOnlyList<AppWindowInfo> WindowsOf(string exePath, int excludeProcessId) =>
        GetAppWindows(excludeProcessId).Where(w => DataPaths.PathEquals(w.ExePath, exePath)).ToList();

    private static AppWindowInfo? Describe(IntPtr hwnd, int excludeProcessId, Dictionary<uint, string?> exeCache)
    {
        if (!IsWindowVisible(hwnd) || GetWindow(hwnd, GW_OWNER) != IntPtr.Zero) return null;
        var style = GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
        var ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        if ((style & WS_CHILD) != 0) return null;
        if ((ex & WS_EX_TOOLWINDOW) != 0 && (ex & WS_EX_APPWINDOW) == 0) return null;
        if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0) return null;
        if (ShellClasses.Contains(DesktopForegroundWatcher.ClassNameOf(hwnd))) return null;
        var length = GetWindowTextLength(hwnd);
        if (length <= 0) return null;
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0 || pid == (uint)excludeProcessId) return null;
        if (!exeCache.TryGetValue(pid, out var exe)) exeCache[pid] = exe = ExePathOf(pid);
        if (string.IsNullOrEmpty(exe)) return null;
        var title = new StringBuilder(Math.Min(length + 1, 1024));
        GetWindowText(hwnd, title, title.Capacity);
        var minimized = IsIconic(hwnd);
        PixelRect bounds;
        if (minimized)
        {
            var wp = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
            if (!GetWindowPlacement(hwnd, ref wp)) return null;
            var r = wp.rcNormalPosition;
            bounds = new PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
        }
        else
        {
            bounds = DesktopLayerHelper.GetWindowBounds(hwnd);
        }
        if (bounds.Width < 40 || bounds.Height < 30) return null;
        var monitor = DesktopLayerHelper.MonitorOfWindow(hwnd)?.DeviceName;
        return new AppWindowInfo(hwnd, title.ToString(), exe!, bounds, monitor, minimized, (int)pid);
    }

    /// <summary>Full path of a process image (works for most processes without admin rights); null when denied.</summary>
    public static string? ExePathOf(uint processId)
    {
        var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (h == IntPtr.Zero) return null;
        try
        {
            var size = 1024;
            var sb = new StringBuilder(size);
            return QueryFullProcessImageName(h, 0, sb, ref size) ? sb.ToString(0, size) : null;
        }
        finally
        {
            CloseHandle(h);
        }
    }

    public static bool Exists(IntPtr hwnd) => hwnd != IntPtr.Zero && IsWindow(hwnd);

    /// <summary>Restores a minimised window, moves it to <paramref name="bounds"/> (when given) and optionally brings it forward.</summary>
    /// <returns>False when the window is gone or refused the move (e.g. an elevated program).</returns>
    public static bool Place(IntPtr hwnd, PixelRect? bounds, bool activate)
    {
        if (!Exists(hwnd)) return false;
        if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);
        var ok = true;
        if (bounds is { } b)
            ok = SetWindowPos(hwnd, IntPtr.Zero, (int)Math.Round(b.X), (int)Math.Round(b.Y), (int)Math.Round(b.Width), (int)Math.Round(b.Height),
                SWP_NOZORDER | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
        if (activate) SetForegroundWindow(hwnd);
        return ok;
    }
}
