using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DeskVault.App.Controls;
using DeskVault.App.Views;
using DeskVault.Core.Dock;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Core.Notes;
using DeskVault.Win32;
using Microsoft.Win32;

namespace DeskVault.App.Services;

/// <summary>
/// The floating dock: builds its icons from the pinned items, the open windows and the built-in tiles, reacts to
/// clicks, drops and menus, and decides when it slides away (smart auto-hide, edge strip, quiet mode). Everything is
/// created when the dock is turned on and released when it is turned off or DeskVault exits.
/// </summary>
public sealed class DockService : IDisposable
{
    private static readonly TimeSpan RevealGrace = TimeSpan.FromMilliseconds(450);

    private readonly DispatcherTimer _midnight = new();
    private readonly DispatcherTimer _leaveGrace = new() { Interval = RevealGrace };
    private readonly Dictionary<string, string?> _shortcutTargets = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<DockEdgeTrigger> _triggers = new();
    private DockWindow? _window;
    private WindowLifecycleWatcher? _watcher;
    private List<string> _runningOrder = new();
    private IReadOnlyList<AppWindowInfo> _windows = Array.Empty<AppWindowInfo>();
    private bool _revealed;
    private bool _menuOpen;
    private bool _dragging;
    private bool _started;
    private string _layoutKey = "";
    private bool? _hotkeyState;
    // Read from SQLite only when they change (DockChanged / ShelvesChanged / reminders), never per window event.
    private List<DockItem> _items = new();
    private Dictionary<long, ShelfTab> _tabs = new();
    private int _badgeCount;
    // Smart auto-hide: the foreground window's geometry, polled cheaply (no system-wide location hook).
    private readonly DispatcherTimer _smartPoll = new() { Interval = TimeSpan.FromMilliseconds(400) };
    // Minimised windows in the order they were minimised (the dock's minimised area).
    private readonly MinimizedWindowOrder _minimizedOrder = new();
    // A program that does not draw its window within this time is minimised with its icon card instead.
    private static readonly TimeSpan CaptureTimeout = TimeSpan.FromMilliseconds(160);
    private bool? _foregroundCovers;
    private IDisposable? _exitToken;
    private Window? _menuAnchor;

    public DockService()
    {
        Popups = new DockPopupController(this);
        _smartPoll.Tick += (_, _) => CheckForeground();
        _midnight.Tick += (_, _) =>
        {
            if (_window == null) return;
            _window.RefreshCalendar();
            ReloadBadge();
            Refresh();
            ScheduleMidnight();
        };
        _leaveGrace.Tick += (_, _) =>
        {
            _leaveGrace.Stop();
            if (!IsEngaged)
            {
                _revealed = false;
                EvaluateVisibility();
            }
        };
    }

    public bool IsRunning => _window != null;

    /// <summary>Window previews and stack pop-ups.</summary>
    internal DockPopupController Popups { get; }

    /// <summary>The user clicked or right-clicked an icon (open previews step aside).</summary>
    public event EventHandler? Activity;

    /// <summary>Something else (preview, stack pop-up) keeps the dock out while it is open.</summary>
    public Func<bool>? ExtraEngagement { get; set; }

    /// <summary>The dock window (sandbox walkthrough and pop-up anchors).</summary>
    internal DockWindow? Window => _window;

    private bool IsEngaged => _menuOpen || _dragging || (_window?.IsPointerInside ?? false) || (ExtraEngagement?.Invoke() ?? false);

    public void Start()
    {
        if (_started) return;
        _started = true;
        var host = AppHost.Current;
        host.SettingsChanged += OnSettingsChanged;
        host.Repository.DockChanged += OnDockChanged;
        host.Repository.ShelvesChanged += OnDockChanged;
        ThemeService.ThemeChanged += OnThemeChanged;
        Loc.LanguageChanged += OnLanguageChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        ViewModels.CountdownEvents.Changed += OnBadgeSourceChanged;
        if (host.Weather is { } weather) weather.Changed += OnWeatherChanged;
        ApplyEnabled();
    }

    private void OnWeatherChanged(object? sender, EventArgs e) => Application.Current?.Dispatcher.BeginInvoke(() =>
    {
        if (_window == null) return;
        UpdateWeatherTile();
        Refresh();
    });

    /// <summary>The weather tile's sky, word, hover text and temperature badge from the weather service.</summary>
    private static (string Label, string? Badge, WeatherKind? Kind, bool IsDay, string Word) WeatherView()
    {
        var s = AppHost.Current.Settings;
        var weather = AppHost.Current.Weather;
        var place = weather?.PlaceName is { Length: > 0 } p ? p : s.DockWeatherCity;
        if (weather?.Report is { } report)
        {
            var degrees = WeatherModel.Degrees(report.TemperatureC, s.DockWeatherUseFahrenheit);
            var word = WeatherModel.Label(report.Kind, report.IsDay, Loc.Current);
            var label = $"{place} {degrees} {word}".Trim();
            if (weather.State == WeatherState.Offline) label += " · " + Loc.T("S.Weather.Offline");
            return (label, degrees, report.Kind, report.IsDay, word);
        }
        var status = weather?.State switch
        {
            WeatherState.NoCity => Loc.T("S.Weather.NoCity"),
            WeatherState.NotFound => Loc.F("S.Weather.NotFound", s.DockWeatherCity),
            WeatherState.Loading => Loc.T("S.Weather.Loading"),
            WeatherState.Offline => Loc.T("S.Weather.Offline"),
            _ => Loc.T("S.Weather.Title"),
        };
        return (status, null, null, true, "--");
    }

    private void UpdateWeatherTile()
    {
        var view = WeatherView();
        _window?.RefreshWeather(view.Kind, view.IsDay, view.Word);
    }

    private void OnSettingsChanged(object? sender, EventArgs e) => Application.Current?.Dispatcher.BeginInvoke(ApplyEnabled);

    private void OnDockChanged(object? sender, EventArgs e) => Application.Current?.Dispatcher.BeginInvoke(() =>
    {
        if (_window == null) return;
        ReloadData();
        Refresh();
    });

    /// <summary>
    /// After a .deskvault restore: the pinned programs, stacks, tab names and badge are read again from the restored
    /// database and the dock is redrawn right away; cached shortcut targets and icon order of the old data are dropped.
    /// </summary>
    public void ReloadAfterRestore()
    {
        _shortcutTargets.Clear();
        _runningOrder.Clear();
        if (_window == null) return;
        ReloadData();
        Refresh();
    }

    /// <summary>Pinned items, shelf tabs (names of tab stacks) and the badge count, read once per change.</summary>
    private void ReloadData()
    {
        var repo = AppHost.Current.Repository;
        _items = repo.GetDockItems();
        _tabs = repo.GetAllTabs().ToDictionary(t => t.Id);
        ReloadBadge();
    }

    private void ReloadBadge()
    {
        var due = CountdownCalculator.DueSoon(AppHost.Current.Repository.GetAllCountdowns(), DateTime.Today).Count;
        _badgeCount = due + (AppHost.Current.BackgroundTidy?.PendingCount ?? 0);
    }

    private void OnThemeChanged(object? sender, EventArgs e) => _window?.ApplyColours();

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        _window?.RefreshCalendar();
        UpdateWeatherTile();
        Refresh();
    }

    private void OnDisplayChanged(object? sender, EventArgs e) => Application.Current?.Dispatcher.BeginInvoke(() =>
    {
        if (_window == null) return;
        PlaceOn(PickMonitor(null));
        RebuildTriggers();
        EvaluateVisibility();
    });

    private void OnBadgeSourceChanged(object? sender, EventArgs e) => Application.Current?.Dispatcher.BeginInvoke(() =>
    {
        if (_window == null) return;
        ReloadBadge();
        Refresh();
    });

    /// <summary>Turns the dock on or off to match the settings, and applies the appearance when it stays on.</summary>
    private void ApplyEnabled()
    {
        var s = AppHost.Current.Settings;
        // Alt+L belongs to the dock: registered while it is on, released when it is turned off.
        if (_hotkeyState != s.DockEnabled)
        {
            var first = _hotkeyState == null;
            _hotkeyState = s.DockEnabled;
            if (!first) AppHost.Current.Hotkeys?.RegisterFromSettings();
        }
        if (!s.DockEnabled || !s.OnboardingCompleted)
        {
            Stop();
            return;
        }
        if (_window == null)
        {
            Open();
            return;
        }
        var key = $"{s.DockEdge}|{s.DockStyle}|{s.DockIconSize}|{s.DockMagnification}|{s.DockOpacity}|{s.DockMonitor}";
        if (key != _layoutKey)
        {
            _layoutKey = key;
            _window.ApplySettings(s);
            PlaceOn(PickMonitor(null));
            RebuildTriggers();
        }
        Refresh();
    }

    private void Open()
    {
        var s = AppHost.Current.Settings;
        SeedDefaults();
        _window = new DockWindow();
        _window.SlotInvoked += OnSlotInvoked;
        _window.ContextMenuRequested += OnContextMenu;
        _window.FilesDropped += OnFilesDropped;
        _window.Reordered += OnReordered;
        _window.DraggedOut += OnDraggedOut;
        _window.DraggingChanged += d =>
        {
            _dragging = d;
            if (d) EvaluateVisibility();
            else EngagementEnded();
        };
        _window.PointerInsideChanged += inside =>
        {
            if (inside)
            {
                _leaveGrace.Stop();
                RefreshRecycleBin();
            }
            else _leaveGrace.Start();
            HoverChanged?.Invoke(this, EventArgs.Empty);
        };
        _window.HoverChanged += (slot, rect) => SlotHovered?.Invoke(slot, rect);
        _window.WorkAreaChanged += OnWorkAreaChanged;
        // DeskVault's own windows taking the focus raise no foreground event (the hook skips this process).
        Application.Current.Activated += OnOwnActivation;
        Application.Current.Deactivated += OnOwnActivation;
        _layoutKey = $"{s.DockEdge}|{s.DockStyle}|{s.DockIconSize}|{s.DockMagnification}|{s.DockOpacity}|{s.DockMonitor}";
        _window.ApplySettings(s);
        _watcher = new WindowLifecycleWatcher(TimeSpan.FromMilliseconds(120));
        _watcher.Changed += (_, kinds) => Refresh(kinds == WindowChangeKinds.Location);
        if (AppHost.Current.BackgroundTidy is { } tidy) tidy.PendingChanged += OnBadgeSourceChanged;
        AppHost.Current.Quiet!.Changed += OnQuietChanged;
        // Every exit path (also the guarded one) closes the dock windows and stops its timers and the wave on the UI thread.
        _exitToken = ExitResources.Shared.Register("Dock windows, edge strips, timers and wave animation", ReleaseOnExit);
        ReloadData();
        UpdateWeatherTile();
        PlaceOn(PickMonitor(null));
        Refresh();
        _window.Show();
        RebuildTriggers();
        ScheduleMidnight();
        EvaluateVisibility();
        RefreshRecycleBin();
        AppLogger.Info("Dock started");
    }

    /// <summary>Exit-list release: may run on the watchdog thread, so the work is handed to the UI thread.</summary>
    private void ReleaseOnExit()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownFinished) return;
        if (dispatcher.CheckAccess()) Stop();
        else dispatcher.BeginInvoke(Stop);
    }

    private void Stop()
    {
        _midnight.Stop();
        _leaveGrace.Stop();
        _smartPoll.Stop();
        if (_window == null) return;
        AppHost.Current.Quiet!.Changed -= OnQuietChanged;
        if (AppHost.Current.BackgroundTidy is { } tidy) tidy.PendingChanged -= OnBadgeSourceChanged;
        if (Application.Current is { } app)
        {
            app.Activated -= OnOwnActivation;
            app.Deactivated -= OnOwnActivation;
        }
        _watcher?.Dispose();
        _watcher = null;
        Stopped?.Invoke(this, EventArgs.Empty);
        _window.Close();
        _window = null;
        foreach (var t in _triggers) t.Close();
        _triggers.Clear();
        _revealed = false;
        _foregroundCovers = null;
        _menuAnchor?.Close();
        _menuAnchor = null;
        // No dock, no minimised area: the thumbnails go now.
        MinimizedThumbnails.Clear();
        // Last: the window is gone, so the exit-list release this runs finds nothing left to do.
        var token = _exitToken;
        _exitToken = null;
        token?.Dispose();
        AppLogger.Info("Dock stopped");
    }

    /// <summary>The dock is about to close (pop-ups close with it).</summary>
    public event EventHandler? Stopped;

    /// <summary>The pointer entered or left the dock.</summary>
    public event EventHandler? HoverChanged;

    /// <summary>The icon under the pointer changed (with its rectangle on screen in physical pixels).</summary>
    public event Action<DockSlotData?, Rect>? SlotHovered;

    /// <summary>A stack icon was clicked (the stack pop-up opens it).</summary>
    public Action<DockSlotData, Rect>? OpenStack { get; set; }

    /// <summary>The weather tile was clicked (the weather card opens above it).</summary>
    public Action<DockSlotData, Rect>? OpenWeather { get; set; }

    private void OnQuietChanged(object? sender, EventArgs e) => EvaluateVisibility();

    /// <summary>
    /// A preview, stack, menu or drag that kept the dock out has ended: unless the pointer is still on the dock, the
    /// usual short grace runs and then an edge-revealed dock may tuck itself away again.
    /// </summary>
    public void EngagementEnded()
    {
        if (_window == null) return;
        if (!_window.IsPointerInside) _leaveGrace.Start();
        EvaluateVisibility();
    }

    /// <summary>One of DeskVault's own windows got or lost the focus: the running dots follow the real foreground window.</summary>
    private void OnOwnActivation(object? sender, EventArgs e) => Application.Current?.Dispatcher.BeginInvoke(() => Refresh());

    /// <summary>The taskbar moved, was resized or set to hide automatically: the dock and its edge strips follow the new work area.</summary>
    private void OnWorkAreaChanged()
    {
        if (_window?.Monitor is not { } current) return;
        var fresh = DesktopLayerHelper.GetMonitors().FirstOrDefault(m => m.DeviceName == current.DeviceName) ?? PickMonitor(null);
        PlaceOn(fresh);
        RebuildTriggers();
        EvaluateVisibility();
    }

    /// <summary>Default stacks the first time the dock starts: the shelf inbox tab, Downloads and the archive.</summary>
    private static void SeedDefaults()
    {
        var repo = AppHost.Current.Repository;
        // The inbox tab in any of the interface languages (a box made before the language was switched keeps its name).
        var inboxNames = CoreText.SupportedLanguages
            .Select(l => CoreText.Get(Core.Rules.AutoCategorizer.Inbox, l)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var defaults = new List<DockItem>();
        if (repo.GetAllTabs().FirstOrDefault(t => inboxNames.Contains(t.Name)) is { } inbox)
            defaults.Add(new DockItem { Kind = DockItemKind.TabStack, TabId = inbox.Id });
        if (Directory.Exists(DataPaths.Downloads)) defaults.Add(new DockItem { Kind = DockItemKind.FolderStack, Path = DataPaths.Downloads });
        var archive = AppHost.Current.Settings.ArchiveRoot;
        if (!string.IsNullOrWhiteSpace(archive) && Directory.Exists(archive)) defaults.Add(new DockItem { Kind = DockItemKind.FolderStack, Path = archive });
        repo.EnsureDefaultDockItems(defaults);
    }

    // ------------------------------------------------------------------ monitors and the edge strip

    private MonitorDescriptor PickMonitor(MonitorDescriptor? preferred)
    {
        if (preferred != null) return preferred;
        var s = AppHost.Current.Settings;
        if (s.DockMonitor == DockMonitorMode.FollowMouse)
        {
            var (x, y) = DesktopLayerHelper.GetCursorPosition();
            if (DesktopLayerHelper.MonitorFromPhysicalPoint(x, y) is { } m) return m;
        }
        return DesktopLayerHelper.PrimaryMonitor() ?? new MonitorDescriptor("", new PixelRect(0, 0, 1920, 1080), new PixelRect(0, 0, 1920, 1040), true, 1);
    }

    private void PlaceOn(MonitorDescriptor monitor) => _window?.PlaceOn(monitor);

    /// <summary>One strip on the dock's monitor (as long as the dock); with "follow the mouse", one on every other monitor too.</summary>
    private void RebuildTriggers()
    {
        foreach (var t in _triggers) t.Close();
        _triggers.Clear();
        if (_window?.Monitor is not { } own) return;
        var monitors = AppHost.Current.Settings.DockMonitor == DockMonitorMode.FollowMouse ? DesktopLayerHelper.GetMonitors() : new[] { own };
        foreach (var m in monitors)
        {
            var strip = m.DeviceName == own.DeviceName ? _window.Placement.Trigger : CentreStrip(m, AppHost.Current.Settings.DockEdge);
            var trigger = new DockEdgeTrigger(m, strip);
            trigger.Triggered += OnEdgeTriggered;
            _triggers.Add(trigger);
        }
    }

    private static PixelRect CentreStrip(MonitorDescriptor m, DockEdge edge)
    {
        var w = m.WorkArea;
        return edge switch
        {
            DockEdge.Left => new PixelRect(w.Left, w.Y + w.Height / 4, 2, w.Height / 2),
            DockEdge.Right => new PixelRect(w.Right - 2, w.Y + w.Height / 4, 2, w.Height / 2),
            _ => new PixelRect(w.X + w.Width / 4, w.Bottom - 2, w.Width / 2, 2),
        };
    }

    private void OnEdgeTriggered(object? sender, EventArgs e)
    {
        if (_window == null || sender is not DockEdgeTrigger trigger || AppHost.Current.Quiet?.IsQuiet == true) return;
        if (_window.Monitor?.DeviceName != trigger.Monitor.DeviceName)
        {
            PlaceOn(trigger.Monitor);
            RebuildTriggers();
        }
        _revealed = true;
        _leaveGrace.Start();
        EvaluateVisibility();
    }

    // ------------------------------------------------------------------ icons

    /// <summary>Reads the open windows again and rebuilds the icon list (<paramref name="locationOnly"/>: only re-checks the auto-hide).</summary>
    public void Refresh(bool locationOnly = false)
    {
        if (_window == null) return;
        try
        {
            _windows = DemoWindows?.Invoke() ?? WindowEnumerator.GetAppWindows(Environment.ProcessId);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AppLogger.Warn("Dock window list failed", ex);
        }
        _watcher?.Track(_windows.Select(w => w.Handle));
        if (!locationOnly) _window.SetSlots(BuildSlots());
        _foregroundCovers = null;
        EvaluateVisibility();
    }

    private string? ResolveExe(string path)
    {
        if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return null;
        if (_shortcutTargets.TryGetValue(path, out var cached)) return cached;
        var target = ShortcutResolver.TryGetTarget(path);
        var exe = target != null && DockModel.IsProgram(target) ? target : null;
        _shortcutTargets[path] = exe;
        return exe;
    }

    private List<DockSlotData> BuildSlots()
    {
        var s = AppHost.Current.Settings;
        var items = _items;
        var running = _windows.Select(w => new DockRunningWindow(w.Handle, w.ExePath, w.Title, w.IsMinimized)).ToList();
        var entries = DockModel.Merge(items, running, DemoWindows != null ? DemoForeground : DockHitTestHelper.Foreground(), ResolveExe, _runningOrder, s.DockShowRunning);
        _runningOrder = DockModel.RunningOrder(entries);

        var slots = new List<DockSlotData>();
        if (s.DockShowThisPc)
            slots.Add(new DockSlotData { Key = "builtin:thispc", Kind = DockSlotKind.BuiltIn, BuiltIn = DockBuiltIn.ThisPc, Label = Loc.T("S.Dock.ThisPc"), IconPath = VirtualItems.ThisPc });
        if (s.DockShowLaunchpad)
            slots.Add(new DockSlotData { Key = "builtin:launchpad", Kind = DockSlotKind.BuiltIn, BuiltIn = DockBuiltIn.Launchpad, Label = Loc.T("S.Dock.Launchpad") });
        if (s.DockShowCalendar)
            slots.Add(new DockSlotData { Key = "builtin:calendar", Kind = DockSlotKind.BuiltIn, BuiltIn = DockBuiltIn.Calendar, Label = DateTime.Today.ToString("D", System.Globalization.CultureInfo.CurrentUICulture) });
        // The weather (off by default): the temperature rides in the red badge.
        if (s.DockShowWeather)
        {
            var weather = WeatherView();
            slots.Add(new DockSlotData { Key = "builtin:weather", Kind = DockSlotKind.BuiltIn, BuiltIn = DockBuiltIn.Weather, Label = weather.Label, Badge = weather.Badge });
        }
        foreach (var e in entries)
        {
            var label = e.Pinned?.Alias is { Length: > 0 } alias ? alias
                : e.Pinned != null ? DisplayName(e.Pinned.Path)
                : e.Windows.Count == 1 ? e.Windows[0].Title : DisplayName(e.ExePath ?? "");
            slots.Add(new DockSlotData
            {
                Key = e.Pinned != null ? "pin:" + e.Pinned.Id : "run:" + e.ExePath,
                Kind = DockSlotKind.App, Label = label, IconPath = e.LaunchPath, Entry = e, Item = e.Pinned,
            });
        }
        if (s.DockShowDashboard)
        {
            var badge = DockBadge.Text(_badgeCount);
            slots.Add(new DockSlotData { Key = "builtin:dashboard", Kind = DockSlotKind.BuiltIn, BuiltIn = DockBuiltIn.Dashboard, Label = Loc.T("S.Dock.Dashboard"), Badge = badge });
        }
        if (s.DockShowSearch)
            slots.Add(new DockSlotData { Key = "builtin:search", Kind = DockSlotKind.BuiltIn, BuiltIn = DockBuiltIn.Search, Label = Loc.F("S.Dock.Search", s.HotkeySearch) });

        var right = new List<DockSlotData>();
        var tabs = _tabs;
        foreach (var item in items.Where(i => i.IsStack))
        {
            string label;
            string? icon = null;
            if (item.Kind == DockItemKind.TabStack)
            {
                if (!tabs.TryGetValue(item.TabId, out var tab)) continue;
                label = item.Alias ?? tab.Name;
            }
            else
            {
                label = item.Alias ?? DisplayName(item.Path);
                icon = item.Path;
            }
            right.Add(new DockSlotData { Key = "stack:" + item.Id, Kind = DockSlotKind.Stack, Label = label, IconPath = icon, Item = item });
        }
        // Minimised windows between the stacks and the Recycle Bin, the most recently minimised last (at most 6).
        var minimized = _windows.Where(w => w.IsMinimized).ToList();
        MinimizedThumbnails.Prune(minimized.Select(w => w.Handle));
        if (s.DockShowMinimized)
        {
            var byHandle = new Dictionary<long, AppWindowInfo>();
            foreach (var w in minimized) byHandle.TryAdd(w.Handle.ToInt64(), w);
            foreach (var handle in _minimizedOrder.Update(minimized.Select(w => w.Handle.ToInt64())))
            {
                if (!byHandle.TryGetValue(handle, out var w)) continue;
                right.Add(new DockSlotData
                {
                    Key = "min:" + handle, Kind = DockSlotKind.MinimizedWindow, Label = w.Title, IconPath = w.ExePath,
                    WindowHandle = w.Handle, Thumbnail = MinimizedThumbnails.TryGet(w.Handle),
                });
            }
        }
        if (s.DockShowRecycleBin)
            right.Add(new DockSlotData { Key = "builtin:recycle", Kind = DockSlotKind.RecycleBin, Label = Loc.T("S.Virtual.RecycleBin"), IconPath = VirtualItems.RecycleBin });
        if (right.Count > 0)
        {
            slots.Add(new DockSlotData { Key = "separator", Kind = DockSlotKind.Separator });
            slots.AddRange(right);
        }
        return slots;
    }

    /// <summary>
    /// Sandbox walkthrough only: stands in for the open windows, so screenshots never show the programs or window
    /// titles of the computer they are taken on.
    /// </summary>
    internal static Func<IReadOnlyList<AppWindowInfo>>? DemoWindows { get; set; }

    internal static IntPtr DemoForeground { get; set; }

    private static string DisplayName(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        var trimmed = path.TrimEnd('\\', '/');
        var name = Path.GetFileNameWithoutExtension(trimmed);
        return string.IsNullOrEmpty(name) ? trimmed : name;
    }

    private void ScheduleMidnight()
    {
        _midnight.Stop();
        _midnight.Interval = DockCalendar.UntilMidnight(DateTime.Now) + TimeSpan.FromSeconds(1);
        _midnight.Start();
    }

    // ------------------------------------------------------------------ visibility

    /// <summary>Slides the dock in or out, and arms the edge strips when it is away.</summary>
    public void EvaluateVisibility()
    {
        if (_window?.Monitor is not { } monitor) return;
        var s = AppHost.Current.Settings;
        var quiet = AppHost.Current.Quiet?.IsQuiet == true;
        var reserved = DockGeometry.ReservedArea(_window.Placement, s.DockEdge, monitor.DpiScale > 0 ? monitor.DpiScale : 1);
        var states = _windows
            .Where(w => DesktopLayerHelper.IsShown(w.Handle))
            .Select(w => new DockWindowState(w.Bounds, w.IsMinimized, DockHitTestHelper.IsMaximized(w.Handle)));
        var hide = DockAutoHidePolicy.ShouldHide(new DockHideInput(s.DockVisibility, quiet, IsEngaged, _revealed), reserved, monitor.Bounds, states);
        if (quiet) _window.HideNow();
        else _window.SlideTo(!hide);
        foreach (var t in _triggers)
            t.Arm(!quiet && (hide || t.Monitor.DeviceName != monitor.DeviceName));
        var poll = !quiet && s.DockVisibility == DockVisibility.SmartHide;
        if (poll && !_smartPoll.IsEnabled) _smartPoll.Start();
        else if (!poll && _smartPoll.IsEnabled) _smartPoll.Stop();
    }

    /// <summary>
    /// Smart auto-hide between window events: whether the foreground window now covers the dock (it was maximised,
    /// restored or snapped) — three read-only queries every 400 ms; the full window list is read only when that changes.
    /// </summary>
    private void CheckForeground()
    {
        if (_window?.Monitor is not { } monitor || IsEngaged) return;
        var hwnd = DockHitTestHelper.Foreground();
        if (hwnd == IntPtr.Zero || FullScreenDetector.ForegroundIsOwnProcess()) return;
        var reserved = DockGeometry.ReservedArea(_window.Placement, AppHost.Current.Settings.DockEdge, monitor.DpiScale > 0 ? monitor.DpiScale : 1);
        var state = new DockWindowState(DesktopLayerHelper.GetWindowBounds(hwnd), DockHitTestHelper.IsMinimized(hwnd), DockHitTestHelper.IsMaximized(hwnd));
        var covers = DesktopLayerHelper.IsShown(hwnd) && DockAutoHidePolicy.Covers(state, reserved, monitor.Bounds);
        if (_foregroundCovers == covers) return;
        var first = _foregroundCovers == null;
        _foregroundCovers = covers;
        if (!first) Refresh(locationOnly: true);
    }

    // ------------------------------------------------------------------ clicks

    private void OnSlotInvoked(DockSlotData slot, MouseButton button)
    {
        Activity?.Invoke(this, EventArgs.Empty);
        try
        {
            Invoke(slot, button);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AppLogger.Warn("Dock action failed", ex);
            ToastService.ShowInfo(Loc.T("S.Toast.ErrorTitle"), ex.Message);
        }
    }

    private void Invoke(DockSlotData slot, MouseButton button)
    {
        switch (slot.Kind)
        {
            case DockSlotKind.BuiltIn when slot.BuiltIn == DockBuiltIn.Weather:
                if (OpenWeather != null && _window != null) OpenWeather(slot, _window.ScreenRectOf(slot));
                return;
            case DockSlotKind.BuiltIn:
                InvokeBuiltIn(slot.BuiltIn);
                return;
            case DockSlotKind.RecycleBin:
                ShellActions.Launch(VirtualItems.RecycleBin);
                return;
            case DockSlotKind.Stack:
                if (OpenStack != null && _window != null) OpenStack(slot, _window.ScreenRectOf(slot));
                else OpenStackFolder(slot);
                return;
            case DockSlotKind.MinimizedWindow:
                RestoreMinimized(slot);
                return;
            case DockSlotKind.App when slot.Entry is { } entry:
                if (button == MouseButton.Middle)
                {
                    LaunchNew(slot, entry, admin: false);
                    return;
                }
                // The foreground right now (not the one from the last refresh: DeskVault's own windows do not raise one).
                var foreground = DockHitTestHelper.Foreground();
                entry.IsActive = entry.Windows.Any(w => w.Handle == foreground);
                switch (DockModel.ClickAction(entry))
                {
                    case DockClickAction.Launch:
                        LaunchNew(slot, entry, admin: false);
                        break;
                    case DockClickAction.Activate:
                        // A minimised window comes back out of this icon with the same reversed effect as its tile.
                        if (DockHitTestHelper.IsMinimized(entry.Windows[0].Handle)) RestoreWithEffect(slot, entry.Windows[0].Handle);
                        else DockHitTestHelper.Activate(entry.Windows[0].Handle);
                        break;
                    case DockClickAction.Minimize:
                        MinimizeWithEffect(slot, entry.Windows[0].Handle);
                        break;
                    case DockClickAction.CycleNext:
                        if (DockModel.NextWindow(entry.Windows, DockHitTestHelper.Foreground()) is { } next) DockHitTestHelper.Activate(next.Handle);
                        break;
                }
                return;
        }
    }

    /// <summary>
    /// The foreground program's icon was clicked: its window's picture (captured in memory only) flies into the dock
    /// with the chosen effect while the window itself is minimised underneath, and a small copy stays as the tile's
    /// thumbnail. Without a picture (a program that does not answer, protected video) its icon on a glass card flies
    /// instead; with the None effect the window is simply minimised.
    /// </summary>
    private async void MinimizeWithEffect(DockSlotData slot, IntPtr hwnd)
    {
        var s = AppHost.Current.Settings;
        if (s.DockMinimizeEffect == DockMinimizeEffect.None || _window?.Monitor == null || DockHitTestHelper.IsMinimized(hwnd))
        {
            DockHitTestHelper.Minimize(hwnd);
            return;
        }
        try
        {
            var bounds = GenieFrameCapture.VisibleBounds(hwnd);
            var frame = await GenieFrameCapture.CaptureAsync(hwnd, GenieEffects.AnimationSize, CaptureTimeout);
            if (_window == null || DockHitTestHelper.IsMinimized(hwnd) || bounds.Width < 8 || bounds.Height < 8)
            {
                DockHitTestHelper.Minimize(hwnd);
                return;
            }
            var picture = frame != null
                ? GenieEffects.ToBitmap(frame)
                : GenieEffects.GlassCard(CachedIcon(slot.IconPath), bounds.Width, bounds.Height, DockTheme.IsDarkSurface(s.DockStyle));
            GenieOverlayWindow.Play(picture, bounds, MinimizeTarget(slot), s.DockEdge, restore: false, s.DockMinimizeEffect, finished: null);
            DockHitTestHelper.Minimize(hwnd);
            if (frame != null && s.DockShowMinimized) MinimizedThumbnails.Set(hwnd, GenieEffects.Thumbnail(picture));
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception or System.Runtime.InteropServices.ExternalException)
        {
            AppLogger.Warn("Genie minimise failed; minimised without it", ex);
            DockHitTestHelper.Minimize(hwnd);
        }
    }

    /// <summary>
    /// Where a window minimised from the dock goes (physical pixels): the place its tile is about to take in the
    /// minimised area (next to the Recycle Bin), or the program's own icon when that area is turned off.
    /// </summary>
    private Point MinimizeTarget(DockSlotData appSlot)
    {
        if (_window is not { } w) return new Point(double.NaN, double.NaN);
        var slots = w.Slots;
        var into = AppHost.Current.Settings.DockShowMinimized
            ? slots.FirstOrDefault(x => x.Kind == DockSlotKind.RecycleBin) ?? slots.LastOrDefault(x => x.Kind != DockSlotKind.Separator) ?? appSlot
            : appSlot;
        var rect = w.ScreenRectOf(into);
        return rect.IsEmpty ? new Point(double.NaN, double.NaN) : new Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);
    }

    /// <summary>A minimised window's tile: its picture flies out of the dock (240 ms), then the window is restored.</summary>
    private void RestoreMinimized(DockSlotData slot) => RestoreWithEffect(slot, slot.WindowHandle);

    /// <summary>
    /// Restores <paramref name="hwnd"/> out of <paramref name="origin"/> (its minimised tile, or its program's icon): the
    /// reversed genie or scale effect first, then the window; with the None effect it is simply restored.
    /// </summary>
    private void RestoreWithEffect(DockSlotData origin, IntPtr hwnd)
    {
        var s = AppHost.Current.Settings;
        _minimizedOrder.Forget(hwnd.ToInt64());
        var thumbnail = MinimizedThumbnails.TryGet(hwnd);
        MinimizedThumbnails.Remove(hwnd);
        if (s.DockMinimizeEffect == DockMinimizeEffect.None || _window is not { } w || DockHitTestHelper.RestoredBounds(hwnd) is not { } bounds)
        {
            DockHitTestHelper.Activate(hwnd);
            return;
        }
        var rect = w.ScreenRectOf(origin);
        var from = rect.IsEmpty ? new Point(double.NaN, double.NaN) : new Point(rect.Left + rect.Width / 2, rect.Top + rect.Height / 2);
        var picture = thumbnail ?? (ImageSource)GenieEffects.GlassCard(CachedIcon(origin.IconPath), bounds.Width, bounds.Height, DockTheme.IsDarkSurface(s.DockStyle));
        GenieOverlayWindow.Play(picture, bounds, from, s.DockEdge, restore: true, s.DockMinimizeEffect, () => DockHitTestHelper.Activate(hwnd));
    }

    /// <summary>A program's icon when it is already in memory (for the genie's glass card); null otherwise.</summary>
    private static ImageSource? CachedIcon(string? path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        ImageSource? icon = null;
        foreach (var size in new[] { 64, 96, 128, 48 })
        {
            AppHost.Current.Icons.Request(path, size, img => icon ??= img);
            if (icon != null) break;
        }
        return icon;
    }

    /// <summary>A UWP app shown only through its open windows: it can be brought forward but not started from its file.</summary>
    private bool IsFrameHosted(DockEntry entry) =>
        entry.Pinned == null && entry.Windows.Count > 0 && entry.Windows.All(w => _windows.Any(x => x.Handle == w.Handle && x.FrameHosted));

    private void LaunchNew(DockSlotData slot, DockEntry entry, bool admin)
    {
        if (IsFrameHosted(entry))
        {
            DockHitTestHelper.Activate(entry.Windows[0].Handle);
            return;
        }
        var path = entry.LaunchPath;
        if (string.IsNullOrWhiteSpace(path)) return;
        ShellActions.Launch(path, forceAdmin: admin || (entry.Pinned?.RunAsAdmin ?? false));
        AppHost.Current.RecordUsage(path);
        _window?.Bounce(slot.Key);
    }

    private void InvokeBuiltIn(DockBuiltIn builtIn)
    {
        switch (builtIn)
        {
            case DockBuiltIn.ThisPc:
                ShellActions.Launch(VirtualItems.ThisPc);
                break;
            case DockBuiltIn.Launchpad:
                LaunchpadRequested?.Invoke(this, EventArgs.Empty);
                break;
            case DockBuiltIn.Calendar:
                DashboardLauncher.Show(DashboardPage.Notes);
                break;
            case DockBuiltIn.Dashboard:
                DashboardLauncher.Show();
                break;
            case DockBuiltIn.Search:
                AppHost.Current.Search?.Toggle();
                break;
        }
    }

    /// <summary>The rocket tile was clicked.</summary>
    public event EventHandler? LaunchpadRequested;

    public static void OpenStackFolder(DockSlotData slot)
    {
        if (slot.Item is not { } item) return;
        if (item.Kind == DockItemKind.FolderStack) ShellActions.OpenFolder(item.Path);
        else DashboardLauncher.Show(DashboardPage.Shelves);
    }

    // ------------------------------------------------------------------ menus

    private void OnContextMenu(DockSlotData? slot)
    {
        Activity?.Invoke(this, EventArgs.Empty);
        var m = new MenuBuilder();
        if (slot != null) BuildMenu(m, slot);
        m.Item("S.Dock.Settings", "\uE713", () => DashboardLauncher.Show(DashboardPage.Dock));
        m.Item("S.Dock.TurnOff", "\uE711", () =>
        {
            AppHost.Current.Settings.DockEnabled = false;
            AppHost.Current.SaveSettings();
        });
        _menuOpen = true;
        EvaluateVisibility();
        // The dock never takes the focus; a context menu needs a foreground owner to close when clicking elsewhere.
        var anchor = MenuAnchor();
        anchor.Activate();
        m.Menu.PlacementTarget = anchor;
        m.Open(null, () =>
        {
            _menuOpen = false;
            _leaveGrace.Start();
        });
    }

    private Window MenuAnchor()
    {
        if (_menuAnchor != null) return _menuAnchor;
        _menuAnchor = new Window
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
            Title = "DeskVault Dock Menu",
        };
        _menuAnchor.SourceInitialized += (_, _) => DesktopLayerHelper.ApplyToolWindowStyle(new System.Windows.Interop.WindowInteropHelper(_menuAnchor).Handle);
        _menuAnchor.Show();
        return _menuAnchor;
    }

    private void BuildMenu(MenuBuilder m, DockSlotData slot)
    {
        var repo = AppHost.Current.Repository;
        switch (slot.Kind)
        {
            case DockSlotKind.App when slot.Entry is { } entry:
            {
                var path = entry.LaunchPath;
                var offline = IsFrameHosted(entry) || (!File.Exists(path) && !Directory.Exists(path));
                m.Item(entry.IsRunning ? "S.Dock.NewWindow" : "S.Common.Open", "\uE8A7", () => LaunchNew(slot, entry, false), !offline);
                m.Item("S.Item.RunAsAdmin", "\uE7EF", () => LaunchNew(slot, entry, true), !offline && !Directory.Exists(path));
                if (entry.Pinned is { } pinned)
                {
                    m.Check("S.Dock.AlwaysAdmin", pinned.RunAsAdmin, () =>
                    {
                        pinned.RunAsAdmin = !pinned.RunAsAdmin;
                        repo.UpdateDockItem(pinned);
                    });
                    m.Item("S.Dock.Unpin", "\uE77A", () => repo.DeleteDockItem(pinned.Id));
                }
                else
                {
                    m.Item("S.Dock.Pin", "\uE718", () =>
                    {
                        if (!repo.IsPinnedToDock(path)) repo.InsertDockItem(new DockItem { Kind = DockItemKind.App, Path = path });
                    }, !offline);
                }
                m.Item("S.Item.Reveal", "\uE838", () => ShellActions.Reveal(path), !offline);
                if (entry.IsRunning)
                {
                    m.Separator();
                    m.Item("S.Dock.CloseAll", "\uE8BB", () =>
                    {
                        foreach (var w in entry.Windows) DockHitTestHelper.GentleClose(w.Handle);
                    }, headerOverride: Loc.F("S.Dock.CloseAllCount", entry.Windows.Count));
                }
                m.Separator();
                return;
            }
            case DockSlotKind.Stack when slot.Item is { } item:
                if (item.Kind == DockItemKind.FolderStack)
                    m.Item("S.Dock.OpenFolder", "\uE838", () => ShellActions.OpenFolder(item.Path), Directory.Exists(item.Path));
                else
                    m.Item("S.Dock.OpenShelves", "\uE8F1", () => DashboardLauncher.Show(DashboardPage.Shelves));
                m.Item("S.Dock.RemoveStack", "\uE74D", () => repo.DeleteDockItem(item.Id));
                m.Separator();
                return;
            case DockSlotKind.RecycleBin:
                m.Item("S.Common.Open", "\uE8A7", () => ShellActions.Launch(VirtualItems.RecycleBin));
                // Like the shelf tile: nothing to empty, nothing to click (EmptyRecycleBin refreshes every bin icon).
                m.Item("S.Virtual.EmptyRecycleBin", "\uE74D", () => ShelfCommands.EmptyRecycleBin(null), IconService.RecycleBinFull);
                m.Separator();
                return;
            case DockSlotKind.BuiltIn when slot.BuiltIn == DockBuiltIn.Calendar:
                m.Item("S.Dock.DateSettings", "\uE787", () => ProcessLauncher.Open("ms-settings:dateandtime"));
                m.Separator();
                return;
            case DockSlotKind.MinimizedWindow:
                m.Item("S.Dock.RestoreWindow", "\uE923", () => RestoreMinimized(slot));
                // Asks the window to close (WM_CLOSE, like its own close button); the program is never ended.
                m.Item("S.Dock.CloseWindow", "\uE8BB", () => DockHitTestHelper.GentleClose(slot.WindowHandle));
                m.Separator();
                return;
        }
    }

    /// <summary>Re-reads whether the Recycle Bin is empty and swaps its dock icon.</summary>
    public void RefreshRecycleBin()
    {
        if (_window == null) return;
        Task.Run(VirtualShellItems.QueryRecycleBin).ContinueWith(t =>
        {
            if (t.IsFaulted || !t.Result.Known) return;
            var full = t.Result.Items > 0;
            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                IconService.RecycleBinFull = full;
                _window?.RefreshIcon(VirtualItems.RecycleBin);
            });
        }, TaskScheduler.Default);
    }

    // ------------------------------------------------------------------ drag and drop

    private void OnFilesDropped(DockSlotData? target, int index, bool stacksSection, IReadOnlyList<string> files)
    {
        switch (target?.Kind)
        {
            case DockSlotKind.RecycleBin:
                ShelfCommands.RecycleDropped(files, Array.Empty<long>());
                return;
            case DockSlotKind.App when target.Entry is { } hosted && IsFrameHosted(hosted):
                return;
            case DockSlotKind.App when target.Entry is { } entry && !Directory.Exists(entry.LaunchPath)
                                       && DockModel.IsPinnable(entry.LaunchPath, false):
                ShellActions.LaunchToolWithFiles(entry.LaunchPath, files, entry.Pinned?.RunAsAdmin ?? false);
                _window?.Bounce(target.Key);
                return;
        }
        var repo = AppHost.Current.Repository;
        // Folders dropped on the right become stacks where they were dropped; programs go where they were dropped in
        // the middle, or at the end of the pinned programs when dropped on the right.
        var stackAt = StoredIndex(true, stacksSection ? index : int.MaxValue);
        var appAt = StoredIndex(false, stacksSection ? int.MaxValue : index);
        var refused = new List<string>();
        repo.RunInTransaction(() =>
        {
            foreach (var path in files)
            {
                var isDirectory = Directory.Exists(path);
                if (!isDirectory && !File.Exists(path)) continue;
                if (stacksSection && isDirectory)
                {
                    repo.InsertDockItem(new DockItem { Kind = DockItemKind.FolderStack, Path = path }, stackAt++);
                }
                else if (DockModel.IsPinnable(path, isDirectory))
                {
                    if (repo.IsPinnedToDock(path)) continue;
                    repo.InsertDockItem(new DockItem { Kind = DockItemKind.App, Path = path }, appAt++);
                }
                else refused.Add(Path.GetFileName(path));
            }
        });
        if (refused.Count > 0) ToastService.ShowInfo(Loc.T("S.Dock.NotPinnable"), string.Join("\n", refused.Take(3)));
    }

    private void OnReordered(DockSlotData slot, int index)
    {
        if (slot.Item is not { } moved) return;
        // The index counts the icons the user sees; stored rows that show no icon (a duplicate pin, a stack whose tab
        // is gone) keep to the end of their section.
        var visible = VisibleSection(moved.IsStack);
        var from = visible.IndexOf(moved.Id);
        if (from < 0) return;
        var reordered = DockModel.Move(visible, from, index);
        var repo = AppHost.Current.Repository;
        var all = repo.GetDockItems();
        var section = reordered.Concat(all.Where(i => i.IsStack == moved.IsStack && !visible.Contains(i.Id)).Select(i => i.Id)).ToList();
        var others = all.Where(i => i.IsStack != moved.IsStack).Select(i => i.Id);
        repo.ReorderDockItems(moved.IsStack ? others.Concat(section).ToList() : section.Concat(others).ToList());
    }

    /// <summary>Ids of the movable icons of a section, in the order shown.</summary>
    private List<long> VisibleSection(bool stacks) =>
        _window?.Slots.Where(s => s.Item != null && s.Item.IsStack == stacks).Select(s => s.Item!.Id).ToList() ?? new List<long>();

    /// <summary>The stored position (among every row of the section) for a position among the icons shown.</summary>
    private int StoredIndex(bool stacks, int visibleIndex)
    {
        var visible = VisibleSection(stacks);
        var stored = _items.Where(i => i.IsStack == stacks).Select(i => i.Id).ToList();
        return visibleIndex >= 0 && visibleIndex < visible.Count ? Math.Max(0, stored.IndexOf(visible[visibleIndex])) : stored.Count;
    }

    private void OnDraggedOut(DockSlotData slot)
    {
        if (slot.Item is not { } item) return;
        AppHost.Current.Repository.DeleteDockItem(item.Id);
        ToastService.Show(Loc.T("S.Dock.Removed"), slot.Label, new[]
        {
            new ToastAction(Loc.T("S.Toast.Undo"), () => AppHost.Current.Repository.InsertDockItem(new DockItem
            {
                Kind = item.Kind, Path = item.Path, TabId = item.TabId, Alias = item.Alias, RunAsAdmin = item.RunAsAdmin,
            })),
        }, TimeSpan.FromSeconds(4));
    }

    public void Dispose()
    {
        Stop();
        Popups.Dispose();
        if (!_started) return;
        var host = AppHost.Current;
        host.SettingsChanged -= OnSettingsChanged;
        host.Repository.DockChanged -= OnDockChanged;
        host.Repository.ShelvesChanged -= OnDockChanged;
        ThemeService.ThemeChanged -= OnThemeChanged;
        Loc.LanguageChanged -= OnLanguageChanged;
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        ViewModels.CountdownEvents.Changed -= OnBadgeSourceChanged;
        if (host.Weather is { } weather) weather.Changed -= OnWeatherChanged;
    }
}
