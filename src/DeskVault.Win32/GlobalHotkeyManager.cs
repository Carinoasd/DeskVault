using DeskVault.Core.Infrastructure;
using static DeskVault.Win32.NativeMethods;

namespace DeskVault.Win32;

/// <summary>RegisterHotKey wrapper bound to one message window (no keyboard hooks).</summary>
public sealed class GlobalHotkeyManager : IDisposable
{
    private const uint MOD_NOREPEAT = 0x4000;
    private readonly IntPtr _hwnd;
    private readonly Dictionary<int, HotkeyGesture> _registered = new();

    public GlobalHotkeyManager(IntPtr messageWindow) => _hwnd = messageWindow;

    public event EventHandler<int>? HotkeyPressed;

    /// <param name="virtualKey">Win32 virtual-key code.</param>
    /// <returns>False when the combination is already taken by another application.</returns>
    public bool Register(int id, HotkeyGesture gesture, int virtualKey)
    {
        Unregister(id);
        var ok = RegisterHotKey(_hwnd, id, (uint)gesture.Modifiers | MOD_NOREPEAT, (uint)virtualKey);
        if (ok) _registered[id] = gesture;
        return ok;
    }

    public void Unregister(int id)
    {
        if (_registered.Remove(id)) UnregisterHotKey(_hwnd, id);
    }

    public void UnregisterAll()
    {
        foreach (var id in _registered.Keys.ToList()) Unregister(id);
    }

    /// <summary>Call from the message window procedure.</summary>
    public bool ProcessMessage(int msg, IntPtr wParam)
    {
        if (msg != WM_HOTKEY) return false;
        var id = wParam.ToInt32();
        if (!_registered.ContainsKey(id)) return false;
        HotkeyPressed?.Invoke(this, id);
        return true;
    }

    public void Dispose() => UnregisterAll();
}
