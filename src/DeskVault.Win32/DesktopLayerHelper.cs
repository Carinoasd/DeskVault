using System.Runtime.InteropServices;
using DeskVault.Core.Layout;
using DeskVault.Core.Models;
using static DeskVault.Win32.NativeMethods;

namespace DeskVault.Win32;

/// <summary>
/// Keeps DeskVault windows on the wallpaper layer without touching Explorer/WorkerW:
/// independent tool windows pinned to HWND_BOTTOM, plus PerMonitorV2 monitor helpers.
/// </summary>
public static class DesktopLayerHelper
{
    /// <summary>Hides the window from Alt+Tab / taskbar.</summary>
    public static void ApplyToolWindowStyle(IntPtr hwnd, bool noActivate = false)
    {
        var ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        ex |= WS_EX_TOOLWINDOW;
        ex &= ~WS_EX_APPWINDOW;
        if (noActivate) ex |= WS_EX_NOACTIVATE;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));
    }

    /// <summary>Click-through overlay (drag ghost): never receives mouse input, never activates, never a drop target.</summary>
    public static void ApplyClickThroughStyle(IntPtr hwnd)
    {
        var ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        ex |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_LAYERED;
        ex &= ~WS_EX_APPWINDOW;
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex));
    }

    /// <summary>Moves a topmost overlay to a physical-pixel position without activating it.</summary>
    public static void MoveTopmost(IntPtr hwnd, int x, int y) =>
        SetWindowPos(hwnd, HWND_TOPMOST, x, y, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);

    public static void SendToBottom(IntPtr hwnd) =>
        SetWindowPos(hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);

    public static void BringToTopmost(IntPtr hwnd) =>
        SetWindowPos(hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

    private const uint GW_HWNDNEXT = 2;
    private const int SW_SHOWNOACTIVATE = 4;

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hwnd);

    /// <summary>True when <paramref name="window"/> lies below <paramref name="reference"/> in the z-order.</summary>
    public static bool IsBelow(IntPtr window, IntPtr reference)
    {
        if (window == IntPtr.Zero || reference == IntPtr.Zero) return false;
        var h = GetWindow(reference, GW_HWNDNEXT);
        for (var i = 0; h != IntPtr.Zero && i < 20000; i++, h = GetWindow(h, GW_HWNDNEXT))
            if (h == window) return true;
        return false;
    }

    public static bool IsMinimized(IntPtr hwnd) => hwnd != IntPtr.Zero && IsIconic(hwnd);

    /// <summary>The window's real visibility (Windows may hide it behind WPF's back).</summary>
    public static bool IsShown(IntPtr hwnd) => hwnd != IntPtr.Zero && IsWindowVisible(hwnd);

    /// <summary>
    /// "Show desktop" put the desktop window in front of the desktop-layer windows: shows <paramref name="hwnd"/> again
    /// without activating it (restoring it if Windows minimised it) and places it right above the desktop (the top of
    /// the normal band, never topmost), so any program that is activated afterwards still covers it.
    /// </summary>
    public static void ShowAboveDesktop(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        ShowWindow(hwnd, IsIconic(hwnd) ? SW_SHOWNOACTIVATE : SW_SHOWNA);
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_NOOWNERZORDER);
    }

    /// <summary>
    /// Call from the window procedure. Rewrites every real z-order change (activation, a click, a program bringing the
    /// window forward) to HWND_BOTTOM so the window stays on the desktop layer and never steals the z-order from other
    /// applications. A plain move or resize (SWP_NOZORDER) passes untouched: re-ordering the window on every pixel of a
    /// drag made moving stutter (see <see cref="DesktopZOrder"/>).
    /// </summary>
    public static bool HandleMessage(int msg, IntPtr lParam)
    {
        if (msg != WM_WINDOWPOSCHANGING || lParam == IntPtr.Zero) return false;
        var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
        if (DesktopZOrder.ShouldPinToBottom(pos.flags, pos.hwndInsertAfter))
        {
            pos.hwndInsertAfter = HWND_BOTTOM;
            Marshal.StructureToPtr(pos, lParam, false);
        }
        return false;
    }

    /// <summary>
    /// Moves a window without resizing it or touching the z-order (dragging a box or note): no size message and no
    /// redraw of the transparent layered window, only its position changes.
    /// </summary>
    public static void MoveWindow(IntPtr hwnd, int x, int y) =>
        SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);

    public static PixelRect GetWindowBounds(IntPtr hwnd)
    {
        GetWindowRect(hwnd, out var r);
        return new PixelRect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top);
    }

    public static void SetWindowBounds(IntPtr hwnd, PixelRect rect, bool keepZOrder = true)
    {
        SetWindowPos(hwnd, IntPtr.Zero, (int)Math.Round(rect.X), (int)Math.Round(rect.Y),
            (int)Math.Round(rect.Width), (int)Math.Round(rect.Height),
            SWP_NOACTIVATE | (keepZOrder ? SWP_NOZORDER : 0));
    }

    public static (int X, int Y) GetCursorPosition()
    {
        GetCursorPos(out var p);
        return (p.X, p.Y);
    }

    public static IReadOnlyList<MonitorDescriptor> GetMonitors()
    {
        var list = new List<MonitorDescriptor>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMon, IntPtr _, ref RECT _, IntPtr _) =>
        {
            var d = Describe(hMon);
            if (d != null) list.Add(d);
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static MonitorDescriptor? MonitorFromPhysicalPoint(int x, int y)
    {
        var h = MonitorFromPoint(new POINT { X = x, Y = y }, MONITOR_DEFAULTTONEAREST);
        return h == IntPtr.Zero ? null : Describe(h);
    }

    public static MonitorDescriptor? MonitorOfWindow(IntPtr hwnd)
    {
        var h = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        return h == IntPtr.Zero ? null : Describe(h);
    }

    public static MonitorDescriptor? PrimaryMonitor() => GetMonitors().FirstOrDefault(m => m.IsPrimary) ?? GetMonitors().FirstOrDefault();

    private static MonitorDescriptor? Describe(IntPtr hMon)
    {
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        if (!GetMonitorInfo(hMon, ref info)) return null;
        double scale = 1;
        try
        {
            if (GetDpiForMonitor(hMon, 0, out var dpiX, out _) == 0 && dpiX > 0) scale = dpiX / 96.0;
        }
        catch (DllNotFoundException) { }
        catch (EntryPointNotFoundException) { }
        var b = info.rcMonitor;
        var w = info.rcWork;
        return new MonitorDescriptor(info.szDevice ?? "",
            new PixelRect(b.Left, b.Top, b.Right - b.Left, b.Bottom - b.Top),
            new PixelRect(w.Left, w.Top, w.Right - w.Left, w.Bottom - w.Top),
            (info.dwFlags & MONITORINFOF_PRIMARY) != 0, scale);
    }
}
