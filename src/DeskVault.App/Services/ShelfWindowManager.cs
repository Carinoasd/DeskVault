using System.Windows;
using System.Windows.Threading;
using DeskVault.App.Controls;
using DeskVault.App.ViewModels;
using DeskVault.App.Views;
using DeskVault.Core.Layout;
using DeskVault.Core.Models;

namespace DeskVault.App.Services;

/// <summary>Owns one <see cref="ShelfBoxWindow"/> per visible box and keeps them in sync with storage.</summary>
public sealed class ShelfWindowManager : IDisposable
{
    private readonly Dictionary<long, (ShelfBoxWindow Window, ShelfBoxViewModel Vm)> _open = new();
    private readonly DispatcherTimer _syncDebounce;
    private readonly DispatcherTimer _offlineTimer;
    private bool _visible = true;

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
        AppHost.Current.Repository.ShelvesChanged += OnShelvesChanged;
        AppHost.Current.SettingsChanged += (_, _) => ApplySettings();
        Loc.LanguageChanged += (_, _) => RequestSync();
    }

    public IEnumerable<(long Id, DesktopGlassWindow Window)> Windows => _open.Select(kv => (kv.Key, (DesktopGlassWindow)kv.Value.Window));

    public bool AreVisible => _visible;

    public event EventHandler? VisibilityChanged;

    private void OnShelvesChanged(object? sender, EventArgs e) => Application.Current?.Dispatcher.BeginInvoke(RequestSync);

    public void RequestSync()
    {
        _syncDebounce.Stop();
        _syncDebounce.Start();
    }

    public void LoadAll()
    {
        Sync();
        _offlineTimer.Start();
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
        foreach (var box in wanted.Values)
        {
            if (_open.TryGetValue(box.Id, out var existing))
            {
                existing.Vm.Load(box);
                existing.Window.ApplyOptions(settings, box);
                // Geometry changed outside the window (layout style, categorisation, snapshot).
                if (!SameRect(existing.Window.ExpandedBounds, box.Bounds) || existing.Window.IsCollapsed != box.IsCollapsed)
                    existing.Window.SetBounds(ClampToScreens(box.Bounds), box.IsCollapsed, persist: false);
                continue;
            }
            var model = new ShelfBoxViewModel(box);
            model.Load(box);
            var window = new ShelfBoxWindow(model) { OtherBounds = () => OtherBounds(box.Id) };
            window.ApplyOptions(settings, box);
            window.Initialize(ClampToScreens(box.Bounds), box.IsCollapsed);
            _open[box.Id] = (window, model);
            if (_visible && settings.ShelvesEnabled) window.Show();
        }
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
        AppHost.Current.Repository.ShelvesChanged -= OnShelvesChanged;
        foreach (var (w, vm) in _open.Values)
        {
            vm.Dispose();
            w.Close();
        }
        _open.Clear();
    }
}
