using System.Runtime.InteropServices;
using static DeskVault.Win32.NativeMethods;

namespace DeskVault.Win32;

/// <summary>What is under a screen point, using only window classes (no messages to Explorer, no cross-process memory).</summary>
public static class DesktopHitTest
{
    private const uint GA_ROOT = 2;

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    private static readonly HashSet<string> DesktopClasses = new(StringComparer.Ordinal) { "SysListView32", "SHELLDLL_DefView", "Progman", "WorkerW" };

    /// <summary>
    /// True when the point is on the desktop itself: the window there is the desktop list view, its view host or a
    /// desktop window, and its top-level window is Progman / WorkerW (a list view inside some program never counts).
    /// <paramref name="onIconView"/> tells whether that window is the visible icon list view, where the point may
    /// still be on an icon.
    /// </summary>
    public static bool IsDesktopSurface(int x, int y, out bool onIconView)
    {
        onIconView = false;
        var hwnd = WindowFromPoint(new POINT { X = x, Y = y });
        if (hwnd == IntPtr.Zero) return false;
        var cls = DesktopForegroundWatcher.ClassNameOf(hwnd);
        if (!DesktopClasses.Contains(cls)) return false;
        var root = GetAncestor(hwnd, GA_ROOT);
        var rootClass = DesktopForegroundWatcher.ClassNameOf(root == IntPtr.Zero ? hwnd : root);
        if (rootClass is not ("Progman" or "WorkerW")) return false;
        onIconView = cls == "SysListView32" && IsWindowVisible(hwnd);
        return true;
    }

    /// <summary>The process that owns the window at a point (0 when none).</summary>
    public static uint ProcessAt(int x, int y)
    {
        var hwnd = WindowFromPoint(new POINT { X = x, Y = y });
        if (hwnd == IntPtr.Zero) return 0;
        GetWindowThreadProcessId(hwnd, out var pid);
        return pid;
    }
}
