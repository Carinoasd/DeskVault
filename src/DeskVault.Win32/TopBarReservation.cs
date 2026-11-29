using System.Runtime.InteropServices;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;

namespace DeskVault.Win32;

/// <summary>
/// The top bar's reserved strip at the top of a monitor, through Windows' "application desktop toolbar" API like any
/// docked toolbar: ABM_NEW registers the bar's own window, ABM_QUERYPOS / ABM_SETPOS reserve its height so maximised
/// windows start below it, ABM_REMOVE gives the space back (on close, when turned off, and from the exit list on every
/// exit path; safe on any thread and more than once). Nothing else: the taskbar is never looked up, hidden or changed,
/// and its auto-hide or state are never set.
/// </summary>
public sealed class TopBarReservation : IDisposable
{
    private const uint ABM_NEW = 0x00000000;
    private const uint ABM_REMOVE = 0x00000001;
    private const uint ABM_QUERYPOS = 0x00000002;
    private const uint ABM_SETPOS = 0x00000003;
    private const uint ABE_TOP = 1;

    /// <summary>Notifications sent to the bar with <see cref="CallbackMessage"/> (wParam).</summary>
    public const int ABN_POSCHANGED = 0x0000001;
    public const int ABN_FULLSCREENAPP = 0x0000002;

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public NativeMethods.RECT rc;
        public IntPtr lParam;
    }

    [DllImport("shell32.dll")]
    private static extern UIntPtr SHAppBarMessage(uint message, ref APPBARDATA data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    private readonly IntPtr _hwnd;
    private int _registered;

    /// <summary>The message the shell sends the bar its notifications with.</summary>
    public static uint CallbackMessage { get; } = RegisterWindowMessage("DeskVault.TopBar.AppBar");

    public TopBarReservation(IntPtr hwnd)
    {
        _hwnd = hwnd;
        var data = Data();
        data.uCallbackMessage = CallbackMessage;
        if (SHAppBarMessage(ABM_NEW, ref data) != UIntPtr.Zero) _registered = 1;
        else AppLogger.Warn("The top bar could not reserve its space (ABM_NEW); it is shown over the screen's top edge instead");
    }

    public bool IsRegistered => Volatile.Read(ref _registered) == 1;

    /// <summary>Reserves <paramref name="heightPx"/> along the top of <paramref name="monitor"/>; returns the rectangle granted.</summary>
    public PixelRect Reserve(PixelRect monitor, int heightPx)
    {
        var data = Data();
        data.uEdge = ABE_TOP;
        data.rc = new NativeMethods.RECT { Left = (int)monitor.Left, Top = (int)monitor.Top, Right = (int)monitor.Right, Bottom = (int)monitor.Top + heightPx };
        if (IsRegistered)
        {
            SHAppBarMessage(ABM_QUERYPOS, ref data);
            data.rc.Bottom = data.rc.Top + heightPx;
            SHAppBarMessage(ABM_SETPOS, ref data);
        }
        return new PixelRect(data.rc.Left, data.rc.Top, data.rc.Right - data.rc.Left, data.rc.Bottom - data.rc.Top);
    }

    /// <summary>Gives the space back (once).</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _registered, 0) != 1) return;
        var data = Data();
        SHAppBarMessage(ABM_REMOVE, ref data);
    }

    private APPBARDATA Data() => new() { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = _hwnd };
}
