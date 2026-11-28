using System.Runtime.InteropServices;

namespace DeskVault.Win32;

/// <summary>
/// Minimal Shell_NotifyIcon wrapper. Callback messages are delivered to the given message window;
/// call <see cref="ProcessMessage"/> from its window procedure.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    public const int CallbackMessage = 0x8000 + 0x44; // WM_APP + 0x44
    private const int NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETVERSION = 4;
    private const int NIF_MESSAGE = 0x1, NIF_ICON = 0x2, NIF_TIP = 0x4;
    private const int WM_LBUTTONUP = 0x0202, WM_LBUTTONDBLCLK = 0x0203, WM_RBUTTONUP = 0x0205, WM_CONTEXTMENU = 0x007B;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public int uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIcon(int message, ref NOTIFYICONDATA data);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string file, int index, IntPtr[]? large, IntPtr[]? small, uint count);

    private readonly IntPtr _hwnd;
    private readonly uint _taskbarCreated;
    private IntPtr _icon;
    private string _tooltip;
    private bool _added;

    public TrayIcon(IntPtr messageWindow, string iconSourceExe, string tooltip)
    {
        _hwnd = messageWindow;
        _tooltip = tooltip;
        _taskbarCreated = NativeMethods.RegisterWindowMessage("TaskbarCreated");
        var small = new IntPtr[1];
        if (ExtractIconEx(iconSourceExe, 0, null, small, 1) > 0) _icon = small[0];
    }

    public event EventHandler? LeftClick;
    public event EventHandler? DoubleClick;
    public event EventHandler? RightClick;

    /// <summary>Explorer restarted (the taskbar was re-created); the desktop icon view was re-created too.</summary>
    public event EventHandler? ExplorerRestarted;

    public void Show()
    {
        var data = Build(NIF_MESSAGE | NIF_ICON | NIF_TIP);
        _added = Shell_NotifyIcon(NIM_ADD, ref data);
        data.uVersion = 4;
        Shell_NotifyIcon(NIM_SETVERSION, ref data);
    }

    public void SetTooltip(string tooltip)
    {
        _tooltip = tooltip;
        if (!_added) return;
        var data = Build(NIF_TIP);
        Shell_NotifyIcon(NIM_MODIFY, ref data);
    }

    public bool ProcessMessage(int msg, IntPtr lParam)
    {
        if (msg == _taskbarCreated && _taskbarCreated != 0)
        {
            // Explorer restarted: re-add the icon.
            Show();
            ExplorerRestarted?.Invoke(this, EventArgs.Empty);
            return true;
        }
        if (msg != CallbackMessage) return false;
        var evt = lParam.ToInt32() & 0xFFFF;
        switch (evt)
        {
            case WM_LBUTTONUP: LeftClick?.Invoke(this, EventArgs.Empty); break;
            case WM_LBUTTONDBLCLK: DoubleClick?.Invoke(this, EventArgs.Empty); break;
            // NOTIFYICON_VERSION_4 reports right clicks (mouse and keyboard) as WM_CONTEXTMENU.
            case WM_CONTEXTMENU: RightClick?.Invoke(this, EventArgs.Empty); break;
            case WM_RBUTTONUP: break;
        }
        return true;
    }

    private NOTIFYICONDATA Build(int flags) => new()
    {
        cbSize = Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _hwnd,
        uID = 1,
        uFlags = flags,
        uCallbackMessage = CallbackMessage,
        hIcon = _icon,
        szTip = _tooltip.Length > 127 ? _tooltip[..127] : _tooltip,
        szInfo = "",
        szInfoTitle = "",
    };

    public void Dispose()
    {
        if (_added)
        {
            var data = Build(0);
            Shell_NotifyIcon(NIM_DELETE, ref data);
            _added = false;
        }
        if (_icon != IntPtr.Zero)
        {
            NativeMethods.DestroyIcon(_icon);
            _icon = IntPtr.Zero;
        }
    }
}
