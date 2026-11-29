using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using DeskVault.App.Controls;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Layout;
using DeskVault.Core.Models;
using DeskVault.Win32;
using Microsoft.Win32;

namespace DeskVault.App.Services;

/// <summary>
/// "Hide the Windows desktop icons while DeskVault runs": ShowWindow on the desktop list view only, shown again on
/// exit. Sandboxed runs (DESKVAULT_DESKTOP) keep the switch but never touch the real desktop.
/// </summary>
public sealed class NativeIconService
{
    public bool IsAvailable => NativeIconToggle.IsAvailable;

    public bool AreIconsVisible => NativeIconToggle.AreIconsVisible();

    /// <summary>The switch shown in the wizard, the dashboard, the box menu and the tray menu.</summary>
    public bool HideWhileRunning => AppHost.Current.Settings.HideNativeIcons;

    public event EventHandler? Changed;

    /// <returns>False when the desktop icon view could not be found (the switch is left unchanged).</returns>
    public bool SetHideWhileRunning(bool hide)
    {
        var s = AppHost.Current.Settings;
        if (DataPaths.IsSandboxed) AppLogger.Info("Sandbox: the real desktop icons are left untouched.");
        else if (NativeIconToggle.SetIconsVisible(!hide)) s.NativeIconsHiddenByApp = hide;
        else return false;
        s.HideNativeIcons = hide;
        AppHost.Current.SaveSettings();
        Changed?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>Startup and Explorer restarts: hides the icons again while the switch is on.</summary>
    public void ApplyPreference()
    {
        var s = AppHost.Current.Settings;
        if (!s.HideNativeIcons || DataPaths.IsSandboxed || !AreIconsVisible) return;
        if (!NativeIconToggle.SetIconsVisible(false)) return;
        s.NativeIconsHiddenByApp = true;
        AppHost.Current.SaveSettings();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>When Explorer restarted while we were hidden, the flag is stale: clear it.</summary>
    public void RecoverAfterCrash()
    {
        var s = AppHost.Current.Settings;
        if (s.NativeIconsHiddenByApp && AreIconsVisible)
        {
            s.NativeIconsHiddenByApp = false;
            AppHost.Current.SaveSettings();
        }
    }

    public void RestoreIfHiddenByApp()
    {
        var s = AppHost.Current.Settings;
        if (!s.NativeIconsHiddenByApp) return;
        NativeIconToggle.SetIconsVisible(true);
        s.NativeIconsHiddenByApp = false;
        AppHost.Current.Repository.SaveSettings(s);
    }
}

public enum HotkeyKind { Search = 1, DropShelf = 2, ToggleDesktop = 3, Launchpad = 4 }

/// <summary>Global hotkeys (RegisterHotKey) configured in settings.</summary>
public sealed class HotkeyService : IDisposable
{
    private readonly GlobalHotkeyManager _manager;
    private readonly Dictionary<HotkeyKind, Action> _handlers = new();

    public HotkeyService(MessageWindow window)
    {
        _manager = new GlobalHotkeyManager(window.Handle);
        _manager.HotkeyPressed += (_, id) =>
        {
            if (_handlers.TryGetValue((HotkeyKind)id, out var handler)) handler();
        };
        window.AddHandler((msg, wParam, _) => _manager.ProcessMessage(msg, wParam));
    }

    public void SetHandler(HotkeyKind kind, Action handler) => _handlers[kind] = handler;

    /// <summary>Registers the hotkeys; returns the gestures that could not be registered.</summary>
    public IReadOnlyList<string> RegisterFromSettings()
    {
        var s = AppHost.Current.Settings;
        var failed = new List<string>();
        Register(HotkeyKind.Search, s.HotkeySearch, failed);
        Register(HotkeyKind.DropShelf, s.HotkeyDropShelf, failed);
        Register(HotkeyKind.ToggleDesktop, s.HotkeyToggleDesktop, failed);
        // Alt+L only while the dock is on: upgrading from 1.1 never takes a new key away from other programs.
        Register(HotkeyKind.Launchpad, s.DockEnabled ? s.HotkeyLaunchpad : "", failed);
        if (failed.Count > 0) ToastService.ShowInfo(Loc.T("S.Toast.HotkeyConflict"), string.Join("、", failed));
        return failed;
    }

    private void Register(HotkeyKind kind, string text, List<string> failed)
    {
        _manager.Unregister((int)kind);
        if (string.IsNullOrWhiteSpace(text)) return;
        if (!HotkeyGesture.TryParse(text, out var gesture) || !TryGetVirtualKey(gesture.Key, out var vk) || !_manager.Register((int)kind, gesture, vk))
            failed.Add(text);
    }

    public static bool TryGetVirtualKey(string keyName, out int vk)
    {
        vk = 0;
        if (!Enum.TryParse<Key>(keyName, true, out var key)) return false;
        vk = KeyInterop.VirtualKeyFromKey(key);
        return vk != 0;
    }

    public void Dispose() => _manager.Dispose();
}

/// <summary>Monitor topology changes, named layout snapshots and off-screen window rescue.</summary>
public sealed class LayoutService : IDisposable
{
    private readonly DispatcherTimer _debounce;

    public LayoutService()
    {
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1500) };
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            OnDisplayChanged();
        };
    }

    public void Start() => SystemEvents.DisplaySettingsChanged += OnSystemDisplayChanged;

    private void OnSystemDisplayChanged(object? sender, EventArgs e) =>
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            _debounce.Stop();
            _debounce.Start();
        });

    public IReadOnlyList<MonitorDescriptor> Monitors => DesktopLayerHelper.GetMonitors();

    public string CurrentSignature => ScreenClamp.Signature(Monitors);

    public PixelRect PrimaryWorkArea => (DesktopLayerHelper.PrimaryMonitor()?.WorkArea) ?? new PixelRect(0, 0, 1920, 1040);

    public double PrimaryScale => DesktopLayerHelper.PrimaryMonitor()?.DpiScale ?? 1;

    public static IEnumerable<(string Kind, long Id, DesktopGlassWindow Window)> AllWindows()
    {
        var host = AppHost.Current;
        if (host.Shelves != null)
            foreach (var (id, w) in host.Shelves.Windows) yield return ("box", id, w);
        foreach (var extra in ExtraWindows) foreach (var item in extra()) yield return item;
    }

    /// <summary>Other managers (notes) register their windows here.</summary>
    public static readonly List<Func<IEnumerable<(string Kind, long Id, DesktopGlassWindow Window)>>> ExtraWindows = new();

    private void OnDisplayChanged()
    {
        var settings = AppHost.Current.Settings;
        if (settings.AutoApplySnapshots)
        {
            var snap = AppHost.Current.Repository.FindSnapshotForSignature(CurrentSignature);
            if (snap != null)
            {
                Apply(snap);
                return;
            }
        }
        ClampAll();
    }

    /// <summary>Pulls every window back onto a connected monitor (e.g. after unplugging a screen).</summary>
    public void ClampAll()
    {
        var monitors = Monitors;
        if (monitors.Count == 0) return;
        foreach (var (_, _, w) in AllWindows())
        {
            var b = w.ExpandedBounds;
            var clamped = ScreenClamp.Clamp(b, monitors);
            if (clamped != b) w.SetBounds(clamped, w.IsCollapsed, persist: true);
        }
    }

    public LayoutSnapshot SaveSnapshot(string name)
    {
        var snap = new LayoutSnapshot { Name = name, MonitorSignature = CurrentSignature, CreatedAt = DateTime.Now };
        foreach (var (kind, id, w) in AllWindows())
        {
            var b = w.ExpandedBounds;
            snap.Placements.Add(new WindowPlacement { Kind = kind, Id = id, X = b.X, Y = b.Y, Width = b.Width, Height = b.Height, IsCollapsed = w.IsCollapsed });
        }
        AppHost.Current.Repository.InsertSnapshot(snap);
        return snap;
    }

    public void Apply(LayoutSnapshot snapshot)
    {
        var monitors = Monitors;
        var windows = AllWindows().ToList();
        // Every box and note of the snapshot is stored in one transaction.
        AppHost.Current.Repository.RunInTransaction(() =>
        {
            foreach (var p in snapshot.Placements)
            {
                var match = windows.FirstOrDefault(w => w.Kind == p.Kind && w.Id == p.Id);
                if (match.Window == null) continue;
                var rect = ScreenClamp.Clamp(new PixelRect(p.X, p.Y, p.Width, p.Height), monitors);
                match.Window.SetBounds(rect, p.IsCollapsed, persist: true);
            }
        });
    }

    public void Dispose()
    {
        SystemEvents.DisplaySettingsChanged -= OnSystemDisplayChanged;
        _debounce.Stop();
    }
}
