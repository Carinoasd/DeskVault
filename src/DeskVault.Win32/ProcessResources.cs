using System.Runtime.InteropServices;

namespace DeskVault.Win32;

/// <summary>GDI and USER object counts of this process (read-only), for the sandbox resource check.</summary>
public static class ProcessResources
{
    private const uint GR_GDIOBJECTS = 0;
    private const uint GR_USEROBJECTS = 1;

    [DllImport("user32.dll")]
    private static extern uint GetGuiResources(IntPtr process, uint flags);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    public static uint GdiObjects() => GetGuiResources(GetCurrentProcess(), GR_GDIOBJECTS);

    public static uint UserObjects() => GetGuiResources(GetCurrentProcess(), GR_USEROBJECTS);
}
