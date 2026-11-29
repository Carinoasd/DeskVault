using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeskVault.App.Services;
using DeskVault.App.Views;
using DeskVault.Core.Models;
using DeskVault.Win32;

namespace DeskVault.App.ViewModels.Dashboard;

public sealed record DockStackRow(DockItem Item, string Name, string Detail, bool IsMissing);

public sealed record DockTabChoice(long Id, string Name);

/// <summary>Dashboard page "Floating dock": switch, style, position, hiding, size, built-in icons and stacks.</summary>
public sealed partial class DockPageViewModel : ObservableObject, IDisposable
{
    private readonly EventSubscriptions _events = new();
    private bool _loading;

    public DockPageViewModel()
    {
        LoadSettingValues();
        LoadStacks();
        var host = AppHost.Current;
        _events.Add(h => host.SettingsChanged += h, h => host.SettingsChanged -= h, (_, _) => LoadSettingValues());
        _events.Add(h => host.Repository.DockChanged += h, h => host.Repository.DockChanged -= h,
            (_, _) => Application.Current?.Dispatcher.BeginInvoke(LoadStacks));
        _events.Add(h => host.Repository.ShelvesChanged += h, h => host.Repository.ShelvesChanged -= h,
            (_, _) => Application.Current?.Dispatcher.BeginInvoke(LoadStacks));
        _events.Add(h => Loc.LanguageChanged += h, h => Loc.LanguageChanged -= h, (_, _) => LoadStacks());
    }

    public void Dispose() => _events.Dispose();

    public ObservableCollection<DockStackRow> Stacks { get; } = new();
    public ObservableCollection<DockTabChoice> Tabs { get; } = new();

    [ObservableProperty] private bool _dockEnabled;
    [ObservableProperty] private DockStyle _dockStyle;
    [ObservableProperty] private int _edgeIndex;
    [ObservableProperty] private int _visibilityIndex;
    [ObservableProperty] private int _monitorIndex;
    [ObservableProperty] private double _iconSize;
    [ObservableProperty] private double _magnification;
    [ObservableProperty] private double _opacityPercent;
    [ObservableProperty] private bool _showThisPc;
    [ObservableProperty] private bool _showLaunchpad;
    [ObservableProperty] private bool _showCalendar;
    [ObservableProperty] private bool _showDashboard;
    [ObservableProperty] private bool _showSearch;
    [ObservableProperty] private bool _showRecycleBin;
    [ObservableProperty] private bool _showRunning;
    [ObservableProperty] private DockTabChoice? _selectedTab;
    // 1.2 add-on: stacks, minimising, weather and the top bar.
    [ObservableProperty] private int _stackStyleIndex;
    [ObservableProperty] private int _minimizeEffectIndex;
    [ObservableProperty] private bool _showMinimized;
    [ObservableProperty] private bool _showWeather;
    [ObservableProperty] private string _weatherCity = "";
    [ObservableProperty] private int _weatherUnitIndex;
    [ObservableProperty] private bool _topBarEnabled;
    [ObservableProperty] private int _topBarVisibilityIndex;
    [ObservableProperty] private bool _topBarAllMonitors;
    [ObservableProperty] private bool _topBarShowNetwork;
    [ObservableProperty] private bool _topBarShowSystem;
    [ObservableProperty] private bool _topBarShowShortcuts;
    [ObservableProperty] private bool _topBarShowClock;

    public string MagnificationText => Magnification <= 1.001 ? Loc.T("S.Common.Off") : $"{Magnification:0.00}×";

    private void LoadSettingValues()
    {
        var wasLoading = _loading;
        _loading = true;
        try
        {
            var s = AppHost.Current.Settings;
            DockEnabled = s.DockEnabled;
            DockStyle = s.DockStyle;
            EdgeIndex = (int)s.DockEdge;
            VisibilityIndex = (int)s.DockVisibility;
            MonitorIndex = (int)s.DockMonitor;
            IconSize = s.DockIconSize;
            Magnification = s.DockMagnification;
            OpacityPercent = Math.Round(s.DockOpacity * 100);
            ShowThisPc = s.DockShowThisPc;
            ShowLaunchpad = s.DockShowLaunchpad;
            ShowCalendar = s.DockShowCalendar;
            ShowDashboard = s.DockShowDashboard;
            ShowSearch = s.DockShowSearch;
            ShowRecycleBin = s.DockShowRecycleBin;
            ShowRunning = s.DockShowRunning;
            StackStyleIndex = (int)s.DockStackStyle;
            MinimizeEffectIndex = (int)s.DockMinimizeEffect;
            ShowMinimized = s.DockShowMinimized;
            ShowWeather = s.DockShowWeather;
            // The city box keeps what is being typed until "Apply".
            if (!_editingCity) WeatherCity = s.DockWeatherCity;
            WeatherUnitIndex = s.DockWeatherUseFahrenheit ? 1 : 0;
            TopBarEnabled = s.TopBarEnabled;
            TopBarVisibilityIndex = (int)s.TopBarVisibility;
            TopBarAllMonitors = s.TopBarAllMonitors;
            TopBarShowNetwork = s.TopBarShowNetwork;
            TopBarShowSystem = s.TopBarShowSystem;
            TopBarShowShortcuts = s.TopBarShowShortcuts;
            TopBarShowClock = s.TopBarShowClock;
        }
        finally
        {
            _loading = wasLoading;
        }
    }

    private void LoadStacks()
    {
        var repo = AppHost.Current.Repository;
        var tabs = repo.GetAllTabs();
        var boxes = repo.GetBoxes().ToDictionary(b => b.Id, b => b.Name);
        var byId = tabs.ToDictionary(t => t.Id);
        Stacks.Clear();
        foreach (var item in repo.GetDockItems().Where(i => i.IsStack))
        {
            if (item.Kind == DockItemKind.TabStack)
            {
                var found = byId.TryGetValue(item.TabId, out var tab);
                var box = found && boxes.TryGetValue(tab!.BoxId, out var b) ? b : "";
                Stacks.Add(new DockStackRow(item, item.Alias ?? (found ? tab!.Name : Loc.T("S.Dock.MissingTab")), found ? Loc.F("S.Dock.TabStackDetail", box) : "", !found));
            }
            else
            {
                var name = Path.GetFileName(item.Path.TrimEnd('\\', '/'));
                Stacks.Add(new DockStackRow(item, item.Alias ?? (string.IsNullOrEmpty(name) ? item.Path : name), item.Path, !Directory.Exists(item.Path)));
            }
        }
        var used = Stacks.Where(r => r.Item.Kind == DockItemKind.TabStack).Select(r => r.Item.TabId).ToHashSet();
        Tabs.Clear();
        foreach (var t in tabs.Where(t => !used.Contains(t.Id)))
            Tabs.Add(new DockTabChoice(t.Id, boxes.TryGetValue(t.BoxId, out var box) ? $"{box} › {t.Name}" : t.Name));
        SelectedTab = Tabs.FirstOrDefault();
    }

    private void Save(Action<AppSettings> change)
    {
        if (_loading) return;
        change(AppHost.Current.Settings);
        AppHost.Current.SaveSettings();
    }

    partial void OnDockEnabledChanged(bool value) => Save(s => s.DockEnabled = value);
    partial void OnDockStyleChanged(DockStyle value) => Save(s => s.DockStyle = value);
    partial void OnEdgeIndexChanged(int value) { if (value >= 0) Save(s => s.DockEdge = (DockEdge)value); }
    partial void OnVisibilityIndexChanged(int value) { if (value >= 0) Save(s => s.DockVisibility = (DockVisibility)value); }
    partial void OnMonitorIndexChanged(int value) { if (value >= 0) Save(s => s.DockMonitor = (DockMonitorMode)value); }
    partial void OnIconSizeChanged(double value) => Save(s => s.DockIconSize = Math.Clamp(Math.Round(value), 36, 64));

    partial void OnMagnificationChanged(double value)
    {
        OnPropertyChanged(nameof(MagnificationText));
        Save(s => s.DockMagnification = Math.Clamp(Math.Round(value, 2), 1.0, 1.7));
    }

    partial void OnOpacityPercentChanged(double value) => Save(s => s.DockOpacity = Math.Clamp(value / 100.0, 0.4, 1.0));
    partial void OnShowThisPcChanged(bool value) => Save(s => s.DockShowThisPc = value);
    partial void OnShowLaunchpadChanged(bool value) => Save(s => s.DockShowLaunchpad = value);
    partial void OnShowCalendarChanged(bool value) => Save(s => s.DockShowCalendar = value);
    partial void OnShowDashboardChanged(bool value) => Save(s => s.DockShowDashboard = value);
    partial void OnShowSearchChanged(bool value) => Save(s => s.DockShowSearch = value);
    partial void OnShowRecycleBinChanged(bool value) => Save(s => s.DockShowRecycleBin = value);
    partial void OnShowRunningChanged(bool value) => Save(s => s.DockShowRunning = value);
    partial void OnStackStyleIndexChanged(int value) { if (value >= 0) Save(s => s.DockStackStyle = (DockStackStyle)value); }
    partial void OnMinimizeEffectIndexChanged(int value) { if (value >= 0) Save(s => s.DockMinimizeEffect = (DockMinimizeEffect)value); }
    partial void OnShowMinimizedChanged(bool value) => Save(s => s.DockShowMinimized = value);
    partial void OnShowWeatherChanged(bool value) => Save(s => s.DockShowWeather = value);
    partial void OnWeatherUnitIndexChanged(int value) { if (value >= 0) Save(s => s.DockWeatherUseFahrenheit = value == 1); }
    partial void OnTopBarEnabledChanged(bool value) => Save(s => s.TopBarEnabled = value);
    partial void OnTopBarVisibilityIndexChanged(int value) { if (value >= 0) Save(s => s.TopBarVisibility = (TopBarVisibility)value); }
    partial void OnTopBarAllMonitorsChanged(bool value) => Save(s => s.TopBarAllMonitors = value);
    partial void OnTopBarShowNetworkChanged(bool value) => Save(s => s.TopBarShowNetwork = value);
    partial void OnTopBarShowSystemChanged(bool value) => Save(s => s.TopBarShowSystem = value);
    partial void OnTopBarShowShortcutsChanged(bool value) => Save(s => s.TopBarShowShortcuts = value);
    partial void OnTopBarShowClockChanged(bool value) => Save(s => s.TopBarShowClock = value);

    private bool _editingCity;

    partial void OnWeatherCityChanged(string value)
    {
        if (!_loading) _editingCity = true;
    }

    /// <summary>The city typed in the box (looked up on Open-Meteo only while the weather is on).</summary>
    [RelayCommand]
    private void ApplyWeatherCity()
    {
        var city = Core.Dock.WeatherModel.CleanCity(WeatherCity);
        WeatherCity = city;
        _editingCity = false;
        Save(s => s.DockWeatherCity = city);
    }

    [RelayCommand]
    private static void OpenTaskbarSettings() => ProcessLauncher.Open("ms-settings:taskbar");

    [RelayCommand]
    private static void AddFolderStack()
    {
        if (InputDialog.PickFolder() is not { } folder) return;
        AppHost.Current.Repository.InsertDockItem(new DockItem { Kind = DockItemKind.FolderStack, Path = folder });
    }

    [RelayCommand]
    private void AddTabStack()
    {
        if (SelectedTab is not { } tab) return;
        AppHost.Current.Repository.InsertDockItem(new DockItem { Kind = DockItemKind.TabStack, TabId = tab.Id });
    }

    [RelayCommand]
    private void MoveUp(DockStackRow? row) => Move(row, -1);

    [RelayCommand]
    private void MoveDown(DockStackRow? row) => Move(row, 1);

    private void Move(DockStackRow? row, int delta)
    {
        if (row == null) return;
        var repo = AppHost.Current.Repository;
        var all = repo.GetDockItems();
        var stacks = all.Where(i => i.IsStack).Select(i => i.Id).ToList();
        var from = stacks.IndexOf(row.Item.Id);
        if (from < 0) return;
        var reordered = Core.Dock.DockModel.Move(stacks, from, from + delta);
        repo.ReorderDockItems(all.Where(i => !i.IsStack).Select(i => i.Id).Concat(reordered).ToList());
    }

    [RelayCommand]
    private static void Remove(DockStackRow? row)
    {
        if (row != null) AppHost.Current.Repository.DeleteDockItem(row.Item.Id);
    }
}
