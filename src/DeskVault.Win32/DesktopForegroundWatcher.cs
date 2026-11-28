using System.Runtime.InteropServices;
using System.Text;
using DeskVault.Core.Infrastructure;

namespace DeskVault.Win32;

/// <summary>
/// Watches foreground changes with SetWinEventHook(EVENT_SYSTEM_FOREGROUND, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS):
/// an out-of-context hook that loads nothing into other processes and is delivered to the installing (UI) thread.
/// "Show desktop" (Win+D, the corner button) makes the desktop window (Progman / WorkerW) the foreground window.
/// The hook is registered with <see cref="ExitResources"/> and removed on every exit path.
/// </summary>
public sealed class DesktopForegroundWatcher : IDisposable
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;

    private delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint eventThread, uint eventTime);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventProc proc, uint idProcess, uint idThread, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hook);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int max);

    // Kept in a field: the delegate must live as long as the hook.
    private readonly WinEventProc _proc;
    private IntPtr _hook;
    private readonly IDisposable _exitToken;

    public DesktopForegroundWatcher()
    {
        _proc = OnEvent;
        _hook = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        if (_hook == IntPtr.Zero) AppLogger.Warn("SetWinEventHook(EVENT_SYSTEM_FOREGROUND) failed");
        _exitToken = ExitResources.Shared.Register("SetWinEventHook (foreground)", Unhook);
    }

    public bool IsActive => _hook != IntPtr.Zero;

    /// <summary>The desktop (Progman / WorkerW) became the foreground window; the argument is its handle.</summary>
    public event EventHandler<IntPtr>? DesktopActivated;

    /// <summary>Another program's window became the foreground window.</summary>
    public event EventHandler<IntPtr>? OtherActivated;

    private void OnEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint eventThread, uint eventTime)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            if (IsDesktopWindow(hwnd)) DesktopActivated?.Invoke(this, hwnd);
            else OtherActivated?.Invoke(this, hwnd);
        }
        catch (Exception ex)
        {
            // Never let an exception escape into the native callback.
            AppLogger.Warn("Foreground handler failed", ex);
        }
    }

    public static string ClassNameOf(IntPtr hwnd)
    {
        var sb = new StringBuilder(64);
        return GetClassName(hwnd, sb, sb.Capacity) > 0 ? sb.ToString() : "";
    }

    public static bool IsDesktopWindow(IntPtr hwnd) => ClassNameOf(hwnd) is "Progman" or "WorkerW";

    private void Unhook()
    {
        var h = Interlocked.Exchange(ref _hook, IntPtr.Zero);
        if (h != IntPtr.Zero) UnhookWinEvent(h);
    }

    public void Dispose() => _exitToken.Dispose();
}
