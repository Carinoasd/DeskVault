using System.Windows.Threading;
using DeskVault.App.ViewModels;
using DeskVault.App.Views;
using DeskVault.Core.DropShelf;
using DeskVault.Core.Models;
using DeskVault.Win32;

namespace DeskVault.App.Services;

/// <summary>Edge triggers + Alt+W for the drop shelf; persists the reference queue.</summary>
public sealed class DropShelfService : IDisposable
{
    private readonly List<EdgeTriggerWindow> _triggers = new();
    private readonly DispatcherTimer _persist = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private DropShelfWindow? _window;
    private (bool, DropShelfEdge) _lastTriggerConfig;

    public DropShelfService()
    {
        Queue = new DropShelfQueue();
        Queue.Add(AppHost.Current.Repository.GetDropShelfPaths());
        ViewModel = new DropShelfViewModel(Queue);
        Queue.Changed += (_, _) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            _persist.Stop();
            _persist.Start();
        });
        _persist.Tick += (_, _) =>
        {
            _persist.Stop();
            AppHost.Current.Repository.SaveDropShelfPaths(Queue.Paths);
        };
        AppHost.Current.SettingsChanged += (_, _) =>
        {
            var s = AppHost.Current.Settings;
            if ((s.DropShelfEnabled, s.DropShelfEdge) != _lastTriggerConfig) RebuildTriggers();
        };
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
    }

    public DropShelfQueue Queue { get; }
    public DropShelfViewModel ViewModel { get; }

    public bool IsVisible => _window?.IsVisible ?? false;

    public void Start()
    {
        DropShelfViewModel.CleanupOldZips();
        RebuildTriggers();
    }

    private void OnDisplayChanged(object? sender, EventArgs e) =>
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(RebuildTriggers, DispatcherPriority.Background);

    /// <summary>Strips only on the outermost left/right edges so dragging between monitors never triggers.</summary>
    public void RebuildTriggers()
    {
        foreach (var t in _triggers) t.Close();
        _triggers.Clear();
        var s = AppHost.Current.Settings;
        _lastTriggerConfig = (s.DropShelfEnabled, s.DropShelfEdge);
        if (!s.DropShelfEnabled) return;
        var monitors = DesktopLayerHelper.GetMonitors();
        if (monitors.Count == 0) return;
        var leftMost = monitors.OrderBy(m => m.Bounds.Left).First();
        var rightMost = monitors.OrderByDescending(m => m.Bounds.Right).First();
        if (s.DropShelfEdge is DropShelfEdge.Left or DropShelfEdge.Both) AddTrigger(leftMost, true);
        if (s.DropShelfEdge is DropShelfEdge.Right or DropShelfEdge.Both) AddTrigger(rightMost, false);
    }

    private void AddTrigger(MonitorDescriptor monitor, bool left)
    {
        var b = monitor.Bounds;
        var strip = new PixelRect(left ? b.Left : b.Right - 2, b.Top + b.Height * 0.08, 2, b.Height * 0.84);
        var t = new EdgeTriggerWindow(strip, left, monitor);
        t.Triggered += (_, _) => ShowAtEdge(monitor, left);
        t.FilesDropped += (_, files) =>
        {
            ViewModel.Add(files);
            ShowAtEdge(monitor, left);
        };
        if (!_quiet) t.Show();
        _triggers.Add(t);
    }

    private bool _quiet;

    /// <summary>Quiet mode (full screen or by hand): the edge strips step aside until it ends.</summary>
    public void SetQuiet(bool quiet)
    {
        if (_quiet == quiet) return;
        _quiet = quiet;
        foreach (var t in _triggers)
        {
            if (quiet) t.Hide();
            else t.Show();
        }
    }

    private DropShelfWindow EnsureWindow() => _window ??= new DropShelfWindow(ViewModel);

    /// <summary>A file drag touched the screen edge: always the file shelf tab, never activated.</summary>
    public void ShowAtEdge(MonitorDescriptor monitor, bool left)
    {
        ViewModel.IsClipboardTab = false;
        EnsureWindow().ShowAt(monitor, left);
    }

    /// <summary>Alt+W: toggles the shelf next to the mouse cursor.</summary>
    public void ToggleAtCursor()
    {
        var w = EnsureWindow();
        if (w.IsVisible)
        {
            w.HideShelf();
            return;
        }
        var cursor = DesktopLayerHelper.GetCursorPosition();
        var monitor = DesktopLayerHelper.MonitorFromPhysicalPoint(cursor.X, cursor.Y) ?? DesktopLayerHelper.PrimaryMonitor();
        if (monitor == null) return;
        w.ShowAt(monitor, false, cursor, activate: true);
    }

    /// <summary>Opens the clipboard history tab next to the cursor (dashboard, tray, demo).</summary>
    public void ShowClipboard()
    {
        ViewModel.IsClipboardTab = true;
        var w = EnsureWindow();
        var cursor = DesktopLayerHelper.GetCursorPosition();
        var monitor = DesktopLayerHelper.MonitorFromPhysicalPoint(cursor.X, cursor.Y) ?? DesktopLayerHelper.PrimaryMonitor();
        if (monitor == null) return;
        w.ShowAt(monitor, false, cursor, activate: true);
    }

    /// <summary>After a restore: the queue is the restored one.</summary>
    public void ReloadQueue()
    {
        Queue.Clear();
        Queue.Add(AppHost.Current.Repository.GetDropShelfPaths());
    }

    public void ShowPinned()
    {
        ViewModel.IsPinned = true;
        var monitor = DesktopLayerHelper.PrimaryMonitor();
        if (monitor == null) return;
        var s = AppHost.Current.Settings;
        EnsureWindow().ShowAt(monitor, s.DropShelfEdge == DropShelfEdge.Left);
    }

    public void Dispose()
    {
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        _persist.Stop();
        AppHost.Current.Repository.SaveDropShelfPaths(Queue.Paths);
        foreach (var t in _triggers) t.Close();
        _triggers.Clear();
        _window?.Close();
    }
}
