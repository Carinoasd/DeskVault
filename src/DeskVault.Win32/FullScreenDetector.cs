using System.Runtime.InteropServices;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using System.Text;

namespace DeskVault.Win32;

/// <summary>
/// Read-only checks for quiet mode: what Windows says about full-screen applications and presentations
/// (SHQueryUserNotificationState, Windows Vista and later) and whether the foreground window covers its whole monitor.
/// Nothing is hooked; nothing in another process is touched.
/// </summary>
public static class FullScreenDetector
{
    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int state);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int maxCount);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    private const uint MONITOR_DEFAULTTONULL = 0;

    /// <summary>
    /// The foreground window is one of DeskVault's own (the full-screen launchpad, a dialog): Windows then reports
    /// "busy", but that full-screen window is DeskVault itself, not a game or a video.
    /// </summary>
    public static bool ForegroundIsOwnProcess()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero) return false;
        GetWindowThreadProcessId(hwnd, out var processId);
        return processId == (uint)Environment.ProcessId;
    }

    /// <summary>The QUERY_USER_NOTIFICATION_STATE value; 5 ("accepts notifications") when it cannot be read.</summary>
    public static int NotificationState()
    {
        try
        {
            return SHQueryUserNotificationState(out var state) == 0 ? state : 5;
        }
        catch (EntryPointNotFoundException)
        {
            return 5;
        }
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(IntPtr hwnd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    private const int GWL_STYLE = -16;
    private const long WS_CAPTION = 0x00C00000;

    /// <summary>
    /// The foreground window is a full-screen window on its monitor (a game, video or slide show; see
    /// <see cref="QuietMode.IsFullScreenWindow"/>). The desktop, the taskbars and DeskVault's own windows never count,
    /// and neither does a maximised window, even with an auto-hide taskbar.
    /// </summary>
    public static bool ForegroundCoversMonitor()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd)) return false;
        GetWindowThreadProcessId(hwnd, out var processId);
        if (processId == (uint)Environment.ProcessId) return false;
        var name = new StringBuilder(64);
        GetClassName(hwnd, name, name.Capacity);
        if (name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;
        if (!GetWindowRect(hwnd, out var r)) return false;
        var monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONULL);
        if (monitor == IntPtr.Zero) return false;
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfo(monitor, ref info)) return false;
        var m = info.rcMonitor;
        var style = GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
        return QuietMode.IsFullScreenWindow(
            new PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top),
            new PixelRect(m.Left, m.Top, m.Right - m.Left, m.Bottom - m.Top),
            maximised: IsZoomed(hwnd),
            hasTitleBar: (style & WS_CAPTION) == WS_CAPTION);
    }
}

/// <summary>Session commands for the Alt+Q command list.</summary>
public static class SessionCommands
{
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool LockWorkStation();

    /// <summary>Locks the computer (the same as Win+L).</summary>
    public static bool Lock() => LockWorkStation();
}
