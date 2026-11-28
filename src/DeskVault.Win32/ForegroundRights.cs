using System.Runtime.InteropServices;

namespace DeskVault.Win32;

/// <summary>
/// A second DeskVault started from Explorer owns the foreground; before it hands a file to the running instance it
/// lets that instance bring its restore confirmation to the front (otherwise Windows only flashes the taskbar).
/// </summary>
public static class ForegroundRights
{
    private const int ASFW_ANY = -1;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int processId);

    /// <summary>Allows the next foreground change by another process (the running DeskVault); one-shot.</summary>
    public static void AllowNextActivation() => AllowSetForegroundWindow(ASFW_ANY);
}
