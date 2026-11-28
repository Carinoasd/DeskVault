using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using DeskVault.App.Controls;
using DeskVault.App.Services;
using DeskVault.App.ViewModels;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;

namespace DeskVault.App.Views;

/// <summary>Tabbed translucent shelf box on the desktop layer.</summary>
public partial class ShelfBoxWindow
{
    public const string InternalFormat = "DeskVault.ShelfItem";

    private readonly ShelfBoxViewModel _vm;
    private readonly DispatcherTimer _tabHoverTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private ShelfTabViewModel? _hoverTab;
    private ShelfEntryViewModel? _pressedEntry;
    private Point _pressPoint;
    private bool _dragStarted;
    private bool _menuOpen;

    public ShelfBoxWindow(ShelfBoxViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();
        _tabHoverTimer.Tick += (_, _) =>
        {
            _tabHoverTimer.Stop();
            if (_hoverTab != null) _vm.SelectTab(_hoverTab);
        };
    }

    public ShelfBoxViewModel ViewModel => _vm;

    protected override bool IsBusy => _menuOpen;

    public void ApplyOptions(AppSettings settings, ShelfBox box)
    {
        GridSnap = settings.GridSnap;
        IsLayoutLocked = settings.LockLayout || box.IsLocked;
        AutoCollapse = box.AutoCollapse;
        LockGlyph.Visibility = IsLayoutLocked ? Visibility.Visible : Visibility.Collapsed;
    }

    protected override void OnGeometryCommitted(PixelRect expandedBounds, bool collapsed)
    {
        _vm.Box.Bounds = expandedBounds;
        _vm.Box.IsCollapsed = collapsed;
        AppHost.Current.Repository.UpdateBoxGeometry(_vm.Id, expandedBounds, collapsed);
    }

    protected override void OnCollapsedVisualChanged(bool collapsed)
    {
        _vm.IsCollapsed = collapsed;
        TitleBar.CornerRadius = collapsed ? new CornerRadius(7) : new CornerRadius(7, 7, 0, 0);
        var vis = collapsed ? Visibility.Collapsed : Visibility.Visible;
        Body.Visibility = vis;
        Grips.Visibility = vis;
        CollapseButton.Content = collapsed ? "" : "";
    }

    // ------------------------------------------------------------------ title bar

    private void OnTitleDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleCollapse();
            e.Handled = true;
            return;
        }
        BeginMove(e);
    }

    private void OnCollapseClick(object sender, RoutedEventArgs e) => ToggleCollapse();

    private void OnGripDown(object sender, MouseButtonEventArgs e) => OnResizeGripDown(sender, e);

    private void OnTitleRightClick(object sender, MouseButtonEventArgs e)
    {
        ShowBoxMenu(null);
        e.Handled = true;
    }

    private void OnMenuClick(object sender, RoutedEventArgs e) => ShowBoxMenu(MenuButton);

    private void OnContentRightClick(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled) return;
        ShowBoxMenu(null);
        e.Handled = true;
    }

    private void OpenMenu(MenuBuilder menu, UIElement? target)
    {
        _menuOpen = true;
        menu.Open(target, () =>
        {
            _menuOpen = false;
            RearmAutoCollapse();
        });
    }

    private void ShowBoxMenu(UIElement? target)
    {
        var box = _vm.Box;
        var tab = _vm.ActiveTab?.Tab;
        var m = new MenuBuilder();
        if (!_vm.IsPortal)
        {
            m.Item("S.Shelf.AddTab", "", () => ShelfCommands.AddTab(box));
            if (tab != null)
            {
                m.Item("S.Shelf.RenameTab", "", () => ShelfCommands.RenameTab(tab));
                m.Item("S.Shelf.DeleteTab", "", () => ShelfCommands.DeleteTab(box, tab), _vm.Tabs.Count > 1);
                m.Item("S.Shelf.MoveTabLeft", "", () => ShelfCommands.MoveTab(box, tab, -1), _vm.Tabs.FirstOrDefault()?.Tab != tab);
                m.Item("S.Shelf.MoveTabRight", "", () => ShelfCommands.MoveTab(box, tab, 1), _vm.Tabs.LastOrDefault()?.Tab != tab);
            }
            m.Separator();
        }
        m.Item("S.Shelf.RenameBox", "", () => ShelfCommands.RenameBox(box));
        m.Check("S.Shelf.AutoCollapse", box.AutoCollapse, () => ShelfCommands.SetAutoCollapse(box, !box.AutoCollapse));
        m.Check("S.Shelf.LockLayout", box.IsLocked, () => ShelfCommands.SetLocked(box, !box.IsLocked));
        var material = AppHost.Current.Settings.Material;
        m.Sub("S.Shelf.Material", "", s =>
        {
            s.Check("S.Material.Frost", material == BoxMaterial.Frost, () => ShelfCommands.SetMaterial(BoxMaterial.Frost));
            s.Check("S.Material.Dark", material == BoxMaterial.Dark, () => ShelfCommands.SetMaterial(BoxMaterial.Dark));
            s.Check("S.Material.Clear", material == BoxMaterial.Clear, () => ShelfCommands.SetMaterial(BoxMaterial.Clear));
        });
        m.Separator();
        if (_vm.IsPortal)
        {
            m.Item("S.Shelf.ChangePortalFolder", "", () => ShelfCommands.ConvertToPortal(box));
            m.Item("S.Shelf.ConvertToVirtual", "", () => ShelfCommands.ConvertToVirtual(box));
            if (box.PortalPath != null) m.Item("S.Shelf.OpenInExplorer", "", () => ShellActions.OpenFolder(box.PortalPath));
        }
        else
        {
            m.Item("S.Shelf.ConvertToPortal", "", () => ShelfCommands.ConvertToPortal(box));
            m.Item("S.Shelf.SmartCategorize", "", () => CategorizePreviewDialog.ShowFor(box));
        }
        m.Separator();
        m.Item("S.Shelf.NewBox", "", () => ShelfCommands.CreateBoxInteractive());
        m.Item("S.Shelf.NewPortalBox", "", () => ShelfCommands.CreatePortalBoxInteractive());
        m.Item("S.Note.New", "", () => NoteCommands.CreateInteractive());
        m.Item("S.Shelf.DeleteBox", "", () => ShelfCommands.DeleteBox(box));
        m.Separator();
        m.Item("S.Shelf.HideAll", "", () => AppHost.Current.ToggleDesktopWindows());
        AddDashboardMenuItem(m);
        OpenMenu(m, target);
    }

    /// <summary>Hook for the dashboard entry (set once the dashboard exists).</summary>
    public static Action<MenuBuilder>? DashboardMenuHook { get; set; }

    private static void AddDashboardMenuItem(MenuBuilder m) => DashboardMenuHook?.Invoke(m);

    // ------------------------------------------------------------------ tabs

    private static ShelfTabViewModel? TabOf(object sender) => (sender as FrameworkElement)?.DataContext as ShelfTabViewModel;

    private void OnTabClick(object sender, MouseButtonEventArgs e)
    {
        if (TabOf(sender) is { } tab) _vm.SelectTab(tab);
    }

    private void OnTabRightClick(object sender, MouseButtonEventArgs e)
    {
        if (TabOf(sender) is not { } tab) return;
        var box = _vm.Box;
        var m = new MenuBuilder()
            .Item("S.Shelf.RenameTab", "", () => ShelfCommands.RenameTab(tab.Tab))
            .Item("S.Shelf.MoveTabLeft", "", () => ShelfCommands.MoveTab(box, tab.Tab, -1), _vm.Tabs.First() != tab)
            .Item("S.Shelf.MoveTabRight", "", () => ShelfCommands.MoveTab(box, tab.Tab, 1), _vm.Tabs.Last() != tab)
            .Separator()
            .Item("S.Shelf.AddTab", "", () => ShelfCommands.AddTab(box))
            .Item("S.Shelf.DeleteTab", "", () => ShelfCommands.DeleteTab(box, tab.Tab), _vm.Tabs.Count > 1);
        OpenMenu(m, null);
        e.Handled = true;
    }

    private void OnTabDragEnter(object sender, DragEventArgs e)
    {
        if (TabOf(sender) is not { } tab) return;
        tab.IsDropHover = true;
        if (_hoverTab != tab)
        {
            _hoverTab = tab;
            _tabHoverTimer.Stop();
            _tabHoverTimer.Start();
        }
        e.Effects = TabDropEffect(e);
        e.Handled = true;
    }

    private void OnTabDragOver(object sender, DragEventArgs e)
    {
        e.Effects = TabDropEffect(e);
        _vm.DropHint = e.Effects == DragDropEffects.None ? null : Loc.F("S.Shelf.DropIntoTab", TabOf(sender)?.Name ?? "");
        e.Handled = true;
    }

    private DragDropEffects TabDropEffect(DragEventArgs e)
    {
        if (_vm.IsPortal) return DragDropEffects.None;
        if (e.Data.GetDataPresent(InternalFormat)) return DragDropEffects.Move;
        return e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Link : DragDropEffects.None;
    }

    private void OnTabDragLeave(object sender, DragEventArgs e)
    {
        if (TabOf(sender) is { } tab) tab.IsDropHover = false;
        _tabHoverTimer.Stop();
        _hoverTab = null;
        _vm.DropHint = null;
    }

    private void OnTabDrop(object sender, DragEventArgs e)
    {
        _tabHoverTimer.Stop();
        _vm.DropHint = null;
        if (TabOf(sender) is not { } tab) return;
        tab.IsDropHover = false;
        _hoverTab = null;
        e.Handled = true;
        if (_vm.IsPortal) return;
        if (TryGetInternal(e, out var info))
        {
            if (info.ItemId > 0) AppHost.Current.Repository.MoveItemToTab(info.ItemId, tab.Id);
            else AppHost.Current.Repository.AddPathsToTab(tab.Id, new[] { info.Path });
        }
        else if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            AppHost.Current.Repository.AddPathsToTab(tab.Id, files);
        }
        _vm.SelectTab(tab);
    }

    // ------------------------------------------------------------------ breadcrumb

    private void OnDrillUp(object sender, RoutedEventArgs e) => _vm.DrillUp();

    private void OnBreadcrumbClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is BreadcrumbSegment seg) _vm.DrillTo(seg);
    }

    private void OnOpenDrillInExplorer(object sender, RoutedEventArgs e)
    {
        if (_vm.CurrentFolder is { } f) ShellActions.OpenFolder(f);
    }

    // ------------------------------------------------------------------ entries: click / drag out

    private static ShelfEntryViewModel? EntryOf(object sender) => (sender as FrameworkElement)?.DataContext as ShelfEntryViewModel;

    private void OnEntryMouseDown(object sender, MouseButtonEventArgs e)
    {
        _pressedEntry = EntryOf(sender);
        _pressPoint = e.GetPosition(this);
        _dragStarted = false;
    }

    private void OnEntryMouseMove(object sender, MouseEventArgs e)
    {
        if (_pressedEntry == null || e.LeftButton != MouseButtonState.Pressed || _dragStarted) return;
        var p = e.GetPosition(this);
        if (Math.Abs(p.X - _pressPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(p.Y - _pressPoint.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragStarted = true;
        var entry = _pressedEntry;
        _pressedEntry = null;
        StartDragOut(entry, (DependencyObject)sender);
    }

    private void OnEntryMouseUp(object sender, MouseButtonEventArgs e)
    {
        var entry = EntryOf(sender);
        if (entry != null && entry == _pressedEntry && !_dragStarted) Activate(entry);
        _pressedEntry = null;
    }

    private void OnEntryMiddleDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || EntryOf(sender) is not { } entry) return;
        if (entry.IsDirectory) ShellActions.OpenFolder(entry.Path);
        else ShellActions.Reveal(entry.Path);
        e.Handled = true;
    }

    private void Activate(ShelfEntryViewModel entry)
    {
        if (entry.IsDirectory && !entry.IsOffline)
        {
            _vm.BeginDrillFromItem(entry.Path);
            return;
        }
        ShellActions.Launch(entry.Path, entry.Item);
    }

    private void StartDragOut(ShelfEntryViewModel entry, DependencyObject source)
    {
        if (entry.IsOffline) return;
        var data = new DataObject();
        data.SetData(DataFormats.FileDrop, new[] { entry.Path });
        data.SetData(InternalFormat, $"{_vm.Id}|{entry.Item?.Id ?? 0}|{_vm.ActiveTab?.Id ?? 0}|{entry.Path}");
        // Stored references only allow copy/link so originals (portable tools!) are never moved by Explorer.
        var allowed = entry.IsStored ? DragDropEffects.Copy | DragDropEffects.Link : DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link;
        try
        {
            DragDrop.DoDragDrop(source, data, allowed);
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            AppLogger.Warn("Drag out failed", ex);
        }
        _vm.DropHint = null;
    }

    // ------------------------------------------------------------------ entries: context menu

    private void OnEntryRightClick(object sender, MouseButtonEventArgs e)
    {
        if (EntryOf(sender) is not { } entry) return;
        e.Handled = true;
        var item = entry.Item;
        var m = new MenuBuilder();
        m.Item("S.Item.Open", "", () => Activate(entry), !entry.IsOffline);
        if (!entry.IsDirectory)
            m.Item("S.Item.RunAsAdmin", "", () => ShellActions.Launch(entry.Path, item, forceAdmin: true), !entry.IsOffline);
        if (entry.IsDirectory)
            m.Item("S.Item.OpenInExplorer", "", () => ShellActions.OpenFolder(entry.Path), !entry.IsOffline);
        if (item != null && !entry.IsDirectory)
        {
            m.Check("S.Item.AlwaysAdmin", item.RunAsAdmin, () => ShelfCommands.ToggleAlwaysAdmin(item));
            m.Sub("S.Item.CustomOpener", "", s =>
            {
                s.Item("S.Item.ChooseOpener", "", () => ShelfCommands.SetCustomOpener(item, false));
                s.Item("S.Item.ChooseOpenerAdmin", "", () => ShelfCommands.SetCustomOpener(item, true));
                if (entry.HasCustomOpener)
                    s.Item("S.Item.ClearOpener", "", () => ShelfCommands.ClearCustomOpener(item),
                        headerOverride: Loc.F("S.Item.ClearOpenerNamed", Path.GetFileName(item.CustomOpener!)));
            });
        }
        m.Separator();
        m.Item("S.Item.Reveal", "", () => ShellActions.Reveal(entry.Path));
        m.Item("S.Item.CopyPath", "", () => ShellActions.CopyPath(entry.Path));
        if (item != null)
        {
            m.Item("S.Item.Rename", "", () => ShelfCommands.RenameItem(item));
            if (!_vm.IsPortal && _vm.Tabs.Count > 1)
                m.Sub("S.Item.MoveToTab", "", s =>
                {
                    foreach (var t in _vm.Tabs.Where(t => t.Id != item.TabId))
                    {
                        var target = t;
                        s.Item("S.Item.MoveToTab", null, () => AppHost.Current.Repository.MoveItemToTab(item.Id, target.Id), headerOverride: target.Name);
                    }
                });
        }
        m.Check("S.Item.PinExempt", ShelfCommands.IsPinnedExempt(entry.Path), () => ShelfCommands.TogglePinnedExempt(entry.Path));
        m.Separator();
        if (item != null)
            m.Item("S.Item.RemoveFromBox", "", () => AppHost.Current.Repository.DeleteItem(item.Id));
        else
            m.Item("S.Common.Recycle", "", () => ShelfCommands.RecycleEntries(new[] { entry.Path }), !entry.IsOffline);
        OpenMenu(m, null);
    }

    // ------------------------------------------------------------------ drop onto entries

    private enum EntryDropKind { None, IntoFolder, OpenWithTool }

    private EntryDropKind EntryDrop(ShelfEntryViewModel entry, DragEventArgs e, out string[] files)
    {
        files = Array.Empty<string>();
        if (entry.IsOffline || e.Data.GetData(DataFormats.FileDrop) is not string[] dropped || dropped.Length == 0) return EntryDropKind.None;
        if (dropped.Any(p => DataPaths.PathEquals(p, entry.Path))) return EntryDropKind.None;
        files = dropped;
        if (entry.IsDirectory)
        {
            // Stored shelf references are never turned into real file moves.
            if (TryGetInternal(e, out var info) && info.ItemId > 0) return EntryDropKind.None;
            return EntryDropKind.IntoFolder;
        }
        return entry.IsTool ? EntryDropKind.OpenWithTool : EntryDropKind.None;
    }

    private void OnEntryDragOver(object sender, DragEventArgs e)
    {
        if (EntryOf(sender) is not { } entry) return;
        var kind = EntryDrop(entry, e, out _);
        if (kind == EntryDropKind.None)
        {
            entry.IsDropTarget = false;
            return; // let the box background decide
        }
        entry.IsDropTarget = true;
        var copy = e.KeyStates.HasFlag(DragDropKeyStates.ControlKey);
        if (kind == EntryDropKind.IntoFolder)
        {
            e.Effects = copy ? DragDropEffects.Copy : DragDropEffects.Move;
            _vm.DropHint = Loc.F(copy ? "S.Shelf.DropCopyInto" : "S.Shelf.DropMoveInto", entry.Name);
        }
        else
        {
            e.Effects = DragDropEffects.Link;
            _vm.DropHint = Loc.F("S.Shelf.DropOpenWith", entry.Name);
        }
        e.Handled = true;
    }

    private void OnEntryDragLeave(object sender, DragEventArgs e)
    {
        if (EntryOf(sender) is { } entry) entry.IsDropTarget = false;
        _vm.DropHint = null;
    }

    private void OnEntryDrop(object sender, DragEventArgs e)
    {
        if (EntryOf(sender) is not { } entry) return;
        entry.IsDropTarget = false;
        _vm.DropHint = null;
        var kind = EntryDrop(entry, e, out var files);
        if (kind == EntryDropKind.None) return;
        e.Handled = true;
        if (kind == EntryDropKind.OpenWithTool)
        {
            ShellActions.LaunchToolWithFiles(entry.Path, files, entry.RunAsAdmin);
            return;
        }
        var copy = e.KeyStates.HasFlag(DragDropKeyStates.ControlKey);
        MoveFilesInto(files, entry.Path, copy);
    }

    private static void MoveFilesInto(string[] files, string folder, bool copy)
    {
        var batch = AppHost.Current.Executor.MoveOrCopyInto(files, folder, copy);
        UndoToasts.ShowBatch(batch, Loc.F(copy ? "S.Toast.CopiedInto" : "S.Toast.MovedInto", Path.GetFileName(folder.TrimEnd('\\'))));
    }

    // ------------------------------------------------------------------ drop onto the box background

    private readonly record struct InternalDrag(long BoxId, long ItemId, long TabId, string Path);

    private static bool TryGetInternal(DragEventArgs e, out InternalDrag info)
    {
        info = default;
        if (e.Data.GetData(InternalFormat) is not string raw) return false;
        var parts = raw.Split('|', 4);
        if (parts.Length < 4 || !long.TryParse(parts[0], out var box) || !long.TryParse(parts[1], out var item) || !long.TryParse(parts[2], out var tab)) return false;
        info = new InternalDrag(box, item, tab, parts[3]);
        return true;
    }

    private void OnBoxDragOver(object sender, DragEventArgs e)
    {
        if (e.Handled) return;
        e.Effects = DragDropEffects.None;
        _vm.DropHint = null;
        var folder = _vm.CurrentFolder;
        var hasFiles = e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 };
        if (TryGetInternal(e, out var info))
        {
            if (folder == null && _vm.ActiveTab != null && info.TabId != _vm.ActiveTab.Id)
            {
                e.Effects = DragDropEffects.Move;
                _vm.DropHint = Loc.F("S.Shelf.DropIntoTab", _vm.ActiveTab.Name);
            }
            else if (folder != null && info.ItemId == 0 && !DataPaths.PathEquals(Path.GetDirectoryName(info.Path), folder))
            {
                var copy = e.KeyStates.HasFlag(DragDropKeyStates.ControlKey);
                e.Effects = copy ? DragDropEffects.Copy : DragDropEffects.Move;
                _vm.DropHint = Loc.F(copy ? "S.Shelf.DropCopyInto" : "S.Shelf.DropMoveInto", Path.GetFileName(folder.TrimEnd('\\')));
            }
        }
        else if (hasFiles)
        {
            if (folder != null)
            {
                var copy = e.KeyStates.HasFlag(DragDropKeyStates.ControlKey);
                e.Effects = copy ? DragDropEffects.Copy : DragDropEffects.Move;
                _vm.DropHint = Loc.F(copy ? "S.Shelf.DropCopyInto" : "S.Shelf.DropMoveInto", Path.GetFileName(folder.TrimEnd('\\')));
            }
            else if (_vm.ActiveTab != null)
            {
                e.Effects = DragDropEffects.Link;
                _vm.DropHint = Loc.F("S.Shelf.DropIntoTab", _vm.ActiveTab.Name);
            }
        }
        e.Handled = true;
    }

    private void OnBoxDragLeave(object sender, DragEventArgs e) => _vm.DropHint = null;

    private void OnBoxDrop(object sender, DragEventArgs e)
    {
        if (e.Handled) return;
        _vm.DropHint = null;
        e.Handled = true;
        var folder = _vm.CurrentFolder;
        if (TryGetInternal(e, out var info))
        {
            if (folder == null && _vm.ActiveTab != null)
            {
                if (info.ItemId > 0) AppHost.Current.Repository.MoveItemToTab(info.ItemId, _vm.ActiveTab.Id);
                else AppHost.Current.Repository.AddPathsToTab(_vm.ActiveTab.Id, new[] { info.Path });
            }
            else if (folder != null && info.ItemId == 0)
            {
                MoveFilesInto(new[] { info.Path }, folder, e.KeyStates.HasFlag(DragDropKeyStates.ControlKey));
            }
            return;
        }
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length == 0) return;
        if (folder != null) MoveFilesInto(files, folder, e.KeyStates.HasFlag(DragDropKeyStates.ControlKey));
        else if (_vm.ActiveTab != null) AppHost.Current.Repository.AddPathsToTab(_vm.ActiveTab.Id, files);
    }
}
