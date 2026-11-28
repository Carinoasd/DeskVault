using System.Windows.Interop;

namespace DeskVault.App.Services;

/// <summary>
/// Hidden top-level window that receives WM_HOTKEY, tray callbacks and broadcast messages
/// (e.g. TaskbarCreated after an Explorer restart).
/// </summary>
public sealed class MessageWindow : IDisposable
{
    private readonly HwndSource _source;
    private readonly List<Func<int, IntPtr, IntPtr, bool>> _handlers = new();

    public MessageWindow()
    {
        var p = new HwndSourceParameters("DeskVaultMessageWindow")
        {
            Width = 0,
            Height = 0,
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP, never shown
            ExtendedWindowStyle = 0x00000080, // WS_EX_TOOLWINDOW
        };
        _source = new HwndSource(p);
        _source.AddHook(WndProc);
    }

    public IntPtr Handle => _source.Handle;

    /// <summary>Handler gets (msg, wParam, lParam) and returns true when it consumed the message.</summary>
    public void AddHandler(Func<int, IntPtr, IntPtr, bool> handler) => _handlers.Add(handler);

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        foreach (var h in _handlers)
        {
            if (h(msg, wParam, lParam))
            {
                handled = true;
                break;
            }
        }
        return IntPtr.Zero;
    }

    public void Dispose() => _source.Dispose();
}
