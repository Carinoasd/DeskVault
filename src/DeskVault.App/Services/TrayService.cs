using System.Windows;
using System.Windows.Interop;
using DeskVault.App.Controls;
using DeskVault.App.Views;
using DeskVault.Win32;

namespace DeskVault.App.Services;

/// <summary>Notification-area icon with the DeskVault menu (Shell_NotifyIcon, no WinForms).</summary>
public sealed class TrayService : IDisposable
{
    private readonly TrayIcon _icon;
    private Window? _menuHost;

    public TrayService(MessageWindow window)
    {
        _icon = new TrayIcon(window.Handle, AppHost.ExecutablePath, "DeskVault");
        window.AddHandler((msg, _, lParam) => _icon.ProcessMessage(msg, lParam));
        _icon.LeftClick += (_, _) => DashboardLauncher.Show();
        _icon.RightClick += (_, _) => ShowMenu();
        Loc.LanguageChanged += (_, _) => _icon.SetTooltip(Loc.T("S.Tray.Tooltip"));
    }

    public void Show()
    {
        _icon.Show();
        _icon.SetTooltip(Loc.T("S.Tray.Tooltip"));
    }

    /// <summary>A WPF context menu needs a foreground owner so it closes when clicking elsewhere.</summary>
    private Window EnsureHost()
    {
        if (_menuHost != null) return _menuHost;
        _menuHost = new Window
        {
            Width = 1,
            Height = 1,
            Left = -100,
            Top = -100,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = System.Windows.Media.Brushes.Transparent,
            ShowInTaskbar = false,
            ShowActivated = true,
            Topmost = true,
        };
        _menuHost.SourceInitialized += (_, _) => DesktopLayerHelper.ApplyToolWindowStyle(new WindowInteropHelper(_menuHost).Handle);
        _menuHost.Show();
        return _menuHost;
    }

    public void ShowMenu()
    {
        var host = AppHost.Current;
        var s = host.Settings;
        var paused = s.IsTidyPaused(DateTime.Now);
        var m = new MenuBuilder()
            .Item("S.Tray.OpenDashboard", "", () => DashboardLauncher.Show())
            .Separator()
            .Item("S.Tray.Search", "", () => host.Search?.Toggle(), gesture: s.HotkeySearch)
            .Item("S.Tray.DropShelf", "", () => host.DropShelf?.ToggleAtCursor(), gesture: s.HotkeyDropShelf)
            .Item("S.Tidy.Preview", "", DryRunPreviewDialog.ShowSuggested)
            .Separator()
            .Item(host.DesktopWindowsVisible ? "S.Tray.HideDesktop" : "S.Tray.ShowDesktop", "", host.ToggleDesktopWindows, gesture: s.HotkeyToggleDesktop)
            .Item("S.Tray.ToggleNativeIcons", "", () => host.NativeIcons.Toggle(), host.NativeIcons.IsAvailable)
            .Sub("S.Tidy.Pause", "", sub =>
            {
                sub.Item("S.Tidy.Pause1h", null, () => SetPause(DateTime.Now.AddHours(1)));
                sub.Item("S.Tidy.PauseToday", null, () => SetPause(DateTime.Today.AddDays(1)));
                sub.Item("S.Tidy.Resume", null, () => SetPause(null), paused);
            })
            .Separator()
            .Item("S.Tray.Exit", "", App.ExitApplication);
        var anchor = EnsureHost();
        anchor.Activate();
        m.Menu.PlacementTarget = anchor;
        m.Open(null);
    }

    private static void SetPause(DateTime? until)
    {
        AppHost.Current.Settings.TidyPausedUntil = until;
        AppHost.Current.SaveSettings();
        ToastService.ShowInfo(until == null ? Loc.T("S.Tidy.Running") : Loc.F("S.Tidy.PausedUntil", until.Value.ToString("g")), "");
    }

    public void Dispose()
    {
        _icon.Dispose();
        _menuHost?.Close();
    }
}
