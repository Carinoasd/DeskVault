using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DeskVault.App.Controls;
using DeskVault.App.Services;
using DeskVault.App.ViewModels;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Layout;
using DeskVault.Core.Models;
using DeskVault.Core.Rules;

namespace DeskVault.App.Views;

/// <summary>Tabbed translucent shelf box on the desktop layer.</summary>
public partial class ShelfBoxWindow
{
    public const string InternalFormat = "DeskVault.ShelfItem";

    /// <summary>
    /// Set by the DeskVault box under the pointer when the drop re-arranges references inside DeskVault. Stored
    /// references never offer "move" to other programs, so such drops are reported as "link"; the source then
    /// shows a plain pointer instead of the shortcut cursor.
    /// </summary>
    private static bool _plainDragCursor;

    private readonly ShelfBoxViewModel _vm;
    private readonly DispatcherTimer _tabHoverTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private ShelfTabViewModel? _hoverTab;
    private ShelfTabViewModel? _highlightedTab;
    private ShelfEntryViewModel? _highlightedEntry;
    private ShelfEntryViewModel? _pressedEntry;
    private Point _pressPoint;
    private bool _dragActive;
    private DragGhostWindow? _ghost;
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

    protected override bool IsBusy => _menuOpen || _dragActive;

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
        CollapseButton.Content = collapsed ? "\uE70D" : "\uE70E";
    }

    // ------------------------------------------------------------------ height that fits the content

    /// <summary>
    /// Height (physical px) that shows the current view without scrolling or empty space below the last row,
    /// clamped between the minimum box height and 65 % of the monitor's work area.
    /// </summary>
    public double MeasureFitHeight(PixelRect bounds)
    {
        var scale = ScaleAt(bounds);
        var widthDip = Math.Max(1, bounds.Width / scale);
        var bodyVisibility = Body.Visibility;
        Body.Visibility = Visibility.Visible;
        Frame.Measure(new Size(widthDip, double.PositiveInfinity));
        var totalDip = Frame.DesiredSize.Height;
        var listDip = EntriesList.DesiredSize.Height;
        var fullestDip = FullestTabListHeight(widthDip);
        Body.Visibility = bodyVisibility;
        Frame.InvalidateMeasure();
        // Room for the fullest tab, so switching tabs never hides a row behind a scroll bar.
        var contentDip = fullestDip > listDip ? totalDip - listDip + fullestDip : totalDip;
        var work = WorkAreaAt((int)(bounds.X + bounds.Width / 2), (int)(bounds.Y + 16 * scale));
        return BoxFit.ClampHeight(contentDip * scale, work.Height, scale);
    }

    /// <summary>
    /// Height the item list of a tabbed box needs for its fullest tab, laid out like the visible list: rows of as
    /// many tiles as fit the width, each row as tall as its tallest name (one or two lines). Call after measuring.
    /// </summary>
    private double FullestTabListHeight(double widthDip)
    {
        if (_vm.IsPortal || _vm.IsDrilled || _vm.Tabs.Count < 2) return 0;
        // Frame border (2) and list margin (8); each tile has a 2 px margin on every side.
        var columns = Math.Max(1, (int)((widthDip - 10) / (_vm.TileWidth + 4)));
        var probe = new System.Windows.Controls.TextBlock
        {
            FontFamily = FontFamily, FontSize = 12, MaxHeight = 32, Width = _vm.TileWidth - 11,
            TextWrapping = TextWrapping.Wrap, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center,
        };
        double NameHeight(string name)
        {
            probe.Text = name;
            probe.Measure(new Size(probe.Width, double.PositiveInfinity));
            return probe.DesiredSize.Height;
        }
        // Tile height without its name: padding 6 + 4, border 3, name margin 4, outer margin 4 (or a measured tile).
        var tileBase = _vm.IconSize + 21;
        if (_vm.Entries.Count > 0 && EntriesList.ItemContainerGenerator.ContainerFromIndex(0) is FrameworkElement first && first.DesiredSize.Height > 0)
            tileBase = first.DesiredSize.Height - NameHeight(_vm.Entries[0].Name);
        var repo = AppHost.Current.Repository;
        double fullest = 0;
        foreach (var tab in _vm.Tabs)
        {
            var names = repo.GetItems(tab.Id).Select(i => i.DisplayName).ToList();
            double height = 0;
            for (var start = 0; start < names.Count; start += columns)
                height += tileBase + names.Skip(start).Take(columns).Max(NameHeight);
            fullest = Math.Max(fullest, height);
        }
        return fullest;
    }

    /// <summary>Resizes the box to its content, keeping its top-left corner.</summary>
    public void FitHeightToContent(bool persist)
    {
        var bounds = ExpandedBounds;
        var height = MeasureFitHeight(bounds);
        if (Math.Abs(height - bounds.Height) >= 1) SetBounds(bounds with { Height = height }, IsRolledUp, persist);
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

    private void ShowBoxMenu(UIElement? target) => OpenMenu(BuildBoxMenu(), target);

    private MenuBuilder BuildBoxMenu()
    {
        var box = _vm.Box;
        var tab = _vm.ActiveTab?.Tab;
        var icons = AppHost.Current.NativeIcons;
        var m = new MenuBuilder();
        m.Check("S.NativeIcons.Hide", icons.HideWhileRunning, () => ShelfCommands.SetHideNativeIcons(!icons.HideWhileRunning), icons.IsAvailable);
        m.Note("S.NativeIcons.Note");
        m.Separator();
        if (!_vm.IsPortal)
        {
            m.Item("S.Shelf.AddTab", "\uE710", () => ShelfCommands.AddTab(box));
            if (tab != null)
            {
                m.Item("S.Shelf.RenameTab", "\uE8AC", () => ShelfCommands.RenameTab(tab));
                m.Item("S.Shelf.DeleteTab", "\uE74D", () => ShelfCommands.DeleteTab(box, tab), _vm.Tabs.Count > 1);
                m.Item("S.Shelf.MoveTabLeft", "\uE76B", () => ShelfCommands.MoveTab(box, tab, -1), _vm.Tabs.FirstOrDefault()?.Tab != tab);
                m.Item("S.Shelf.MoveTabRight", "\uE76C", () => ShelfCommands.MoveTab(box, tab, 1), _vm.Tabs.LastOrDefault()?.Tab != tab);
            }
            m.Separator();
        }
        m.Item("S.Shelf.RenameBox", "\uE8AC", () => ShelfCommands.RenameBox(box));
        m.Item("S.Shelf.FitHeight", "\uE9A6", () => FitHeightToContent(persist: true), !IsLayoutLocked && !IsRolledUp);
        m.Check("S.Shelf.AutoCollapse", box.AutoCollapse, () => ShelfCommands.SetAutoCollapse(box, !box.AutoCollapse));
        m.Check("S.Shelf.LockLayout", box.IsLocked, () => ShelfCommands.SetLocked(box, !box.IsLocked));
        var material = AppHost.Current.Settings.Material;
        m.Sub("S.Shelf.Material", "\uE790", s =>
        {
            s.Check("S.Material.Frost", material == BoxMaterial.Frost, () => ShelfCommands.SetMaterial(BoxMaterial.Frost));
            s.Check("S.Material.Dark", material == BoxMaterial.Dark, () => ShelfCommands.SetMaterial(BoxMaterial.Dark));
            s.Check("S.Material.Clear", material == BoxMaterial.Clear, () => ShelfCommands.SetMaterial(BoxMaterial.Clear));
        });
        m.Separator();
        if (_vm.IsPortal)
        {
            m.Item("S.Shelf.ChangePortalFolder", "\uE8B7", () => ShelfCommands.ConvertToPortal(box));
            m.Item("S.Shelf.ConvertToVirtual", "\uE8F1", () => ShelfCommands.ConvertToVirtual(box));
            if (box.PortalPath != null) m.Item("S.Shelf.OpenInExplorer", "\uE8A7", () => ShellActions.OpenFolder(box.PortalPath));
        }
        else
        {
            m.Item("S.Shelf.ConvertToPortal", "\uE8B7", () => ShelfCommands.ConvertToPortal(box));
            m.Item("S.Shelf.SmartCategorize", "\uE945", () => CategorizePreviewDialog.ShowFor(box));
        }
        m.Separator();
        m.Item("S.Shelf.NewBox", "\uE710", () => ShelfCommands.CreateBoxInteractive());
        m.Item("S.Shelf.NewPortalBox", "\uE8B7", () => ShelfCommands.CreatePortalBoxInteractive());
        m.Item("S.Note.New", "\uE70B", () => NoteCommands.CreateInteractive());
        m.Item("S.Shelf.DeleteBox", "\uE74D", () => ShelfCommands.DeleteBox(box));
        m.Separator();
        m.Item("S.Shelf.HideAll", "\uE7B3", () => AppHost.Current.ToggleDesktopWindows());
        AddDashboardMenuItem(m);
        return m;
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
            .Item("S.Shelf.RenameTab", "\uE8AC", () => ShelfCommands.RenameTab(tab.Tab))
            .Item("S.Shelf.MoveTabLeft", "\uE76B", () => ShelfCommands.MoveTab(box, tab.Tab, -1), _vm.Tabs.First() != tab)
            .Item("S.Shelf.MoveTabRight", "\uE76C", () => ShelfCommands.MoveTab(box, tab.Tab, 1), _vm.Tabs.Last() != tab)
            .Separator()
            .Item("S.Shelf.AddTab", "\uE710", () => ShelfCommands.AddTab(box))
            .Item("S.Shelf.DeleteTab", "\uE74D", () => ShelfCommands.DeleteTab(box, tab.Tab), _vm.Tabs.Count > 1);
        OpenMenu(m, null);
        e.Handled = true;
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

    // ------------------------------------------------------------------ entries: click / start dragging

    private static DependencyObject? ParentOf(DependencyObject d) =>
        d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);

    /// <summary>Data item of the element (or its nearest ancestor) carrying a <typeparamref name="T"/> context.</summary>
    private static T? DataFrom<T>(object? source) where T : class
    {
        for (var d = source as DependencyObject; d != null; d = ParentOf(d))
            if (d is FrameworkElement { DataContext: T data }) return data;
        return null;
    }

    private void OnEntriesMouseDown(object sender, MouseButtonEventArgs e)
    {
        _pressedEntry = DataFrom<ShelfEntryViewModel>(e.OriginalSource);
        if (_pressedEntry == null) return;
        _pressPoint = e.GetPosition(EntriesList);
        // Capture so the drag still starts when the pointer leaves the box before the threshold is reached.
        EntriesList.CaptureMouse();
    }

    private void OnEntriesMouseMove(object sender, MouseEventArgs e)
    {
        if (_pressedEntry == null || _dragActive) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            ResetPress();
            return;
        }
        var p = e.GetPosition(EntriesList);
        if (Math.Abs(p.X - _pressPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(p.Y - _pressPoint.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var entry = _pressedEntry;
        ResetPress();
        StartDrag(entry);
        e.Handled = true;
    }

    private void OnEntriesMouseUp(object sender, MouseButtonEventArgs e)
    {
        var pressed = _pressedEntry;
        ResetPress();
        if (pressed == null || _dragActive) return;
        // A click: released on the tile it was pressed on.
        var hit = EntriesList.InputHitTest(e.GetPosition(EntriesList)) as DependencyObject;
        if (DataFrom<ShelfEntryViewModel>(hit) == pressed) Activate(pressed);
        e.Handled = true;
    }

    private void OnEntriesLostCapture(object sender, MouseEventArgs e)
    {
        if (!_dragActive) _pressedEntry = null;
    }

    private void ResetPress()
    {
        _pressedEntry = null;
        if (EntriesList.IsMouseCaptured) EntriesList.ReleaseMouseCapture();
    }

    private void OnEntryMiddleDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || (sender as FrameworkElement)?.DataContext is not ShelfEntryViewModel entry) return;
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

    /// <summary>
    /// One drag for every destination: another place in this tab, another tab or box, a folder or tool tile, or
    /// another program (Explorer, chat apps) via the file list.
    /// </summary>
    private void StartDrag(ShelfEntryViewModel entry)
    {
        var data = new DataObject();
        if (!entry.IsOffline) data.SetData(DataFormats.FileDrop, new[] { entry.Path });
        data.SetData(InternalFormat, $"{_vm.Id}|{entry.Item?.Id ?? 0}|{_vm.ActiveTab?.Id ?? 0}|{entry.Path}");
        // Other programs may copy or link a stored reference or a portable tool, but never move the original.
        var allowed = entry.IsStored || entry.IsTool
            ? DragDropEffects.Copy | DragDropEffects.Link
            : DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link;

        _dragActive = true;
        entry.IsDragSource = true;
        _ghost = new DragGhostWindow(entry.Icon, entry.Name, _vm.IconSize);
        _ghost.ShowNearCursor();
        GiveFeedback += OnDragGiveFeedback;
        QueryContinueDrag += OnDragQueryContinue;
        try
        {
            DragDrop.DoDragDrop(this, data, allowed);
        }
        catch (COMException ex)
        {
            AppLogger.Warn("Drag failed", ex);
        }
        finally
        {
            GiveFeedback -= OnDragGiveFeedback;
            QueryContinueDrag -= OnDragQueryContinue;
            _ghost?.Close();
            _ghost = null;
            entry.IsDragSource = false;
            _dragActive = false;
            _plainDragCursor = false;
            ClearDropFeedback();
            RearmAutoCollapse();
        }
    }

    private void OnDragGiveFeedback(object sender, GiveFeedbackEventArgs e)
    {
        _ghost?.FollowCursor();
        if (!_plainDragCursor || e.Effects == DragDropEffects.None) return;
        e.UseDefaultCursors = false;
        Mouse.SetCursor(Cursors.Arrow);
        e.Handled = true;
    }

    private void OnDragQueryContinue(object sender, QueryContinueDragEventArgs e) => _ghost?.FollowCursor();

    // ------------------------------------------------------------------ entries: context menu

    private void OnEntryRightClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ShelfEntryViewModel entry) return;
        e.Handled = true;
        var item = entry.Item;
        var m = new MenuBuilder();
        m.Item("S.Item.Open", "\uE8E5", () => Activate(entry), !entry.IsOffline);
        if (!entry.IsDirectory)
            m.Item("S.Item.RunAsAdmin", "\uEA18", () => ShellActions.Launch(entry.Path, item, forceAdmin: true), !entry.IsOffline);
        if (entry.IsDirectory)
            m.Item("S.Item.OpenInExplorer", "\uE8A7", () => ShellActions.OpenFolder(entry.Path), !entry.IsOffline);
        if (item != null && !entry.IsDirectory)
        {
            m.Check("S.Item.AlwaysAdmin", item.RunAsAdmin, () => ShelfCommands.ToggleAlwaysAdmin(item));
            m.Sub("S.Item.CustomOpener", "\uE7AC", s =>
            {
                s.Item("S.Item.ChooseOpener", "\uE8E5", () => ShelfCommands.SetCustomOpener(item, false));
                s.Item("S.Item.ChooseOpenerAdmin", "\uEA18", () => ShelfCommands.SetCustomOpener(item, true));
                if (entry.HasCustomOpener)
                    s.Item("S.Item.ClearOpener", "\uE711", () => ShelfCommands.ClearCustomOpener(item),
                        headerOverride: Loc.F("S.Item.ClearOpenerNamed", Path.GetFileName(item.CustomOpener!)));
            });
        }
        m.Separator();
        m.Item("S.Item.Reveal", "\uE838", () => ShellActions.Reveal(entry.Path));
        m.Item("S.Item.CopyPath", "\uE8C8", () => ShellActions.CopyPath(entry.Path));
        if (item != null)
        {
            m.Item("S.Item.Rename", "\uE8AC", () => ShelfCommands.RenameItem(item));
            if (!_vm.IsPortal && _vm.Tabs.Count > 1)
                m.Sub("S.Item.MoveToTab", "\uE8DE", s =>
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
            m.Item("S.Item.RemoveFromBox", "\uE738", () => AppHost.Current.Repository.DeleteItem(item.Id));
        else
            m.Item("S.Common.Recycle", "\uE74D", () => ShelfCommands.RecycleEntries(new[] { entry.Path }), !entry.IsOffline);
        OpenMenu(m, null);
    }

    // ------------------------------------------------------------------ drop target (whole box)

    private enum DropKind
    {
        None,
        /// <summary>Over its own position: nothing to do, but not a forbidden drop either.</summary>
        Noop,
        /// <summary>Insert references at a gap of the active tab (re-order, move from elsewhere, add files).</summary>
        Insert,
        /// <summary>Append to a tab whose header is under the pointer.</summary>
        IntoTab,
        /// <summary>Move / copy real files into a folder tile.</summary>
        IntoEntryFolder,
        /// <summary>Open the dropped files with a tool tile.</summary>
        OpenWithTool,
        /// <summary>Move / copy real files into the folder this view lists (portal or drill-down).</summary>
        IntoCurrentFolder,
    }

    private readonly record struct DropPlan(DropKind Kind, DragDropEffects Effects, string? Hint = null, ShelfEntryViewModel? Entry = null,
        ShelfTabViewModel? Tab = null, InsertionPoint Insertion = default, bool InternalMove = false);

    private readonly record struct InternalDrag(long BoxId, long ItemId, long TabId, string Path);

    private static bool TryGetInternal(DragEventArgs e, out InternalDrag info)
    {
        info = default;
        string? raw;
        try
        {
            raw = e.Data.GetDataPresent(InternalFormat) ? e.Data.GetData(InternalFormat) as string : null;
        }
        catch (COMException)
        {
            return false;
        }
        if (raw == null) return false;
        var parts = raw.Split('|', 4);
        if (parts.Length < 4 || !long.TryParse(parts[0], out var box) || !long.TryParse(parts[1], out var item) || !long.TryParse(parts[2], out var tab)) return false;
        info = new InternalDrag(box, item, tab, parts[3]);
        return true;
    }

    private static string[]? DroppedFiles(DragEventArgs e)
    {
        try
        {
            return e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files ? files : null;
        }
        catch (COMException)
        {
            return null;
        }
    }

    private static bool IsSameOrInside(string path, string folder) =>
        (folder.TrimEnd('\\') + "\\").StartsWith(path.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    private static string FolderName(string folder) => Path.GetFileName(folder.TrimEnd('\\')) is { Length: > 0 } n ? n : folder;

    /// <summary>Tile bounds relative to <see cref="DropLayer"/> in reading order (empty while containers are being rebuilt).</summary>
    private PixelRect[] TileRects()
    {
        var rects = new PixelRect[_vm.Entries.Count];
        for (var i = 0; i < rects.Length; i++)
        {
            if (EntriesList.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement c || !c.IsVisible) return Array.Empty<PixelRect>();
            var r = c.TransformToVisual(DropLayer).TransformBounds(new Rect(0, 0, c.ActualWidth, c.ActualHeight));
            rects[i] = new PixelRect(r.X, r.Y, r.Width, r.Height);
        }
        return rects;
    }

    private int IndexOfItem(long itemId)
    {
        for (var i = 0; i < _vm.Entries.Count; i++)
            if (_vm.Entries[i].Item?.Id == itemId) return i;
        return -1;
    }

    /// <summary>Decides what a drop at the current pointer position would do.</summary>
    private DropPlan Evaluate(DragEventArgs e)
    {
        var isInternal = TryGetInternal(e, out var info);
        var files = DroppedFiles(e);
        if (!isInternal && files == null) return default;
        var copy = e.KeyStates.HasFlag(DragDropKeyStates.ControlKey);
        var storedRef = isInternal && info.ItemId > 0;

        // 1. A tab header.
        if (DataFrom<ShelfTabViewModel>(e.OriginalSource) is { } tab)
        {
            if (_vm.IsPortal) return default;
            if (storedRef)
            {
                if (info.TabId == tab.Id) return new DropPlan(DropKind.Noop, DragDropEffects.Link, InternalMove: true);
                return new DropPlan(DropKind.IntoTab, copy ? DragDropEffects.Copy : DragDropEffects.Link,
                    Loc.F(copy ? "S.Shelf.DropCopyInto" : "S.Shelf.DropMoveToTab", tab.Name), Tab: tab, InternalMove: !copy);
            }
            return files == null ? default : new DropPlan(DropKind.IntoTab, DragDropEffects.Link, Loc.F("S.Shelf.DropIntoTab", tab.Name), Tab: tab);
        }

        // 2. A folder or tool tile (its middle part; the edges mean "insert next to it").
        var point = e.GetPosition(DropLayer);
        var overEntries = Body.IsVisible && point.X >= 0 && point.Y >= 0 && point.X < DropLayer.ActualWidth && point.Y < DropLayer.ActualHeight;
        var tiles = overEntries ? TileRects() : Array.Empty<PixelRect>();
        var tileIndex = InsertionMath.TileAt(tiles, point.X, point.Y);
        if (tileIndex >= 0 && files != null && InsertionMath.IsOnCenter(tiles[tileIndex], point.X, point.Y))
        {
            var entry = _vm.Entries[tileIndex];
            if (!entry.IsOffline && !files.Any(f => DataPaths.PathEquals(f, entry.Path)))
            {
                // Stored shelf references are never turned into real file moves.
                if (entry.IsDirectory && !storedRef && !files.Any(f => IsSameOrInside(f, entry.Path)))
                    return new DropPlan(DropKind.IntoEntryFolder, copy ? DragDropEffects.Copy : DragDropEffects.Move,
                        Loc.F(copy ? "S.Shelf.DropCopyInto" : "S.Shelf.DropMoveInto", entry.Name), Entry: entry);
                // Dragging one tool onto another re-arranges them; documents (or anything from outside) open with the tool.
                if (entry.IsTool && !(isInternal && AutoCategorizer.IsToolPath(info.Path)))
                    return new DropPlan(DropKind.OpenWithTool, DragDropEffects.Link, Loc.F("S.Shelf.DropOpenWith", entry.Name), Entry: entry);
            }
        }

        // 3. A folder view (portal root or drill-down): real files go into the listed folder.
        if (_vm.CurrentFolder is { } folder)
        {
            if (files == null || storedRef || files.Any(f => IsSameOrInside(f, folder))) return default;
            if (files.All(f => DataPaths.PathEquals(Path.GetDirectoryName(f), folder))) return new DropPlan(DropKind.Noop, DragDropEffects.None);
            return new DropPlan(DropKind.IntoCurrentFolder, copy ? DragDropEffects.Copy : DragDropEffects.Move,
                Loc.F(copy ? "S.Shelf.DropCopyInto" : "S.Shelf.DropMoveInto", FolderName(folder)));
        }

        // 4. A virtual tab: references are inserted at the gap under the pointer (or appended over the title bar).
        if (_vm.ActiveTab is not { } active) return default;
        var insertion = tiles.Length > 0
            ? InsertionMath.GapAt(tiles, point.X, point.Y)
            : new InsertionPoint(_vm.Entries.Count, -1, true);
        if (storedRef)
        {
            if (info.TabId == active.Id)
            {
                var from = IndexOfItem(info.ItemId);
                if (from >= 0 && (insertion.Gap == from || insertion.Gap == from + 1))
                    return new DropPlan(DropKind.Noop, DragDropEffects.Link, InternalMove: true);
                return new DropPlan(DropKind.Insert, DragDropEffects.Link, Loc.T("S.Shelf.DropHere"), Insertion: insertion, InternalMove: true);
            }
            return new DropPlan(DropKind.Insert, copy ? DragDropEffects.Copy : DragDropEffects.Link,
                Loc.F(copy ? "S.Shelf.DropCopyInto" : "S.Shelf.DropMoveToTab", active.Name), Insertion: insertion, InternalMove: !copy);
        }
        return files == null ? default : new DropPlan(DropKind.Insert, DragDropEffects.Link, Loc.F("S.Shelf.DropIntoTab", active.Name), Insertion: insertion);
    }

    private void OnBoxDragOver(object sender, DragEventArgs e)
    {
        AutoScroll(e);
        var plan = Evaluate(e);
        e.Effects = plan.Effects;
        ShowDropFeedback(plan);
        e.Handled = true;
    }

    /// <summary>
    /// Also raised when the pointer moves between child elements; the DragEnter that follows in the same OLE
    /// callback shows the feedback again before anything is rendered. A cancelled drag (Esc) only gets this one.
    /// </summary>
    private void OnBoxDragLeave(object sender, DragEventArgs e) => ClearDropFeedback();

    private void OnBoxDrop(object sender, DragEventArgs e)
    {
        var plan = Evaluate(e);
        ClearDropFeedback();
        e.Handled = true;
        e.Effects = Execute(plan, e);
    }

    /// <returns>The effect reported to the source. Files DeskVault moved itself report "none" so the source never deletes anything.</returns>
    private DragDropEffects Execute(DropPlan plan, DragEventArgs e)
    {
        var isInternal = TryGetInternal(e, out var info);
        var files = DroppedFiles(e) ?? Array.Empty<string>();
        var copy = e.KeyStates.HasFlag(DragDropKeyStates.ControlKey);
        var repo = AppHost.Current.Repository;
        switch (plan.Kind)
        {
            case DropKind.IntoTab when plan.Tab != null:
                if (isInternal && info.ItemId > 0) repo.PlaceItems(plan.Tab.Id, new[] { info.ItemId }, int.MaxValue, copy);
                else repo.AddPathsToTabAt(plan.Tab.Id, files, int.MaxValue);
                _vm.SelectTab(plan.Tab);
                return plan.Effects;

            case DropKind.Insert when _vm.ActiveTab is { } active:
                if (isInternal && info.ItemId > 0) PlaceStoredItem(info.ItemId, info.TabId, plan.Insertion.Gap, copy);
                else repo.AddPathsToTabAt(active.Id, files, plan.Insertion.Gap);
                return plan.Effects;

            case DropKind.IntoEntryFolder when plan.Entry != null:
                MoveFilesInto(files, plan.Entry.Path, copy);
                return copy ? DragDropEffects.Copy : DragDropEffects.None;

            case DropKind.OpenWithTool when plan.Entry != null:
                ShellActions.LaunchToolWithFiles(plan.Entry.Path, files, plan.Entry.RunAsAdmin);
                return DragDropEffects.Link;

            case DropKind.IntoCurrentFolder when _vm.CurrentFolder is { } folder:
                MoveFilesInto(files, folder, copy);
                return copy ? DragDropEffects.Copy : DragDropEffects.None;

            default:
                return DragDropEffects.None;
        }
    }

    /// <summary>
    /// Puts a stored reference at a gap of the active tab: re-ordered in place when it comes from this tab (shown
    /// immediately, then saved), otherwise moved here from its tab or box (copied with Ctrl).
    /// </summary>
    private void PlaceStoredItem(long itemId, long sourceTabId, int gap, bool copy)
    {
        if (_vm.ActiveTab is not { } active) return;
        var sameTab = sourceTabId == active.Id;
        if (sameTab)
        {
            var from = IndexOfItem(itemId);
            if (from >= 0)
            {
                var to = ItemOrdering.TargetIndex(from, gap, _vm.Entries.Count);
                if (to != from) _vm.Entries.Move(from, to);
            }
        }
        AppHost.Current.Repository.PlaceItems(active.Id, new[] { itemId }, gap, copy && !sameTab);
    }

    /// <summary>Sandbox walkthrough (--demo): opens the tab holding the most items.</summary>
    internal void DemoSelectFullestTab()
    {
        var repo = AppHost.Current.Repository;
        if (_vm.Tabs.OrderByDescending(t => repo.GetItems(t.Id).Count).FirstOrDefault() is { } tab) _vm.SelectTab(tab);
    }

    /// <summary>Sandbox walkthrough (--demo): the insertion line exactly as a drag shows it before <paramref name="gap"/>.</summary>
    internal void DemoShowInsertion(int gap)
    {
        UpdateLayout();
        var tiles = TileRects();
        if (tiles.Length == 0) return;
        var point = gap >= tiles.Length ? new InsertionPoint(tiles.Length, tiles.Length - 1, true) : new InsertionPoint(gap, gap, false);
        ShowDropFeedback(new DropPlan(DropKind.Insert, DragDropEffects.Link, Loc.T("S.Shelf.DropHere"), Insertion: point, InternalMove: true));
    }

    /// <summary>Sandbox walkthrough (--demo): the drop that follows the insertion line (same code path as a real drop).</summary>
    internal void DemoDropAt(int fromIndex, int gap)
    {
        ClearDropFeedback();
        if (fromIndex < 0 || fromIndex >= _vm.Entries.Count || _vm.Entries[fromIndex].Item is not { } item) return;
        PlaceStoredItem(item.Id, item.TabId, gap, copy: false);
    }

    /// <summary>Sandbox walkthrough (--demo): the "…" menu, kept open for the capture although the app is in the background.</summary>
    internal System.Windows.Controls.ContextMenu DemoOpenMenu()
    {
        var menu = BuildBoxMenu();
        menu.Menu.StaysOpen = true;
        OpenMenu(menu, MenuButton);
        return menu.Menu;
    }

    private static void MoveFilesInto(string[] files, string folder, bool copy)
    {
        var batch = AppHost.Current.Executor.MoveOrCopyInto(files, folder, copy);
        UndoToasts.ShowBatch(batch, Loc.F(copy ? "S.Toast.CopiedInto" : "S.Toast.MovedInto", FolderName(folder)));
    }

    // ------------------------------------------------------------------ drop feedback

    private void ShowDropFeedback(DropPlan plan)
    {
        HighlightEntry(plan.Kind is DropKind.IntoEntryFolder or DropKind.OpenWithTool ? plan.Entry : null);
        HighlightTab(plan.Kind == DropKind.IntoTab ? plan.Tab : null);

        // Hovering a tab header for a moment opens it, so the item can be placed at an exact position there.
        var hoverTab = plan.Kind == DropKind.IntoTab ? plan.Tab : null;
        if (hoverTab != _hoverTab)
        {
            _hoverTab = hoverTab;
            _tabHoverTimer.Stop();
            if (hoverTab != null) _tabHoverTimer.Start();
        }

        var glow = plan.Kind == DropKind.IntoCurrentFolder || (plan.Kind == DropKind.Insert && plan.Insertion.AnchorIndex < 0 && Body.IsVisible);
        FolderGlow.Visibility = glow ? Visibility.Visible : Visibility.Collapsed;
        if (glow)
        {
            FolderGlow.Width = DropLayer.ActualWidth;
            FolderGlow.Height = DropLayer.ActualHeight;
        }

        var tiles = plan.Kind == DropKind.Insert && plan.Insertion.AnchorIndex >= 0 ? TileRects() : Array.Empty<PixelRect>();
        if (plan.Insertion.AnchorIndex >= 0 && plan.Insertion.AnchorIndex < tiles.Length)
        {
            var anchor = tiles[plan.Insertion.AnchorIndex];
            var x = plan.Insertion.AfterAnchor ? anchor.Right : anchor.Left;
            System.Windows.Controls.Canvas.SetLeft(InsertLine, x - InsertLine.Width / 2);
            System.Windows.Controls.Canvas.SetTop(InsertLine, anchor.Top + 4);
            InsertLine.Height = Math.Max(12, anchor.Height - 8);
            InsertLine.Visibility = Visibility.Visible;
        }
        else
        {
            InsertLine.Visibility = Visibility.Collapsed;
        }

        _vm.DropHint = plan.Hint;
        _plainDragCursor = plan.InternalMove;
    }

    private void ClearDropFeedback()
    {
        HighlightEntry(null);
        HighlightTab(null);
        _tabHoverTimer.Stop();
        _hoverTab = null;
        InsertLine.Visibility = Visibility.Collapsed;
        FolderGlow.Visibility = Visibility.Collapsed;
        _vm.DropHint = null;
        _plainDragCursor = false;
    }

    private void HighlightEntry(ShelfEntryViewModel? entry)
    {
        if (_highlightedEntry == entry) return;
        if (_highlightedEntry != null) _highlightedEntry.IsDropTarget = false;
        _highlightedEntry = entry;
        if (entry != null) entry.IsDropTarget = true;
    }

    private void HighlightTab(ShelfTabViewModel? tab)
    {
        if (_highlightedTab == tab) return;
        if (_highlightedTab != null) _highlightedTab.IsDropHover = false;
        _highlightedTab = tab;
        if (tab != null) tab.IsDropHover = true;
    }

    /// <summary>Scrolls the item list while a drag hovers near its top or bottom edge.</summary>
    private void AutoScroll(DragEventArgs e)
    {
        if (!Body.IsVisible) return;
        const double zone = 28;
        var p = e.GetPosition(ContentScroll);
        if (p.X < 0 || p.X > ContentScroll.ActualWidth) return;
        if (p.Y >= 0 && p.Y < zone)
            ContentScroll.ScrollToVerticalOffset(ContentScroll.VerticalOffset - (zone - p.Y) / 2 - 2);
        else if (p.Y <= ContentScroll.ActualHeight && p.Y > ContentScroll.ActualHeight - zone)
            ContentScroll.ScrollToVerticalOffset(ContentScroll.VerticalOffset + (p.Y - (ContentScroll.ActualHeight - zone)) / 2 + 2);
    }
}
