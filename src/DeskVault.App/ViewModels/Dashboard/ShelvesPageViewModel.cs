using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeskVault.App.Services;
using DeskVault.App.Views;
using DeskVault.Core.Layout;
using DeskVault.Core.Models;

namespace DeskVault.App.ViewModels.Dashboard;

public sealed record BoxRow(ShelfBox Box, string Name, string Detail, bool IsPortal)
{
    public bool IsListView => Box.ViewMode == BoxViewMode.List;
}

public sealed record SnapshotRow(LayoutSnapshot Snapshot, string Name, string Detail, bool MatchesCurrent);

/// <summary>Dashboard page 1: desktop shelves.</summary>
public sealed partial class ShelvesPageViewModel : ObservableObject, IDisposable
{
    private readonly EventSubscriptions _events = new();
    private bool _loading;

    public ShelvesPageViewModel()
    {
        Load();
        var host = AppHost.Current;
        _events.Add(h => host.Repository.ShelvesChanged += h, h => host.Repository.ShelvesChanged -= h,
            (_, _) => Application.Current?.Dispatcher.BeginInvoke(LoadBoxes));
        _events.Add(h => host.NativeIcons.Changed += h, h => host.NativeIcons.Changed -= h, (_, _) => SyncHideNativeIcons());
        _events.Add(h => host.DesktopVisibilityChanged += h, h => host.DesktopVisibilityChanged -= h,
            (_, _) => DesktopVisible = host.DesktopWindowsVisible);
        // Material and the other appearance values can also be changed from a box menu or the settings page.
        _events.Add(h => host.SettingsChanged += h, h => host.SettingsChanged -= h, (_, _) => LoadSettingValues());
        _events.Add(h => Loc.LanguageChanged += h, h => Loc.LanguageChanged -= h, (_, _) => { LoadBoxes(); LoadSnapshots(); });
    }

    /// <summary>The dashboard closed: no more reloads for this page.</summary>
    public void Dispose() => _events.Dispose();

    public ObservableCollection<BoxRow> Boxes { get; } = new();
    public ObservableCollection<SnapshotRow> Snapshots { get; } = new();

    [ObservableProperty] private bool _shelvesEnabled;
    [ObservableProperty] private ShelfLayoutStyle _layoutStyle;
    [ObservableProperty] private BoxMaterial _material;
    [ObservableProperty] private double _opacityPercent;
    [ObservableProperty] private double _boxFontSize;
    [ObservableProperty] private double _boxCornerRadius;
    [ObservableProperty] private double _iconSize;
    [ObservableProperty] private bool _gridSnap;
    [ObservableProperty] private bool _lockLayout;
    [ObservableProperty] private bool _autoApplySnapshots;
    [ObservableProperty] private bool _hideNativeIcons;
    [ObservableProperty] private bool _desktopVisible;
    [ObservableProperty] private bool _autoIntakeEnabled;
    [ObservableProperty] private int _autoIntakeStrategyIndex;
    [ObservableProperty] private bool _autoIntakeRemoveDeleted;
    [ObservableProperty] private bool _keepVisibleOnShowDesktop;
    [ObservableProperty] private bool _doubleClickDesktopToggle;
    [ObservableProperty] private bool _showRecycleBin;
    [ObservableProperty] private bool _showThisPc;

    public bool NativeIconsAvailable => AppHost.Current.NativeIcons.IsAvailable;

    private void Load()
    {
        LoadSettingValues();
        LoadBoxes();
        LoadSnapshots();
    }

    /// <summary>Reflects the stored settings without applying anything again.</summary>
    private void LoadSettingValues()
    {
        var wasLoading = _loading;
        _loading = true;
        try
        {
            var s = AppHost.Current.Settings;
            ShelvesEnabled = s.ShelvesEnabled;
            LayoutStyle = s.LayoutStyle;
            Material = s.Material;
            OpacityPercent = Math.Round(s.BoxOpacity * 100);
            IconSize = s.IconSize;
            BoxFontSize = s.BoxFontSize;
            BoxCornerRadius = s.BoxCornerRadius;
            GridSnap = s.GridSnap;
            LockLayout = s.LockLayout;
            AutoApplySnapshots = s.AutoApplySnapshots;
            HideNativeIcons = AppHost.Current.NativeIcons.HideWhileRunning;
            DesktopVisible = AppHost.Current.DesktopWindowsVisible;
            AutoIntakeEnabled = s.AutoIntakeEnabled;
            AutoIntakeStrategyIndex = (int)s.AutoIntakeStrategy;
            AutoIntakeRemoveDeleted = s.AutoIntakeRemoveDeleted;
            KeepVisibleOnShowDesktop = s.KeepVisibleOnShowDesktop;
            DoubleClickDesktopToggle = s.DoubleClickDesktopToggle;
        }
        finally
        {
            _loading = wasLoading;
        }
    }

    private void LoadBoxes()
    {
        var repo = AppHost.Current.Repository;
        var wasLoading = _loading;
        _loading = true;
        ShowRecycleBin = ShelfCommands.IsVirtualItemShown(ShelfItemKind.RecycleBin);
        ShowThisPc = ShelfCommands.IsVirtualItemShown(ShelfItemKind.ThisPc);
        _loading = wasLoading;
        var items = repo.GetAllItems().GroupBy(i => i.TabId).ToDictionary(g => g.Key, g => g.Count());
        Boxes.Clear();
        foreach (var b in repo.GetBoxes())
        {
            string detail;
            if (b.Mode == BoxMode.FolderPortal) detail = Loc.F("S.Dash.PortalDetail", b.PortalPath ?? "");
            else
            {
                var tabs = repo.GetTabs(b.Id);
                var count = tabs.Sum(t => items.GetValueOrDefault(t.Id));
                detail = Loc.F("S.Dash.BoxDetail", tabs.Count, count);
            }
            Boxes.Add(new BoxRow(b, b.Name, detail, b.Mode == BoxMode.FolderPortal));
        }
    }

    private void LoadSnapshots()
    {
        var sig = AppHost.Current.Layout?.CurrentSignature ?? "";
        Snapshots.Clear();
        foreach (var s in AppHost.Current.Repository.GetSnapshots())
        {
            var monitors = s.MonitorSignature.Split('|', StringSplitOptions.RemoveEmptyEntries).Length;
            Snapshots.Add(new SnapshotRow(s, s.Name, Loc.F("S.Dash.SnapshotDetail", s.CreatedAt.ToString("g"), monitors, s.Placements.Count), s.MonitorSignature == sig));
        }
    }

    private void Save() => AppHost.Current.SaveSettings();

    partial void OnShelvesEnabledChanged(bool value)
    {
        if (_loading) return;
        AppHost.Current.Settings.ShelvesEnabled = value;
        Save();
    }

    partial void OnLayoutStyleChanged(ShelfLayoutStyle value)
    {
        if (_loading) return;
        var layout = AppHost.Current.Layout;
        var work = layout?.PrimaryWorkArea ?? new PixelRect(0, 0, 1920, 1040);
        var repo = AppHost.Current.Repository;
        new ShelfArrangementService(repo).ApplyStyle(value, work, layout?.PrimaryScale ?? 1);
        if (value != ShelfLayoutStyle.Free)
            ShelfWindowManager.RequestHeightFit(repo.GetBoxes().Where(b => b.IsVisible).Select(b => b.Id), restack: true);
        AppHost.Current.Settings.LayoutStyle = value;
        Save();
    }

    partial void OnMaterialChanged(BoxMaterial value)
    {
        if (_loading) return;
        ShelfCommands.SetMaterial(value);
    }

    partial void OnOpacityPercentChanged(double value)
    {
        if (_loading) return;
        var s = AppHost.Current.Settings;
        s.BoxOpacity = Math.Clamp(value / 100.0, 0.3, 1.0);
        ThemeService.ApplyMaterial(s.Material, s.BoxOpacity);
        Save();
    }

    partial void OnIconSizeChanged(double value)
    {
        if (_loading) return;
        AppHost.Current.Settings.IconSize = (int)Math.Round(value);
        Save();
    }

    /// <summary>Font size of the names in boxes, applied to every open box while the slider moves.</summary>
    partial void OnBoxFontSizeChanged(double value)
    {
        if (_loading) return;
        var s = AppHost.Current.Settings;
        s.BoxFontSize = Math.Clamp(Math.Round(value), 11, 16);
        ThemeService.ApplyBoxShape(s.BoxFontSize, s.BoxCornerRadius);
        Save();
    }

    /// <summary>Corner radius of boxes and notes, applied live.</summary>
    partial void OnBoxCornerRadiusChanged(double value)
    {
        if (_loading) return;
        var s = AppHost.Current.Settings;
        s.BoxCornerRadius = Math.Clamp(Math.Round(value), 0, 16);
        ThemeService.ApplyBoxShape(s.BoxFontSize, s.BoxCornerRadius);
        Save();
    }

    partial void OnGridSnapChanged(bool value)
    {
        if (_loading) return;
        AppHost.Current.Settings.GridSnap = value;
        Save();
    }

    partial void OnLockLayoutChanged(bool value)
    {
        if (_loading) return;
        AppHost.Current.Settings.LockLayout = value;
        Save();
    }

    partial void OnAutoApplySnapshotsChanged(bool value)
    {
        if (_loading) return;
        AppHost.Current.Settings.AutoApplySnapshots = value;
        Save();
    }

    partial void OnAutoIntakeEnabledChanged(bool value)
    {
        if (_loading) return;
        AppHost.Current.Settings.AutoIntakeEnabled = value;
        Save();
    }

    partial void OnAutoIntakeStrategyIndexChanged(int value)
    {
        if (_loading || value < 0) return;
        AppHost.Current.Settings.AutoIntakeStrategy = (IntakeStrategy)value;
        Save();
    }

    partial void OnAutoIntakeRemoveDeletedChanged(bool value)
    {
        if (_loading) return;
        AppHost.Current.Settings.AutoIntakeRemoveDeleted = value;
        Save();
    }

    partial void OnKeepVisibleOnShowDesktopChanged(bool value)
    {
        if (_loading) return;
        AppHost.Current.Settings.KeepVisibleOnShowDesktop = value;
        Save();
    }

    partial void OnDoubleClickDesktopToggleChanged(bool value)
    {
        if (_loading) return;
        AppHost.Current.Settings.DoubleClickDesktopToggle = value;
        Save();
    }

    partial void OnShowRecycleBinChanged(bool value)
    {
        if (_loading) return;
        ShelfCommands.SetVirtualItem(ShelfItemKind.RecycleBin, value);
    }

    partial void OnShowThisPcChanged(bool value)
    {
        if (_loading) return;
        ShelfCommands.SetVirtualItem(ShelfItemKind.ThisPc, value);
    }

    [RelayCommand]
    private void ToggleViewMode(BoxRow? row)
    {
        if (row == null || row.IsPortal) return;
        ShelfCommands.SetViewMode(row.Box, row.IsListView ? BoxViewMode.Grid : BoxViewMode.List);
    }

    [RelayCommand] private void NewBox() => ShelfCommands.CreateBoxInteractive();
    [RelayCommand] private void NewPortalBox() => ShelfCommands.CreatePortalBoxInteractive();
    [RelayCommand] private void SmartCategorize() => CategorizePreviewDialog.ShowFor(null);
    [RelayCommand] private void RenameBox(BoxRow? row) { if (row != null) ShelfCommands.RenameBox(row.Box); }
    [RelayCommand] private void DeleteBox(BoxRow? row) { if (row != null) ShelfCommands.DeleteBox(row.Box); }

    private bool _syncingIcons;

    partial void OnHideNativeIconsChanged(bool value)
    {
        if (_loading || _syncingIcons || value == AppHost.Current.NativeIcons.HideWhileRunning) return;
        ShelfCommands.SetHideNativeIcons(value);
        SyncHideNativeIcons();
    }

    /// <summary>Reflects the switch after a change anywhere (box menu, tray) or a failed attempt.</summary>
    private void SyncHideNativeIcons()
    {
        _syncingIcons = true;
        HideNativeIcons = AppHost.Current.NativeIcons.HideWhileRunning;
        _syncingIcons = false;
    }

    [RelayCommand]
    private void ToggleDesktop()
    {
        AppHost.Current.ToggleDesktopWindows();
        DesktopVisible = AppHost.Current.DesktopWindowsVisible;
    }

    [RelayCommand]
    private void SaveSnapshot()
    {
        var name = InputDialog.Ask(Loc.T("S.Dash.SnapshotPrompt"), Loc.F("S.Dash.SnapshotDefaultName", DateTime.Now.ToString("g")));
        if (name == null || AppHost.Current.Layout == null) return;
        AppHost.Current.Layout.SaveSnapshot(name);
        LoadSnapshots();
    }

    [RelayCommand]
    private void ApplySnapshot(SnapshotRow? row)
    {
        if (row == null) return;
        AppHost.Current.Layout?.Apply(row.Snapshot);
    }

    [RelayCommand]
    private void DeleteSnapshot(SnapshotRow? row)
    {
        if (row == null) return;
        AppHost.Current.Repository.DeleteSnapshot(row.Snapshot.Id);
        LoadSnapshots();
    }

    [RelayCommand]
    private void RescueWindows() => AppHost.Current.Layout?.ClampAll();
}
