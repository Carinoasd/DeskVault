using System.Windows;
using System.Windows.Threading;
using DeskVault.App.Views;
using DeskVault.Core.Dock;

namespace DeskVault.App.Services;

/// <summary>
/// The dock's pop-ups: live window previews after the pointer rests 260 ms on a running program (switching straight
/// to another program while open), closed 350 ms after the pointer has left both the dock and the preview, with every
/// DWM thumbnail released at once; and the folder stacks a click opens, as a fan or a grid. While any is open the dock
/// stays out.
/// </summary>
public sealed class DockPopupController : IDisposable
{
    public static readonly TimeSpan OpenDelay = TimeSpan.FromMilliseconds(260);
    public static readonly TimeSpan CloseDelay = TimeSpan.FromMilliseconds(350);

    private readonly DockService _dock;
    private readonly DispatcherTimer _open = new() { Interval = OpenDelay };
    private readonly DispatcherTimer _close = new() { Interval = CloseDelay };
    private DockPreviewWindow? _preview;
    private DockStackPopup? _stack;
    private DockFanPopup? _fan;
    private DockWeatherPopup? _weather;
    private DockSlotData? _pending;
    private Rect _pendingRect;
    private string? _hoverKey;
    private bool _pointerInPreview;

    public DockPopupController(DockService dock)
    {
        _dock = dock;
        _open.Tick += (_, _) =>
        {
            _open.Stop();
            if (_pending != null && _pending.Key == _hoverKey) ShowPreview(_pending, _pendingRect);
        };
        _close.Tick += (_, _) =>
        {
            _close.Stop();
            if (_pointerInPreview || (_preview?.SlotKey != null && _preview.SlotKey == _hoverKey)) return;
            DismissPreview();
        };
        dock.SlotHovered += OnSlotHovered;
        dock.Activity += (_, _) => DismissPreview();
        dock.Stopped += (_, _) => CloseAll();
        dock.OpenStack = ShowStack;
        dock.OpenWeather = ShowWeather;
        dock.ExtraEngagement = () => _preview?.IsVisible == true || _stack?.IsOpen == true || _fan?.IsOpen == true || _weather?.IsOpen == true;
    }

    /// <summary>The weather card above the weather tile (a second click closes it).</summary>
    private void ShowWeather(DockSlotData slot, Rect rect)
    {
        if (_dock.Window?.Monitor is not { } monitor) return;
        DismissPreview();
        if (_weather?.IsOpen == true)
        {
            _weather.Dismiss();
            return;
        }
        if (_weather == null)
        {
            _weather = new DockWeatherPopup();
            _weather.Dismissed += (_, _) => _dock.EngagementEnded();
        }
        _weather.ShowFor(rect, monitor, AppHost.Current.Settings.DockEdge);
    }

    /// <summary>Sandbox walkthrough: the weather card (when the weather tile is on the dock).</summary>
    internal void DemoOpenWeather()
    {
        if (_dock.Window is not { } w || w.Slots.FirstOrDefault(s => s.BuiltIn == DockBuiltIn.Weather) is not { } slot) return;
        ShowWeather(slot, w.ScreenRectOf(slot));
    }

    internal void DemoDismissWeather() => _weather?.Dismiss();

    /// <summary>The fan pop-up, when one has been created (sandbox checks).</summary>
    internal DockFanPopup? Fan => _fan;

    public bool IsPreviewOpen => _preview?.IsVisible == true;

    /// <summary>Thumbnails registered by the preview (sandbox leak check).</summary>
    public int ThumbnailCount => _preview?.ThumbnailCount ?? 0;

    private void OnSlotHovered(DockSlotData? slot, Rect rect)
    {
        _hoverKey = slot?.Key;
        if (slot?.Kind == DockSlotKind.App && slot.IsRunning)
        {
            _close.Stop();
            if (_preview?.IsVisible == true)
            {
                if (_preview.SlotKey != slot.Key) ShowPreview(slot, rect);
                return;
            }
            _pending = slot;
            _pendingRect = rect;
            _open.Stop();
            _open.Start();
            return;
        }
        _open.Stop();
        _pending = null;
        if (_preview?.IsVisible == true) Restart(_close);
    }

    private static void Restart(DispatcherTimer timer)
    {
        timer.Stop();
        timer.Start();
    }

    private void ShowPreview(DockSlotData slot, Rect rect)
    {
        if (_dock.Window?.Monitor is not { } monitor || _stack?.IsOpen == true || _fan?.IsOpen == true) return;
        if (_preview == null)
        {
            _preview = new DockPreviewWindow();
            _preview.PointerInsideChanged += inside =>
            {
                _pointerInPreview = inside;
                if (inside) _close.Stop();
                else Restart(_close);
            };
            _preview.WindowActivated += (_, _) => DismissPreview();
        }
        _preview.ShowFor(slot, rect, monitor, AppHost.Current.Settings.DockEdge);
    }

    public void DismissPreview()
    {
        _open.Stop();
        _close.Stop();
        _pending = null;
        _pointerInPreview = false;
        if (_preview?.IsVisible != true) return;
        _preview.Dismiss();
        _dock.EngagementEnded();
    }

    /// <summary>
    /// A click on a stack: folds an open one away (a second click on the same icon), otherwise opens it as a fan
    /// (Auto: up to 8 entries, Fan: always; bottom dock only) or as the grid (more entries, Grid, side docks, an empty
    /// stack or a screen too short for the arc).
    /// </summary>
    private void ShowStack(DockSlotData slot, Rect rect)
    {
        if (_dock.Window?.Monitor is not { } monitor || slot.Item is not { } item) return;
        DismissPreview();
        if (_stack?.IsOpen == true && _stack.SlotKey == slot.Key)
        {
            _stack.Dismiss();
            return;
        }
        if (_fan?.IsOpen == true && _fan.SlotKey == slot.Key)
        {
            _fan.Dismiss();
            return;
        }
        var settings = AppHost.Current.Settings;
        var entries = DockStackPopup.EntriesOf(item);
        if (entries.Count > 0 && DockFanLayout.UseFan(settings.DockStackStyle, entries.Count, settings.DockEdge))
        {
            if (_fan == null)
            {
                _fan = new DockFanPopup();
                _fan.Dismissed += (_, _) => _dock.EngagementEnded();
            }
            if (_fan.TryShowFor(slot, entries, rect, monitor, settings.DockEdge))
            {
                _stack?.Dismiss();
                return;
            }
        }
        _fan?.Dismiss();
        if (_stack == null)
        {
            _stack = new DockStackPopup();
            _stack.Dismissed += (_, _) => _dock.EngagementEnded();
        }
        _stack.ShowFor(slot, rect, monitor, settings.DockEdge, entries);
    }

    /// <summary>Sandbox walkthrough: opens the stack or the preview of the icon with <paramref name="key"/>.</summary>
    internal void DemoOpen(string key, bool preview)
    {
        if (_dock.Window is not { } w || w.Slots.FirstOrDefault(s => s.Key == key) is not { } slot) return;
        var rect = w.ScreenRectOf(slot);
        _hoverKey = key;
        if (preview)
        {
            _stack?.Dismiss();
            ShowPreview(slot, rect);
        }
        else ShowStack(slot, rect);
    }

    /// <summary>Sandbox resource check: closes the stack pop-ups (grid and fan).</summary>
    internal void DemoDismissStack()
    {
        _stack?.Dismiss();
        _fan?.Dismiss();
    }

    /// <summary>Closes both pop-ups and releases every thumbnail (dock turned off, DeskVault exiting).</summary>
    public void CloseAll()
    {
        _open.Stop();
        _close.Stop();
        _preview?.ReleaseThumbnails();
        _preview?.Close();
        _preview = null;
        _stack?.Close();
        _stack = null;
        _fan?.Close();
        _fan = null;
        _weather?.Close();
        _weather = null;
    }

    public void Dispose() => CloseAll();
}
