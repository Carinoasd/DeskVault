using System.Windows;
using System.Windows.Automation;
using DeskVault.Core.Infrastructure;
using DeskVault.Win32;

namespace DeskVault.App.Services;

/// <summary>
/// Two desktop habits, each with its own switch and hooked only while it is on:
/// <list type="bullet">
/// <item>Win+D / "Show desktop" keeps the boxes and notes visible: when the desktop becomes the foreground window
/// and lies in front of them, they are shown right above it without being activated; the next program that comes
/// forward sends them back to the bottom.</item>
/// <item>A double click on empty wallpaper hides / shows every box and note.</item>
/// </list>
/// Turning a switch off removes its hook at once; every hook is also registered with <see cref="ExitResources"/>.
/// </summary>
public sealed class DesktopBehaviorService : IDisposable
{
    private DesktopForegroundWatcher? _foreground;
    private DesktopDoubleClickDetector? _doubleClick;
    private bool _checkingIcon;

    public void Start()
    {
        Apply();
        AppHost.Current.SettingsChanged += OnSettingsChanged;
    }

    private void OnSettingsChanged(object? sender, EventArgs e) => Apply();

    public bool ShowDesktopHookActive => _foreground?.IsActive == true;
    public bool DoubleClickHookActive => _doubleClick?.IsActive == true;

    private void Apply()
    {
        var s = AppHost.Current.Settings;
        if (s.KeepVisibleOnShowDesktop && _foreground == null)
        {
            _foreground = new DesktopForegroundWatcher();
            _foreground.DesktopActivated += OnDesktopActivated;
            _foreground.OtherActivated += OnOtherActivated;
        }
        else if (!s.KeepVisibleOnShowDesktop && _foreground != null)
        {
            _foreground.Dispose();
            _foreground = null;
            ReturnAll();
        }

        if (s.DoubleClickDesktopToggle && _doubleClick == null) _doubleClick = new DesktopDoubleClickDetector(OnHookDoubleClick);
        else if (!s.DoubleClickDesktopToggle && _doubleClick != null)
        {
            _doubleClick.Dispose();
            _doubleClick = null;
        }
    }

    // ------------------------------------------------------------------ Win+D

    private void OnDesktopActivated(object? sender, IntPtr desktop)
    {
        var host = AppHost.Current;
        if (!host.DesktopWindowsVisible) return;
        foreach (var (_, _, w) in LayoutService.AllWindows())
        {
            var hwnd = w.Handle;
            if (!w.IsVisible || hwnd == IntPtr.Zero) continue;
            // Only when "show desktop" really covered the window (a plain click on the wallpaper changes nothing).
            if (DesktopLayerHelper.IsMinimized(hwnd) || !DesktopLayerHelper.IsShown(hwnd) || DesktopLayerHelper.IsBelow(hwnd, desktop)) w.ShowAboveDesktop();
        }
    }

    private void OnOtherActivated(object? sender, IntPtr hwnd) => ReturnAll();

    private static void ReturnAll()
    {
        foreach (var (_, _, w) in LayoutService.AllWindows())
            if (w.IsAboveDesktop) w.ReturnToDesktopLayer();
    }

    // ------------------------------------------------------------------ double click on the wallpaper

    /// <summary>Hook thread: only posts the point to the UI thread.</summary>
    private void OnHookDoubleClick(int x, int y) => Application.Current?.Dispatcher.BeginInvoke(() => OnDoubleClick(x, y));

    private void OnDoubleClick(int x, int y)
    {
        if (!AppHost.Current.Settings.DoubleClickDesktopToggle || _checkingIcon) return;
        // Quiet mode: a double click inside a full-screen game or video must never hide or show the boxes.
        if (AppHost.Current.Quiet?.IsQuiet == true) return;
        if (!DesktopHitTest.IsDesktopSurface(x, y, out var onIconView)) return;
        if (!onIconView)
        {
            AppHost.Current.ToggleDesktopWindows();
            return;
        }
        // Visible desktop icons: a double click on an icon opens it in Explorer and must not toggle anything.
        _checkingIcon = true;
        Task.Run(() => IsOnDesktopIcon(x, y)).ContinueWith(t =>
        {
            _checkingIcon = false;
            if (t.IsCompletedSuccessfully && !t.Result) AppHost.Current.ToggleDesktopWindows();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>UI Automation (the accessibility API, read-only): is there a desktop icon (list item) under the point?</summary>
    private static bool IsOnDesktopIcon(int x, int y)
    {
        try
        {
            var element = AutomationElement.FromPoint(new Point(x, y));
            for (var i = 0; element != null && i < 3; i++)
            {
                if (element.Current.ControlType == ControlType.ListItem) return true;
                if (element.Current.ControlType == ControlType.List) return false;
                element = TreeWalker.ControlViewWalker.GetParent(element);
            }
            return false;
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or InvalidOperationException or ArgumentException or System.Runtime.InteropServices.COMException)
        {
            // When in doubt, do nothing.
            AppLogger.Warn("Desktop icon check failed", ex);
            return true;
        }
    }

    public void Dispose()
    {
        AppHost.Current.SettingsChanged -= OnSettingsChanged;
        _doubleClick?.Dispose();
        _doubleClick = null;
        _foreground?.Dispose();
        _foreground = null;
    }
}
