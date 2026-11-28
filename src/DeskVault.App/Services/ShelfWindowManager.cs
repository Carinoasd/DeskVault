using System.Windows;
using System.Windows.Threading;
using DeskVault.App.Controls;
using DeskVault.App.ViewModels;
using DeskVault.App.Views;
using DeskVault.Core.Layout;
using DeskVault.Core.Models;
using DeskVault.Win32;

namespace DeskVault.App.Services;

/// <summary>Owns one <see cref="ShelfBoxWindow"/> per visible box and keeps them in sync with storage.</summary>
public sealed class ShelfWindowManager : IDisposable
{
    /// <summary>Boxes to size to their content on the next sync (value: re-stack the column afterwards).</summary>
    private static readonly Dictionary<long, bool> PendingFit = new();

    private readonly Dictionary<long, (ShelfBoxWindow Window, ShelfBoxViewModel Vm)> _open = new();
    private readonly DispatcherTimer _syncDebounce;
    private readonly DispatcherTimer _offlineTimer;
    private readonly DispatcherTimer _recycleTimer;
    private bool _visible = true;
    private bool _recycleQueryRunning;

    public ShelfWindowManager()
    {
        _syncDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
        _syncDebounce.Tick += (_, _) =>
        {
            _syncDebounce.Stop();
            Sync();
        };
        _offlineTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _offlineTimer.Tick += (_, _) =>
        {
            foreach (var (_, vm) in _open.Values) vm.RecheckOffline();
        };
        // The Recycle Bin tile follows the bin's state (empty / full); only queried while such a tile is shown.
        _recycleTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _recycleTimer.Tick += (_, _) => RefreshRecycleBinState();
        AppHost.Current.Repository.ShelvesChanged += OnShelvesChanged;
        AppHost.Current.SettingsChanged += (_, _) => ApplySettings();
        Loc.LanguageChanged += (_, _) => RequestSync();
    }

    public IEnumerable<(long Id, DesktopGlassWindow Window)> Windows => _open.Select(kv => (kv.Key, (DesktopGlassWindow)kv.Value.Window));

    public bool AreVisible => _visible;

    public event EventHandler? VisibilityChanged;

    private void OnShelvesChanged(object? sender, EventArgs e) => Application.Current?.Dispatcher.BeginInvoke(RequestSync);

    /// <summary>Every box loads its icons again (after the icon cache was cleared).</summary>
    public void ReloadIcons()
    {
        foreach (var (_, vm) in _open.Values) vm.ReloadIcons();
    }

    public void RequestSync()
    {
        _syncDebounce.Stop();
        _syncDebounce.Start();
    }

    public void LoadAll()
    {
        FitTallBoxesFromVersion1();
        Sync();
        _offlineTimer.Start();
        _recycleTimer.Start();
        RefreshRecycleBinState();
    }

    private bool ShowsRecycleBin => _open.Values.Any(o => o.Vm.Entries.Any(e => e.Kind == ShelfItemKind.RecycleBin));

    /// <summary>Queries SHQueryRecycleBin off the UI thread and swaps the tile icon when the state changed.</summary>
    public void RefreshRecycleBinState()
    {
        if (_recycleQueryRunning || !ShowsRecycleBin) return;
        _recycleQueryRunning = true;
        Task.Run(VirtualShellItems.QueryRecycleBin).ContinueWith(t =>
        {
            _recycleQueryRunning = false;
            if (!t.IsCompletedSuccessfully || !t.Result.Known) return;
            var full = t.Result.Items > 0;
            if (full == IconService.RecycleBinFull) return;
            IconService.RecycleBinFull = full;
            foreach (var (_, vm) in _open.Values) vm.RefreshVirtualIcons();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>
    /// Sizes boxes to their content on the next sync instead of a fixed height (new boxes, layout styles,
    /// smart categorisation). <paramref name="restack"/>: close the gaps between boxes stacked in one column.
    /// </summary>
    public static void RequestHeightFit(IEnumerable<long> boxIds, bool restack)
    {
        foreach (var id in boxIds) PendingFit[id] = restack || PendingFit.GetValueOrDefault(id);
        AppHost.Current.Shelves?.RequestSync();
    }

    /// <summary>1.0.0 opened its first box at 72 % of the screen height: fit such boxes once to their content.</summary>
    private static void FitTallBoxesFromVersion1()
    {
        var host = AppHost.Current;
        if (host.Settings.BoxHeightsFitted) return;
        foreach (var box in host.Repository.GetBoxes().Where(b => b.IsVisible && !b.IsCollapsed))
        {
            var work = DesktopLayerHelper.MonitorFromPhysicalPoint((int)(box.X + box.Width / 2), (int)box.Y)?.WorkArea;
            if (work is { } w && box.Height >= w.Height * 0.7) PendingFit[box.Id] = false;
        }
        host.Settings.BoxHeightsFitted = true;
        host.SaveSettings();
    }

    /// <summary>Creates, refreshes or closes windows so they match the stored boxes.</summary>
    public void Sync()
    {
        var settings = AppHost.Current.Settings;
        var boxes = AppHost.Current.Repository.GetBoxes();
        var wanted = boxes.Where(b => b.IsVisible).ToDictionary(b => b.Id);
        foreach (var id in _open.Keys.Where(id => !wanted.ContainsKey(id)).ToList())
        {
            var (w, vm) = _open[id];
            _open.Remove(id);
            vm.Dispose();
            w.Close();
        }
        var created = new List<ShelfBoxWindow>();
        foreach (var box in wanted.Values)
        {
            if (_open.TryGetValue(box.Id, out var existing))
            {
                existing.Vm.Load(box);
                existing.Window.ApplyOptions(settings, box);
                // Geometry changed outside the window (layout style, categorisation, snapshot).
                if (!SameRect(existing.Window.ExpandedBounds, box.Bounds) || existing.Window.IsRolledUp != box.IsCollapsed)
                    existing.Window.SetBounds(ClampToScreens(box.Bounds), box.IsCollapsed, persist: false);
                continue;
            }
            var model = new ShelfBoxViewModel(box);
            model.Load(box);
            var window = new ShelfBoxWindow(model) { OtherBounds = () => OtherBounds(box.Id) };
            window.ApplyOptions(settings, box);
            window.Initialize(ClampToScreens(box.Bounds), box.IsCollapsed);
            _open[box.Id] = (window, model);
            created.Add(window);
        }
        // Fitted before new windows are shown, so a box never appears at its provisional height first.
        if (PendingFit.Count > 0) FitPending(wanted);
        foreach (var window in created)
            if (_visible && settings.ShelvesEnabled) window.Show();
    }

    private void FitPending(IReadOnlyDictionary<long, ShelfBox> wanted)
    {
        var requests = PendingFit.ToList();
        PendingFit.Clear();
        var fitted = new List<(ShelfBoxWindow Window, PixelRect Bounds, bool Restack)>();
        foreach (var (id, restack) in requests)
        {
            if (!wanted.ContainsKey(id) || !_open.TryGetValue(id, out var open)) continue;
            var bounds = open.Window.ExpandedBounds;
            fitted.Add((open.Window, bounds with { Height = open.Window.MeasureFitHeight(bounds) }, restack));
        }
        var stack = fitted.Where(f => f.Restack && !f.Window.IsRolledUp).ToList();
        if (stack.Count > 1)
        {
            var layout = AppHost.Current.Layout;
            var work = layout?.PrimaryWorkArea ?? new PixelRect(0, 0, 1920, 1040);
            var scale = layout?.PrimaryScale ?? 1;
            var restacked = BoxFit.Restack(stack.Select(f => f.Bounds).ToList(), work, LayoutStyleGeometry.Margin * scale, BoxFit.MinHeightDip * scale);
            for (var i = 0; i < stack.Count; i++)
            {
                var index = fitted.IndexOf(stack[i]);
                fitted[index] = fitted[index] with { Bounds = restacked[i] };
            }
        }
        // Every fitted box's geometry in one transaction.
        AppHost.Current.Repository.RunInTransaction(() =>
        {
            foreach (var (window, bounds, _) in fitted) window.SetBounds(ClampToScreens(bounds), window.IsRolledUp, persist: true);
        });
    }

    private static bool SameRect(PixelRect a, PixelRect b) =>
        Math.Abs(a.X - b.X) < 1 && Math.Abs(a.Y - b.Y) < 1 && Math.Abs(a.Width - b.Width) < 1 && Math.Abs(a.Height - b.Height) < 1;

    private static PixelRect ClampToScreens(PixelRect r)
    {
        var monitors = AppHost.Current.Layout?.Monitors;
        return monitors == null || monitors.Count == 0 ? r : ScreenClamp.Clamp(r, monitors);
    }

    public IEnumerable<PixelRect> OtherBounds(long excludeId) =>
        LayoutService.AllWindows().Where(w => !(w.Kind == "box" && w.Id == excludeId) && w.Window.IsVisible)
            .Select(w => w.Window.CurrentPhysicalBounds());

    public void SetAllVisible(bool visible)
    {
        _visible = visible;
        var enabled = AppHost.Current.Settings.ShelvesEnabled;
        foreach (var (w, _) in _open.Values)
        {
            if (visible && enabled) w.Show();
            else w.Hide();
        }
        VisibilityChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ApplySettings()
    {
        var settings = AppHost.Current.Settings;
        foreach (var (w, vm) in _open.Values)
        {
            w.ApplyOptions(settings, vm.Box);
            if (Math.Abs(vm.IconSize - settings.IconSize) > 0.1)
            {
                vm.IconSize = settings.IconSize;
                vm.RefreshEntries();
            }
            if (_visible && settings.ShelvesEnabled && !w.IsVisible) w.Show();
            else if (!settings.ShelvesEnabled && w.IsVisible) w.Hide();
        }
    }

    public void Dispose()
    {
        _offlineTimer.Stop();
        _recycleTimer.Stop();
        AppHost.Current.Repository.ShelvesChanged -= OnShelvesChanged;
        foreach (var (w, vm) in _open.Values)
        {
            vm.Dispose();
            w.Close();
        }
        _open.Clear();
    }
}
