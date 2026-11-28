using static DeskVault.Win32.NativeMethods;

namespace DeskVault.Win32;

/// <summary>
/// Shows / hides the native desktop icon list view with ShowWindow only (no injection, no
/// re-parenting, no registry change). The state resets automatically when Explorer restarts.
/// </summary>
public static class NativeIconToggle
{
    public static IntPtr FindDesktopListView()
    {
        var progman = FindWindow("Progman", null);
        var defView = progman != IntPtr.Zero ? FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null) : IntPtr.Zero;
        if (defView == IntPtr.Zero)
        {
            // After a wallpaper slideshow / Win+Tab the view lives under one of the WorkerW windows.
            EnumWindows((hwnd, _) =>
            {
                var view = FindWindowEx(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (view != IntPtr.Zero)
                {
                    defView = view;
                    return false;
                }
                return true;
            }, IntPtr.Zero);
        }
        return defView == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
    }

    public static bool IsAvailable => FindDesktopListView() != IntPtr.Zero;

    public static bool AreIconsVisible()
    {
        var lv = FindDesktopListView();
        return lv == IntPtr.Zero || IsWindowVisible(lv);
    }

    /// <returns>True when the list view was found and updated.</returns>
    public static bool SetIconsVisible(bool visible)
    {
        var lv = FindDesktopListView();
        if (lv == IntPtr.Zero) return false;
        ShowWindow(lv, visible ? SW_SHOWNA : SW_HIDE);
        return true;
    }
}
