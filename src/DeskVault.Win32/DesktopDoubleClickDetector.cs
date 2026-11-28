using System.ComponentModel;
using System.Runtime.InteropServices;
using DeskVault.Core.Infrastructure;

namespace DeskVault.Win32;

/// <summary>
/// Double click on the wallpaper. A low-level mouse hook (WH_MOUSE_LL: runs in DeskVault, loads nothing into other
/// processes) on its own background thread with its own message loop, so a busy UI thread can never slow the system
/// pointer down. The callback only compares timestamps and coordinates (<see cref="DoubleClickTracker"/>) and passes
/// a candidate point on; whether it really hit empty wallpaper is checked later on the UI thread.
/// Installed only while the setting is on; removed on every exit path through <see cref="ExitResources"/>.
/// </summary>
public sealed class DesktopDoubleClickDetector : IDisposable
{
    private const int WH_MOUSE_LL = 14;
    private const int WM_LBUTTONDOWN = 0x0201;
    private const int WM_RBUTTONDOWN = 0x0204;
    private const int WM_MBUTTONDOWN = 0x0207;
    private const int WM_QUIT = 0x0012;
    private const int SM_CXDOUBLECLK = 36;

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public int X, Y;
        public uint MouseData, Flags, Time;
        public IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr Hwnd;
        public uint Message;
        public IntPtr WParam, LParam;
        public uint Time;
        public int X, Y;
    }

    private delegate IntPtr LowLevelMouseProc(int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc proc, IntPtr hMod, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG msg, IntPtr hwnd, uint min, uint max);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostThreadMessage(uint threadId, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);

    private readonly LowLevelMouseProc _proc;
    private readonly DoubleClickTracker _tracker;
    private readonly Action<int, int> _onDoubleClick;
    private readonly ManualResetEventSlim _started = new();
    private readonly Thread _thread;
    private readonly IDisposable _exitToken;
    private IntPtr _hook;
    private uint _threadId;

    /// <param name="onDoubleClick">Receives the physical screen point on the hook thread; must only post work elsewhere.</param>
    public DesktopDoubleClickDetector(Action<int, int> onDoubleClick)
    {
        _onDoubleClick = onDoubleClick;
        // The spec allows at most 4 px between the two presses (the system double-click rectangle when it is smaller).
        _tracker = new DoubleClickTracker(GetDoubleClickTime(), Math.Min(4, Math.Max(1, GetSystemMetrics(SM_CXDOUBLECLK) / 2)));
        _proc = HookProc;
        _thread = new Thread(Run) { IsBackground = true, Name = "DeskVault desktop double-click hook" };
        _thread.Start();
        _started.Wait(TimeSpan.FromSeconds(5));
        _exitToken = ExitResources.Shared.Register("SetWindowsHookEx (WH_MOUSE_LL)", Release);
    }

    public bool IsActive => _hook != IntPtr.Zero;

    private void Run()
    {
        _threadId = GetCurrentThreadId();
        _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero) AppLogger.Warn("WH_MOUSE_LL hook failed", new Win32Exception(Marshal.GetLastWin32Error()));
        _started.Set();
        if (_hook == IntPtr.Zero) return;
        // The hook callbacks are delivered through this loop; WM_QUIT (from Release) ends it.
        while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0)
        {
        }
        Unhook();
    }

    private IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            var msg = wParam.ToInt32();
            if (msg == WM_LBUTTONDOWN)
            {
                var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                if (_tracker.OnButtonDown(info.X, info.Y, info.Time))
                {
                    try
                    {
                        _onDoubleClick(info.X, info.Y);
                    }
                    catch (Exception ex)
                    {
                        AppLogger.Warn("Double-click handler failed", ex);
                    }
                }
            }
            else if (msg is WM_RBUTTONDOWN or WM_MBUTTONDOWN)
            {
                _tracker.Reset();
            }
        }
        return CallNextHookEx(_hook, code, wParam, lParam);
    }

    private void Unhook()
    {
        var h = Interlocked.Exchange(ref _hook, IntPtr.Zero);
        if (h != IntPtr.Zero) UnhookWindowsHookEx(h);
    }

    /// <summary>Removes the hook at once (safe on any thread) and ends the hook thread.</summary>
    private void Release()
    {
        Unhook();
        if (_threadId != 0) PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        if (Thread.CurrentThread != _thread) _thread.Join(TimeSpan.FromSeconds(2));
    }

    public void Dispose()
    {
        _exitToken.Dispose();
        _started.Dispose();
    }
}
