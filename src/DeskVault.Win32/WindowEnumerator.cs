using System.Runtime.InteropServices;
using System.Text;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using static DeskVault.Win32.NativeMethods;

namespace DeskVault.Win32;

/// <summary>
/// A normal visible application window (for the dock, "capture current windows" and window placement).
/// <paramref name="FrameHosted"/>: a UWP app's frame (owned by ApplicationFrameHost); ExePath and ProcessId are the app's.
/// </summary>
public sealed record AppWindowInfo(IntPtr Handle, string Title, string ExePath, PixelRect Bounds, string? Monitor, bool IsMinimized, int ProcessId,
    bool FrameHosted = false);

/// <summary>
/// Lists ordinary top-level application windows (visible, not cloaked, unowned, with a title; never the shell,
/// DeskVault itself, or a window whose program cannot be identified) and moves them. A UWP app's window is its
/// ApplicationFrameWindow, named after the app found inside it with a read-only EnumChildWindows; an empty frame is
/// skipped. Read-only queries plus SetWindowPos / ShowWindow on the program's own window: nothing is injected anywhere.
/// </summary>
public static class WindowEnumerator
{
    private const string FrameClass = "ApplicationFrameWindow";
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
    private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr lParam);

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
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow",
        "NotifyIconOverflowWindow", "TopLevelWindowForOverflowXamlIsland", "XamlExplorerHostIslandWindow", "MultitaskingViewFrame",
        "ForegroundStaging", "TaskManagerWindow", "#32768", "tooltips_class32",
    };

    /// <summary>
    /// The app last found inside each UWP frame. A minimised UWP app's own window leaves its frame, so a minimised frame
    /// keeps that app while its process runs; frames no longer listed are forgotten.
    /// </summary>
    private static readonly Dictionary<IntPtr, uint> FrameApps = new();

    /// <summary>
    /// Ordinary application windows in z-order (topmost first), excluding <paramref name="excludeProcessId"/>.
    /// <paramref name="includeFrameHosted"/>: false leaves UWP apps out (they cannot be started from their file).
    /// </summary>
    public static IReadOnlyList<AppWindowInfo> GetAppWindows(int excludeProcessId, bool includeFrameHosted = true)
    {
        var list = new List<AppWindowInfo>();
        var exeCache = new Dictionary<uint, string?>();
        var frames = includeFrameHosted ? new HashSet<IntPtr>() : null;
        EnumWindows((hwnd, _) =>
        {
            try
            {
                if (Describe(hwnd, excludeProcessId, exeCache, frames) is { } info) list.Add(info);
            }
            catch (Exception ex) when (ex is ExternalException or InvalidOperationException)
            {
                AppLogger.Warn("Window enumeration skipped a window", ex);
            }
            return true;
        }, IntPtr.Zero);
        if (frames != null)
        {
            lock (FrameApps)
            {
                foreach (var gone in FrameApps.Keys.Where(k => !frames.Contains(k)).ToList()) FrameApps.Remove(gone);
            }
        }
        return list;
    }

    /// <summary>Open windows of a program (by executable path).</summary>
    public static IReadOnlyList<AppWindowInfo> WindowsOf(string exePath, int excludeProcessId) =>
        GetAppWindows(excludeProcessId).Where(w => DataPaths.PathEquals(w.ExePath, exePath)).ToList();

    /// <summary>The process a window shows: for a UWP frame the app inside it (when it is there), else the window's own.</summary>
    public static uint ProgramProcessOf(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return 0;
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0 || DesktopForegroundWatcher.ClassNameOf(hwnd) != FrameClass) return pid;
        var app = AppInsideFrame(hwnd, pid);
        return app != 0 ? app : pid;
    }

    private static AppWindowInfo? Describe(IntPtr hwnd, int excludeProcessId, Dictionary<uint, string?> exeCache, HashSet<IntPtr>? frames)
    {
        if (!IsWindowVisible(hwnd) || GetWindow(hwnd, GW_OWNER) != IntPtr.Zero) return null;
        var style = GetWindowLongPtr(hwnd, GWL_STYLE).ToInt64();
        var ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        if ((style & WS_CHILD) != 0) return null;
        if ((ex & WS_EX_TOOLWINDOW) != 0 && (ex & WS_EX_APPWINDOW) == 0) return null;
        if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out var cloaked, sizeof(int)) == 0 && cloaked != 0) return null;
        var windowClass = DesktopForegroundWatcher.ClassNameOf(hwnd);
        if (ShellClasses.Contains(windowClass)) return null;
        var length = GetWindowTextLength(hwnd);
        if (length <= 0) return null;
        GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0 || pid == (uint)excludeProcessId) return null;
        var minimized = IsIconic(hwnd);
        var hosted = windowClass == FrameClass;
        if (hosted)
        {
            if (frames == null) return null;
            pid = HostedApp(hwnd, pid, minimized, frames);
            if (pid == 0 || pid == (uint)excludeProcessId) return null;
        }
        if (!exeCache.TryGetValue(pid, out var exe)) exeCache[pid] = exe = ExePathOf(pid);
        if (string.IsNullOrEmpty(exe)) return null;
        var title = new StringBuilder(Math.Min(length + 1, 1024));
        GetWindowText(hwnd, title, title.Capacity);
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
        return new AppWindowInfo(hwnd, title.ToString(), exe!, bounds, monitor, minimized, (int)pid, hosted);
    }

    /// <summary>The app shown by a visible UWP frame (remembered for when it is minimised); 0 for an empty frame.</summary>
    private static uint HostedApp(IntPtr frame, uint hostPid, bool minimized, HashSet<IntPtr> frames)
    {
        var app = AppInsideFrame(frame, hostPid);
        lock (FrameApps)
        {
            frames.Add(frame);
            if (app != 0) FrameApps[frame] = app;
            else if (minimized && FrameApps.TryGetValue(frame, out var known)) app = known;
            else FrameApps.Remove(frame);
        }
        return app;
    }

    /// <summary>
    /// Read-only: the first child window of a frame that belongs to another process than the frame's own
    /// (ApplicationFrameHost.exe), i.e. the UWP app's window; 0 when there is none.
    /// </summary>
    private static uint AppInsideFrame(IntPtr frame, uint hostPid)
    {
        uint app = 0;
        EnumChildWindows(frame, (child, _) =>
        {
            GetWindowThreadProcessId(child, out var childPid);
            if (childPid == 0 || childPid == hostPid) return true;
            app = childPid;
            return false;
        }, IntPtr.Zero);
        return app;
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
