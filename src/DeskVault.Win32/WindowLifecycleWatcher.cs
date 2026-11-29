using System.Runtime.InteropServices;
using DeskVault.Core.Engine;
using DeskVault.Core.Infrastructure;
using static DeskVault.Win32.NativeMethods;

namespace DeskVault.Win32;

/// <summary>What changed among the top-level windows since the last report.</summary>
[Flags]
public enum WindowChangeKinds
{
    None = 0,
    /// <summary>A window was shown, hidden, destroyed, minimised or restored.</summary>
    Windows = 1,
    /// <summary>Another window became the foreground window.</summary>
    Foreground = 2,
    /// <summary>The user finished moving or resizing a window.</summary>
    Location = 4,
}

/// <summary>
/// Watches top-level windows open, close, minimise and the foreground for the dock with
/// SetWinEventHook(…, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS): out-of-context hooks load nothing into any
/// other process (Explorer included) and are delivered to the installing UI thread. The busy system-wide events are
/// left out on purpose: EVENT_OBJECT_LOCATIONCHANGE also fires for every mouse movement (the cursor object), so a
/// finished move or resize comes from EVENT_SYSTEM_MOVESIZEEND instead; hide and destroy only count for windows the
/// dock shows (<see cref="Track"/>), show only for ordinary unowned top-level windows. Bursts are merged: one
/// <see cref="Changed"/> per quiet period, raised on the thread that created the watcher. Every hook is registered
/// with <see cref="ExitResources"/> and removed on every exit path.
/// </summary>
public sealed class WindowLifecycleWatcher : IDisposable
{
    private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
    private const uint EVENT_SYSTEM_MOVESIZEEND = 0x000B;
    private const uint EVENT_SYSTEM_MINIMIZESTART = 0x0016;
    private const uint EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    private const uint EVENT_OBJECT_DESTROY = 0x8001;
    private const uint EVENT_OBJECT_SHOW = 0x8002;
    private const uint EVENT_OBJECT_HIDE = 0x8003;
    private const uint WINEVENT_OUTOFCONTEXT = 0x0000;
    private const uint WINEVENT_SKIPOWNPROCESS = 0x0002;
    private const int OBJID_WINDOW = 0;
    private const int CHILDID_SELF = 0;
    private const uint GA_ROOT = 2;
    private const uint GW_OWNER = 4;

    private delegate void WinEventProc(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint eventThread, uint eventTime);

    [DllImport("user32.dll")]
    private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventProc proc, uint idProcess, uint idThread, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWinEvent(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hwnd, uint cmd);

    private readonly WinEventProc _proc;
    private readonly IntPtr[] _hooks = new IntPtr[4];
    private readonly IDisposable _exitToken;
    private readonly Debouncer _debouncer;
    private readonly SynchronizationContext? _context;
    private HashSet<IntPtr> _tracked = new();
    private int _pending;

    /// <param name="quietPeriod">How long the windows must stay still before one <see cref="Changed"/> is raised.</param>
    public WindowLifecycleWatcher(TimeSpan quietPeriod)
    {
        _context = SynchronizationContext.Current;
        _debouncer = new Debouncer(quietPeriod, Report);
        _proc = OnEvent;
        _hooks[0] = SetWinEventHook(EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        _hooks[1] = SetWinEventHook(EVENT_SYSTEM_MOVESIZEEND, EVENT_SYSTEM_MOVESIZEEND, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        _hooks[2] = SetWinEventHook(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        _hooks[3] = SetWinEventHook(EVENT_OBJECT_DESTROY, EVENT_OBJECT_HIDE, IntPtr.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        if (_hooks.Any(h => h == IntPtr.Zero)) AppLogger.Warn("SetWinEventHook (window lifecycle) failed for some events");
        _exitToken = ExitResources.Shared.Register("SetWinEventHook (dock window lifecycle)", Unhook);
    }

    public bool IsActive => _hooks.Any(h => h != IntPtr.Zero);

    /// <summary>Raised once per burst of changes (on the creating thread) with everything that changed meanwhile.</summary>
    public event EventHandler<WindowChangeKinds>? Changed;

    /// <summary>The windows the dock currently shows: hiding or destroying one of them is a change, other windows are not.</summary>
    public void Track(IEnumerable<IntPtr> handles) => _tracked = new HashSet<IntPtr>(handles);

    private void OnEvent(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint eventThread, uint eventTime)
    {
        try
        {
            // Only whole windows: carets, cursors, scroll bars and controls also send these events.
            if (hwnd == IntPtr.Zero || idObject != OBJID_WINDOW || idChild != CHILDID_SELF) return;
            WindowChangeKinds kind;
            switch (eventType)
            {
                case EVENT_SYSTEM_FOREGROUND:
                    kind = WindowChangeKinds.Foreground;
                    break;
                case EVENT_SYSTEM_MOVESIZEEND:
                    kind = WindowChangeKinds.Location;
                    break;
                case EVENT_OBJECT_SHOW:
                    // A new ordinary window: top-level, unowned, not a tool window (tooltips and menus are not).
                    if (GetAncestor(hwnd, GA_ROOT) != hwnd || GetWindow(hwnd, GW_OWNER) != IntPtr.Zero) return;
                    if ((GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64() & WS_EX_TOOLWINDOW) != 0) return;
                    kind = WindowChangeKinds.Windows;
                    break;
                default:
                    // Hide, destroy, minimise, restore: only windows the dock shows (a destroyed one can no longer be asked anything).
                    if (!_tracked.Contains(hwnd)) return;
                    kind = WindowChangeKinds.Windows;
                    break;
            }
            Interlocked.Or(ref _pending, (int)kind);
            _debouncer.Trigger();
        }
        catch (Exception ex)
        {
            // Never let an exception escape into the native callback.
            AppLogger.Warn("Window lifecycle handler failed", ex);
        }
    }

    private void Report()
    {
        var kinds = (WindowChangeKinds)Interlocked.Exchange(ref _pending, 0);
        if (kinds == WindowChangeKinds.None) return;
        void Raise(object? _)
        {
            try
            {
                Changed?.Invoke(this, kinds);
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Window lifecycle listener failed", ex);
            }
        }
        if (_context != null) _context.Post(Raise, null);
        else Raise(null);
    }

    private void Unhook()
    {
        for (var i = 0; i < _hooks.Length; i++)
        {
            var h = Interlocked.Exchange(ref _hooks[i], IntPtr.Zero);
            if (h != IntPtr.Zero) UnhookWinEvent(h);
        }
        _debouncer.Dispose();
    }

    public void Dispose() => _exitToken.Dispose();
}
