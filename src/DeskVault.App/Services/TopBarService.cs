using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using DeskVault.App.Controls;
using DeskVault.App.Views;
using DeskVault.Core.Dock;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Win32;
using Microsoft.Win32;

namespace DeskVault.App.Services;

/// <summary>
/// The optional top bar (off by default): one bar on the primary monitor or on every monitor, the readings it shows
/// once a second (network speed, CPU and memory use; only while a bar is on screen and those parts are on), the clock
/// turning over on the minute, and the foreground program's name. It steps away for a full-screen game, video or
/// presentation (quiet mode turned on by hand keeps it, its moon lit) and follows the dock's style and the theme.
/// Windows, reserved space, timers and the foreground hook are created when it is turned on and released when it is
/// turned off or DeskVault exits (the exit list also gives the reserved space back if DeskVault ends unexpectedly).
/// </summary>
public sealed class TopBarService : IDisposable
{
    private static readonly TimeSpan HideGrace = TimeSpan.FromMilliseconds(400);

    private readonly List<TopBarWindow> _bars = new();
    private readonly List<DockEdgeTrigger> _strips = new();
    private readonly DispatcherTimer _metrics = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _clock = new();
    private readonly DispatcherTimer _hideGrace = new() { Interval = HideGrace };
    private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);
    private DesktopForegroundWatcher? _foreground;
    private IDisposable? _exitToken;
    private Window? _menuAnchor;
    private bool _started;
    private bool _menuOpen;
    private bool _revealed;
    private bool _pointerInside;
    private bool _fullScreenApp;
    private string _layoutKey = "";
    private CpuTimes? _lastCpu;
    private (long Sent, long Received)? _lastNetwork;
    private DateTime _lastSample;

    public TopBarService()
    {
        _metrics.Tick += (_, _) => Sample();
        _clock.Tick += (_, _) => UpdateClock();
        _hideGrace.Tick += (_, _) =>
        {
            _hideGrace.Stop();
            if (_pointerInside || _menuOpen) return;
            _revealed = false;
            Evaluate();
        };
    }

    public bool IsOn => _bars.Count > 0;

    /// <summary>The bars on screen (sandbox walkthrough and checks).</summary>
    internal IReadOnlyList<TopBarWindow> Bars => _bars;

    /// <summary>Whether the readings are being taken (only while a bar shows them).</summary>
    internal bool IsSampling => _metrics.IsEnabled;

    public void Start()
    {
        if (_started) return;
        _started = true;
        AppHost.Current.SettingsChanged += OnSettingsChanged;
        ThemeService.ThemeChanged += OnAppearanceChanged;
        Loc.LanguageChanged += OnAppearanceChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        ApplyEnabled();
    }

    private void OnSettingsChanged(object? sender, EventArgs e) => Application.Current?.Dispatcher.BeginInvoke(ApplyEnabled);

    private void OnAppearanceChanged(object? sender, EventArgs e) => Application.Current?.Dispatcher.BeginInvoke(ApplyContent);

    private void OnDisplayChanged(object? sender, EventArgs e) => Application.Current?.Dispatcher.BeginInvoke(() =>
    {
        if (!IsOn) return;
        Stop();
        ApplyEnabled();
    });

    private static string LayoutKey(AppSettings s) => $"{s.TopBarAllMonitors}|{s.TopBarVisibility}";

    /// <summary>Turns the bar on or off to match the settings, and applies what changed while it stays on.</summary>
    private void ApplyEnabled()
    {
        var s = AppHost.Current.Settings;
        if (!s.TopBarEnabled || !s.OnboardingCompleted)
        {
            Stop();
            return;
        }
        if (IsOn && LayoutKey(s) != _layoutKey) Stop();
        if (!IsOn) Open();
        else
        {
            ApplyContent();
            Evaluate();
        }
    }

    private void Open()
    {
        var s = AppHost.Current.Settings;
        _layoutKey = LayoutKey(s);
        var monitors = s.TopBarAllMonitors
            ? DesktopLayerHelper.GetMonitors()
            : DesktopLayerHelper.PrimaryMonitor() is { } primary ? new[] { primary } : Array.Empty<MonitorDescriptor>();
        if (monitors.Count == 0) return;
        var reserve = TopBarLayout.ReservesSpace(s.TopBarVisibility);
        foreach (var monitor in monitors)
        {
            var bar = new TopBarWindow(monitor, reserve);
            bar.ActionRequested += OnAction;
            bar.PointerInsideChanged += OnPointerInside;
            bar.FullScreenAppChanged += full =>
            {
                _fullScreenApp = full;
                Evaluate();
            };
            _bars.Add(bar);
            if (!reserve)
            {
                var strip = new DockEdgeTrigger(monitor, TopBarLayout.RevealStrip(monitor.Bounds, monitor.DpiScale));
                strip.Triggered += (_, _) => Reveal();
                _strips.Add(strip);
            }
        }
        _foreground = new DesktopForegroundWatcher();
        _foreground.DesktopActivated += OnForeground;
        _foreground.OtherActivated += OnForeground;
        // DeskVault's own windows taking the focus raise no foreground event (the hook skips this process).
        Application.Current.Activated += OnOwnActivation;
        Application.Current.Deactivated += OnOwnActivation;
        if (AppHost.Current.Quiet is { } quiet) quiet.Changed += OnQuietChanged;
        // Every exit path gives the reserved strip back at once (any thread) and closes the bars on the UI thread.
        _exitToken = ExitResources.Shared.Register("Top bar windows, reserved space, timers and foreground hook", ReleaseOnExit);
        foreach (var bar in _bars) bar.Show();
        ApplyContent();
        UpdateAppName(DockHitTestHelper.Foreground());
        Sample();
        UpdateClock();
        Evaluate();
        AppLogger.Info($"Top bar started ({_bars.Count} monitor(s), {s.TopBarVisibility})");
    }

    private void ReleaseOnExit()
    {
        foreach (var bar in _bars.ToList()) bar.ReleaseReservation();
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownFinished) return;
        if (dispatcher.CheckAccess()) Stop();
        else dispatcher.BeginInvoke(Stop);
    }

    private void Stop()
    {
        _metrics.Stop();
        _clock.Stop();
        _hideGrace.Stop();
        if (!IsOn && _strips.Count == 0) return;
        if (Application.Current is { } app)
        {
            app.Activated -= OnOwnActivation;
            app.Deactivated -= OnOwnActivation;
        }
        if (AppHost.Current.Quiet is { } quiet) quiet.Changed -= OnQuietChanged;
        _foreground?.Dispose();
        _foreground = null;
        foreach (var bar in _bars) bar.Close();
        _bars.Clear();
        foreach (var strip in _strips) strip.Close();
        _strips.Clear();
        _menuAnchor?.Close();
        _menuAnchor = null;
        _revealed = false;
        _menuOpen = false;
        _pointerInside = false;
        _fullScreenApp = false;
        _lastCpu = null;
        _lastNetwork = null;
        var token = _exitToken;
        _exitToken = null;
        token?.Dispose();
        AppLogger.Info("Top bar stopped");
    }

    /// <summary>The moon follows quiet mode however it was turned on or off (bar, tray, Alt+Q, --cmd, the hour ending).</summary>
    private void OnQuietChanged(object? sender, EventArgs e)
    {
        ApplyContent();
        Evaluate();
    }

    /// <summary>Shows or hides each bar (and arms its reveal strip) for the current mode, quiet state and windows.</summary>
    private void Evaluate()
    {
        if (!IsOn) return;
        var s = AppHost.Current.Settings;
        var quiet = TopBarLayout.StepsAsideForQuiet(AppHost.Current.Quiet?.AutomaticReason ?? QuietReason.None, _fullScreenApp);
        var foreground = DockHitTestHelper.Foreground();
        var maximizedOn = s.TopBarVisibility == TopBarVisibility.HideWhenMaximized && DockHitTestHelper.IsMaximized(foreground)
            ? DesktopLayerHelper.MonitorOfWindow(foreground)?.DeviceName
            : null;
        var anyShown = false;
        for (var i = 0; i < _bars.Count; i++)
        {
            var bar = _bars[i];
            var shown = TopBarLayout.IsShown(s.TopBarVisibility, quiet, maximizedOn == bar.Monitor.DeviceName, _revealed || _menuOpen || _pointerInside);
            bar.SetShown(shown);
            anyShown |= shown;
            foreach (var strip in _strips.Where(t => t.Monitor.DeviceName == bar.Monitor.DeviceName))
                strip.Arm(TopBarLayout.ArmsStrip(s.TopBarVisibility, quiet, shown));
        }
        // Readings only while someone can see them.
        var sample = anyShown && (s.TopBarShowNetwork || s.TopBarShowSystem);
        if (sample && !_metrics.IsEnabled)
        {
            Sample();
            _metrics.Start();
        }
        else if (!sample && _metrics.IsEnabled)
        {
            _metrics.Stop();
            _lastCpu = null;
            _lastNetwork = null;
        }
    }

    private void Reveal()
    {
        _revealed = true;
        Evaluate();
    }

    private void OnPointerInside(bool inside)
    {
        _pointerInside = inside;
        if (inside) _hideGrace.Stop();
        else if (_revealed) _hideGrace.Start();
    }

    private void ApplyContent()
    {
        if (!IsOn) return;
        var s = AppHost.Current.Settings;
        var quietOn = AppHost.Current.Quiet?.IsManual == true;
        foreach (var bar in _bars)
        {
            bar.ApplyColours(s.DockStyle, quietOn);
            bar.ApplyParts(s.TopBarShowNetwork, s.TopBarShowSystem, s.TopBarShowShortcuts, s.TopBarShowClock);
        }
        UpdateClock();
    }

    // ------------------------------------------------------------------ readings

    /// <summary>Network speed, CPU and memory use since the last reading (once a second, read-only queries).</summary>
    private void Sample()
    {
        var s = AppHost.Current.Settings;
        var now = DateTime.UtcNow;
        var seconds = (now - _lastSample).TotalSeconds;
        string up = "", down = "", cpu = "", memory = "";
        if (s.TopBarShowNetwork)
        {
            var totals = SystemMetricsReader.NetworkTotals();
            var (sent, received) = _lastNetwork is { } last
                ? (SystemMetricsFormatter.Rate(last.Sent, totals.Sent, seconds), SystemMetricsFormatter.Rate(last.Received, totals.Received, seconds))
                : (0, 0);
            up = SystemMetricsFormatter.Upload(sent);
            down = SystemMetricsFormatter.Download(received);
            _lastNetwork = totals;
        }
        if (s.TopBarShowSystem)
        {
            var times = SystemMetricsReader.ReadCpuTimes();
            var percent = 0;
            if (times is { } t && _lastCpu is { } p && t.Idle >= p.Idle && t.Kernel >= p.Kernel && t.User >= p.User)
                percent = SystemMetricsFormatter.CpuPercent(t.Idle - p.Idle, t.Kernel - p.Kernel, t.User - p.User);
            _lastCpu = times;
            cpu = SystemMetricsFormatter.Cpu(percent);
            memory = SystemMetricsFormatter.Memory(SystemMetricsReader.MemoryLoadPercent() ?? 0);
        }
        _lastSample = now;
        foreach (var bar in _bars) bar.SetMetrics(up, down, cpu, memory);
    }

    private void UpdateClock()
    {
        if (!IsOn) return;
        var now = DateTime.Now;
        var text = SystemMetricsFormatter.Clock(now, Loc.Current);
        foreach (var bar in _bars) bar.SetClock(text);
        _clock.Stop();
        _clock.Interval = SystemMetricsFormatter.UntilNextMinute(now);
        if (AppHost.Current.Settings.TopBarShowClock) _clock.Start();
    }

    // ------------------------------------------------------------------ foreground program

    private void OnForeground(object? sender, IntPtr hwnd)
    {
        UpdateAppName(hwnd);
        if (AppHost.Current.Settings.TopBarVisibility == TopBarVisibility.HideWhenMaximized) Evaluate();
    }

    private void OnOwnActivation(object? sender, EventArgs e) => Application.Current?.Dispatcher.BeginInvoke(() =>
    {
        if (!IsOn) return;
        if (Application.Current.Windows.OfType<Window>().Any(w => w.IsActive)) ShowName("DeskVault");
        else UpdateAppName(DockHitTestHelper.Foreground());
    });

    /// <summary>The bold name on the left: the foreground program, "Desktop" for the wallpaper, DeskVault for itself.</summary>
    private void UpdateAppName(IntPtr hwnd)
    {
        string name;
        if (hwnd != IntPtr.Zero && DockHitTestHelper.ProcessIdOf(hwnd) == (uint)Environment.ProcessId) name = "DeskVault";
        else if (hwnd == IntPtr.Zero || DesktopForegroundWatcher.IsDesktopWindow(hwnd)) name = Loc.T("S.TopBar.Desktop");
        else name = NameOf(WindowEnumerator.ProgramProcessOf(hwnd));
        ShowName(name.Length == 0 ? Loc.T("S.TopBar.Desktop") : name);
    }

    private void ShowName(string name)
    {
        foreach (var bar in _bars) bar.SetAppName(DemoAppName ?? name);
    }

    /// <summary>Sandbox walkthrough: stands in for the foreground program (a screenshot never shows a real one).</summary>
    internal static string? DemoAppName { get; set; }

    private string NameOf(uint processId)
    {
        if (processId == 0 || WindowEnumerator.ExePathOf(processId) is not { } exe) return "";
        if (_names.TryGetValue(exe, out var known)) return known;
        string? description = null, product = null;
        try
        {
            var info = FileVersionInfo.GetVersionInfo(exe);
            description = info.FileDescription;
            product = info.ProductName;
        }
        catch (Exception ex) when (ex is FileNotFoundException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            // The file name stands in.
        }
        return _names[exe] = TopBarLayout.AppName(description, product, exe);
    }

    // ------------------------------------------------------------------ clicks

    private void OnAction(TopBarAction action, TopBarWindow bar)
    {
        var host = AppHost.Current;
        switch (action)
        {
            case TopBarAction.Menu:
                ShowMenu();
                break;
            case TopBarAction.Search:
                host.Search?.Toggle();
                break;
            case TopBarAction.Launchpad:
                LaunchpadWindow.Toggle();
                break;
            case TopBarAction.Quiet:
                host.Quiet?.ToggleManual();
                ApplyContent();
                break;
            case TopBarAction.Volume:
                ProcessLauncher.Open("ms-settings:sound");
                break;
            case TopBarAction.Clock:
                DashboardLauncher.Show(DashboardPage.Notes);
                break;
        }
    }

    private void ShowMenu()
    {
        var host = AppHost.Current;
        var m = new MenuBuilder()
            .Item("S.Tray.OpenDashboard", "\uE713", () => DashboardLauncher.Show())
            .Item("S.Tray.Launchpad", "\uE8FC", LaunchpadWindow.Toggle)
            .Item("S.Tray.Search", "\uE721", () => host.Search?.Toggle())
            .Item("S.Tidy.Preview", "\uE8B3", DryRunPreviewDialog.ShowSuggested)
            .Check("S.TopBar.Quiet", host.Quiet?.IsManual == true, () =>
            {
                host.Quiet?.ToggleManual();
                ApplyContent();
            })
            .Separator()
            .Item("S.TopBar.TurnOff", "\uE711", () =>
            {
                host.Settings.TopBarEnabled = false;
                host.SaveSettings();
            });
        _menuOpen = true;
        _hideGrace.Stop();
        // The bar never takes the focus; a menu needs a foreground owner to close when clicking elsewhere.
        var anchor = MenuAnchor();
        anchor.Activate();
        m.Menu.PlacementTarget = anchor;
        m.Open(null, () =>
        {
            _menuOpen = false;
            if (!_pointerInside && _revealed) _hideGrace.Start();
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
            Title = "DeskVault Top Bar Menu",
        };
        _menuAnchor.SourceInitialized += (_, _) => DesktopLayerHelper.ApplyToolWindowStyle(new System.Windows.Interop.WindowInteropHelper(_menuAnchor).Handle);
        _menuAnchor.Show();
        return _menuAnchor;
    }

    public void Dispose()
    {
        if (_started)
        {
            AppHost.Current.SettingsChanged -= OnSettingsChanged;
            ThemeService.ThemeChanged -= OnAppearanceChanged;
            Loc.LanguageChanged -= OnAppearanceChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        }
        Stop();
    }
}
