namespace DeskVault.Win32;

/// <summary>Dark title bar and border for standard windows (Windows 10 build 18362+ and Windows 11).</summary>
public static class WindowTheme
{
    /// <returns>False on Windows builds without the attribute (the title bar then keeps the system colours).</returns>
    public static bool SetDarkTitleBar(IntPtr hwnd, bool dark)
    {
        if (hwnd == IntPtr.Zero) return false;
        var value = dark ? 1 : 0;
        try
        {
            if (NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, ref value, sizeof(int)) == 0) return true;
            return NativeMethods.DwmSetWindowAttribute(hwnd, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE_BEFORE_20H1, ref value, sizeof(int)) == 0;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException)
        {
            return false;
        }
    }

    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;

    /// <summary>Rounded corners for a borderless window on Windows 11; Windows 10 ignores the attribute (square corners).</summary>
    public static bool TryRoundCorners(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return false;
        var value = DWMWCP_ROUND;
        try
        {
            return NativeMethods.DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref value, sizeof(int)) == 0;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }
}
