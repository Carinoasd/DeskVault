using System.Runtime.InteropServices;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;

namespace DeskVault.Win32;

/// <summary>
/// The dock window covers more than its capsule: transparent headroom above it holds the magnified icons and the name
/// bubble. <see cref="HandleNcHitTest"/> answers WM_NCHITTEST with HTTRANSPARENT for every point outside the solid
/// parts, so a click on that empty space goes to the window underneath. (DeskVault's transparent windows are layered:
/// Windows already passes clicks on fully transparent pixels through; this keeps the rule explicit for the rest of
/// the empty area, including faint shadows.)
/// </summary>
public static class DockHitTestHelper
{
    public const int WM_NCHITTEST = 0x0084;
    public const int HTTRANSPARENT = -1;
    private const int WM_CLOSE = 0x0010;
    private const int SW_MINIMIZE = 6;
    private const int SW_RESTORE = 9;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindowAsync(IntPtr hwnd, int cmd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(IntPtr hwnd);

    /// <summary>
    /// For a window procedure hook: when <paramref name="msg"/> is WM_NCHITTEST and the screen point in
    /// <paramref name="lParam"/> is not on a solid part (<paramref name="isSolid"/> gets physical screen pixels),
    /// returns HTTRANSPARENT and marks the message handled.
    /// </summary>
    public static IntPtr HandleNcHitTest(int msg, IntPtr lParam, Func<int, int, bool> isSolid, ref bool handled)
    {
        if (msg != WM_NCHITTEST) return IntPtr.Zero;
        var (x, y) = PointFromLParam(lParam);
        if (isSolid(x, y)) return IntPtr.Zero;
        handled = true;
        return new IntPtr(HTTRANSPARENT);
    }

    /// <summary>The signed screen coordinates packed in a mouse message's lParam (negative on monitors left of / above the primary).</summary>
    public static (int X, int Y) PointFromLParam(IntPtr lParam)
    {
        var v = lParam.ToInt64();
        return ((short)(v & 0xFFFF), (short)((v >> 16) & 0xFFFF));
    }

    /// <summary>Asks a window to close itself (WM_CLOSE, exactly like its own close button); never ends the process.</summary>
    public static bool GentleClose(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return false;
        var ok = PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
        if (!ok) AppLogger.Warn("WM_CLOSE could not be posted (error " + Marshal.GetLastWin32Error() + ")");
        return ok;
    }

    /// <summary>Restores a minimised window and brings it to the front (DeskVault just received the click, so Windows allows it).</summary>
    public static bool Activate(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return false;
        if (IsIconic(hwnd)) ShowWindowAsync(hwnd, SW_RESTORE);
        return SetForegroundWindow(hwnd);
    }

    /// <summary>Minimises a window without waiting for its program (a hung program never blocks the dock).</summary>
    public static bool Minimize(IntPtr hwnd) => hwnd != IntPtr.Zero && IsWindow(hwnd) && ShowWindowAsync(hwnd, SW_MINIMIZE);

    public static IntPtr Foreground() => GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    /// <summary>The process a window belongs to (0 when unknown).</summary>
    public static uint ProcessIdOf(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return 0;
        GetWindowThreadProcessId(hwnd, out var pid);
        return pid;
    }

    public static bool IsMinimized(IntPtr hwnd) => hwnd != IntPtr.Zero && IsIconic(hwnd);

    public static bool IsMaximized(IntPtr hwnd) => hwnd != IntPtr.Zero && IsZoomed(hwnd);

    private const int WPF_RESTORETOMAXIMIZED = 0x0002;

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPLACEMENT
    {
        public int length, flags, showCmd;
        public NativeMethods.POINT ptMinPosition, ptMaxPosition;
        public NativeMethods.RECT rcNormalPosition;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowPlacement(IntPtr hwnd, ref WINDOWPLACEMENT placement);

    /// <summary>
    /// Where a minimised window comes back when restored (physical pixels): the work area of its monitor when it was
    /// maximised, otherwise its normal rectangle (stored in workspace coordinates, so shifted by the work area's offset
    /// when the taskbar is at the top or on the left). Null when unknown. Read-only.
    /// </summary>
    public static PixelRect? RestoredBounds(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return null;
        var placement = new WINDOWPLACEMENT { length = Marshal.SizeOf<WINDOWPLACEMENT>() };
        if (!GetWindowPlacement(hwnd, ref placement)) return null;
        var monitor = NativeMethods.MonitorFromWindow(hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var info = new NativeMethods.MONITORINFOEX { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>() };
        if (monitor == IntPtr.Zero || !NativeMethods.GetMonitorInfo(monitor, ref info)) return null;
        var work = info.rcWork;
        if ((placement.flags & WPF_RESTORETOMAXIMIZED) != 0)
            return new PixelRect(work.Left, work.Top, work.Right - work.Left, work.Bottom - work.Top);
        var r = placement.rcNormalPosition;
        if (r.Right <= r.Left || r.Bottom <= r.Top) return null;
        var dx = work.Left - info.rcMonitor.Left;
        var dy = work.Top - info.rcMonitor.Top;
        return new PixelRect(r.Left + dx, r.Top + dy, r.Right - r.Left, r.Bottom - r.Top);
    }
}
