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
        _icon.ExplorerRestarted += (_, _) => ReapplyNativeIconsSoon();
        Loc.LanguageChanged += (_, _) => _icon.SetTooltip(Loc.T("S.Tray.Tooltip"));
    }

    /// <summary>A restarted Explorer shows its icons again; hide them once its desktop view exists.</summary>
    private static void ReapplyNativeIconsSoon()
    {
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            AppHost.Current.NativeIcons.ApplyPreference();
        };
        timer.Start();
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
            .Item("S.Tray.OpenDashboard", "\uE713", () => DashboardLauncher.Show())
            .Separator()
            .Item("S.Tray.Search", "\uE721", () => host.Search?.Toggle(), gesture: s.HotkeySearch)
            .Item("S.Tray.DropShelf", "\uE7B8", () => host.DropShelf?.ToggleAtCursor(), gesture: s.HotkeyDropShelf)
            .Item("S.Tray.Launchpad", "\uE8FC", Views.LaunchpadWindow.Toggle, gesture: s.DockEnabled ? s.HotkeyLaunchpad : null)
            .Check("S.Tray.Dock", s.DockEnabled, () =>
            {
                s.DockEnabled = !s.DockEnabled;
                host.SaveSettings();
            })
            .Check("S.Tray.TopBar", s.TopBarEnabled, () =>
            {
                s.TopBarEnabled = !s.TopBarEnabled;
                host.SaveSettings();
            })
            .Item("S.Tidy.Preview", "\uE8B3", DryRunPreviewDialog.ShowSuggested)
            .Sub("S.Nav.Workspaces", "\uE7C4", WorkspaceMenu)
            .Separator()
            .Item(host.DesktopWindowsVisible ? "S.Tray.HideDesktop" : "S.Tray.ShowDesktop", "\uE7B3", host.ToggleDesktopWindows, gesture: s.HotkeyToggleDesktop)
            .Check("S.NativeIcons.Hide", host.NativeIcons.HideWhileRunning, () => ShelfCommands.SetHideNativeIcons(!host.NativeIcons.HideWhileRunning),
                host.NativeIcons.IsAvailable)
            .Note("S.NativeIcons.Note")
            .Sub("S.Tidy.Pause", "\uE769", sub =>
            {
                sub.Item("S.Tidy.Pause1h", null, () => SetPause(DateTime.Now.AddHours(1)));
                sub.Item("S.Tidy.PauseToday", null, () => SetPause(DateTime.Today.AddDays(1)));
                sub.Item("S.Tidy.Resume", null, () => SetPause(null), paused);
            })
            .Sub("S.Quiet.Menu", "\uE708", QuietMenu)
            .Separator()
            .Item("S.Tray.Exit", "\uE7E8", App.ExitApplication);
        var anchor = EnsureHost();
        anchor.Activate();
        m.Menu.PlacementTarget = anchor;
        m.Open(null);
    }

    /// <summary>One item per workspace (tray and box menus).</summary>
    /// <summary>Quiet mode: for an hour or until turned off by hand, and the automatic full-screen switch.</summary>
    public static void QuietMenu(MenuBuilder sub)
    {
        var host = AppHost.Current;
        var quiet = host.Quiet;
        var s = host.Settings;
        sub.Item("S.Quiet.OneHour", null, () => quiet?.QuietFor(TimeSpan.FromHours(1)));
        sub.Item("S.Quiet.UntilOff", null, () => quiet?.QuietFor(null));
        sub.Item("S.Quiet.End", null, () => quiet?.EndManual(), quiet?.IsManual == true);
        sub.Separator();
        sub.Check("S.Quiet.Auto", s.QuietOnFullScreen, () =>
        {
            s.QuietOnFullScreen = !s.QuietOnFullScreen;
            host.SaveSettings();
            quiet?.Evaluate();
        });
    }

    public static void WorkspaceMenu(MenuBuilder sub)
    {
        foreach (var w in AppHost.Current.Repository.GetWorkspaces())
        {
            var id = w.Id;
            sub.Item("S.Ws.Launch", null, () => WorkspaceLauncher.Launch(id), w.Entries.Count > 0, headerOverride: w.Name);
        }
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
