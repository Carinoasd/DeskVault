using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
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

    /// <summary>Smallest width of a compact-list cell (the cells share the row evenly).</summary>
    private const double MinListTileWidth = 132;

    /// <summary>
    /// Set by the DeskVault box under the pointer when the drop re-arranges references inside DeskVault. Stored
    /// references never offer "move" to other programs, so such drops are reported as "link"; the source then
    /// shows a plain pointer instead of the shortcut cursor.
    /// </summary>
    private static bool _plainDragCursor;

    private readonly ShelfBoxViewModel _vm;
    private readonly ShelfSelection _selection = new();
    private readonly DispatcherTimer _tabHoverTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private ShelfTabViewModel? _hoverTab;
    private ShelfTabViewModel? _highlightedTab;
    private ShelfEntryViewModel? _highlightedEntry;
    private ShelfEntryViewModel? _pressedEntry;
    private ShelfEntryViewModel? _hoveredEntry;
    private ModifierKeys _pressModifiers;
    private Point _pressPoint;
    private bool _dragActive;
    private DragGhostWindow? _ghost;
    private bool _menuOpen;
    private bool _selectionSyncPending;

    /// <summary>Tile bounds measured once per drag hover; dropped on scroll, re-layout, list or tab changes.</summary>
    private PixelRect[]? _tileCache;

    /// <summary>A DragLeave that is not followed by a DragOver within this time was a real exit (or a cancelled drag).</summary>
    private readonly DispatcherTimer _dragLeaveTimer = new() { Interval = TimeSpan.FromMilliseconds(30) };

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
        _dragLeaveTimer.Tick += (_, _) => EndDropHover();
        _selection.Changed += (_, _) => ApplySelectionFlags();
        _vm.Entries.CollectionChanged += OnEntriesChanged;
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShelfBoxViewModel.IsListView)) ApplyViewMode();
            // Anything that moves the tiles (filter, icon size, drill-down, cell width); the drop hint does not.
            if (e.PropertyName != nameof(ShelfBoxViewModel.DropHint)) InvalidateTiles();
        };
        ContentScroll.ScrollChanged += (_, _) => InvalidateTiles();
        EntriesList.SizeChanged += (_, _) => InvalidateTiles();
        _marqueeScroll.Tick += (_, _) => MarqueeAutoScroll();
        BuildColorFilters();
        ApplyViewMode();
    }

    public ShelfBoxViewModel ViewModel => _vm;

    protected override bool IsBusy => _menuOpen || _dragActive || _vm.IsFilterOpen;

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
        TitleBar.SetResourceReference(System.Windows.Controls.Border.CornerRadiusProperty,
            collapsed ? "Glass.TitleCornerRadiusCollapsed" : "Glass.TitleCornerRadius");
        var vis = collapsed ? Visibility.Collapsed : Visibility.Visible;
        Body.Visibility = vis;
        Grips.Visibility = vis;
        CollapseButton.Content = collapsed ? "\uE70D" : "\uE70E";
    }

    // ------------------------------------------------------------------ grid / compact list

    private void ApplyViewMode()
    {
        EntriesList.ItemTemplate = (DataTemplate)Resources[_vm.IsListView ? "ListEntryTemplate" : "GridEntryTemplate"];
        UpdateListTileWidth(ListAreaWidth());
        InvalidateTiles();
    }

    private double ListAreaWidth() => ContentScroll.ViewportWidth > 0 ? ContentScroll.ViewportWidth : ContentScroll.ActualWidth;

    private void OnContentSizeChanged(object sender, SizeChangedEventArgs e) => UpdateListTileWidth(ListAreaWidth());

    /// <summary>Compact list cells share each row evenly (at least <see cref="MinListTileWidth"/> wide).</summary>
    private void UpdateListTileWidth(double available)
    {
        if (available <= 0) return;
        var columns = ListColumns(available);
        var width = Math.Max(60, Math.Floor(available / columns) - 4);
        if (Math.Abs(width - _vm.ListTileWidth) > 0.5) _vm.ListTileWidth = width;
    }

    private static int ListColumns(double available) => Math.Max(1, (int)(available / (MinListTileWidth + 4)));

    // ------------------------------------------------------------------ height that fits the content

    /// <summary>
    /// Height (physical px) that shows the current view without scrolling or empty space below the last row,
    /// clamped between the minimum box height and 65 % of the monitor's work area.
    /// </summary>
    public double MeasureFitHeight(PixelRect bounds)
    {
        var scale = ScaleAt(bounds);
        var widthDip = Math.Max(1, bounds.Width / scale);
        if (_vm.IsListView) UpdateListTileWidth(widthDip - 10);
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
        var repo = AppHost.Current.Repository;
        if (_vm.IsListView)
        {
            // One line per cell: every row has the same height.
            var listColumns = ListColumns(widthDip - 10);
            var rowHeight = 31.0;
            if (_vm.Entries.Count > 0 && EntriesList.ItemContainerGenerator.ContainerFromIndex(0) is FrameworkElement cell && cell.DesiredSize.Height > 0)
                rowHeight = cell.DesiredSize.Height;
            return _vm.Tabs.Max(t => Math.Ceiling(repo.GetItems(t.Id).Count / (double)listColumns)) * rowHeight;
        }
        // Frame border (2) and list margin (8); each tile has a 2 px margin on every side.
        var columns = Math.Max(1, (int)((widthDip - 10) / (_vm.TileWidth + 4)));
        var probe = new System.Windows.Controls.TextBlock
        {
            FontFamily = FontFamily,
            FontSize = TryFindResource("Glass.ItemFontSize") as double? ?? 12,
            MaxHeight = TryFindResource("Glass.ItemNameMaxHeight") as double? ?? 32,
            Width = _vm.TileWidth - 11,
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
        // A folder box or a folder opened inside a box: new items go straight into that folder (never replacing one).
        if (_vm.CurrentFolder is { } folder && !IsRolledUp)
        {
            m.Item("S.Shelf.NewFolder", "\uE8F4", () => ShelfCommands.CreateInFolder(folder, NewItemKind.Folder));
            m.Item("S.Shelf.NewTextFile", "\uE8A5", () => ShelfCommands.CreateInFolder(folder, NewItemKind.Text));
            m.Item("S.Shelf.NewMarkdown", "\uE8A5", () => ShelfCommands.CreateInFolder(folder, NewItemKind.Markdown));
            m.Separator();
        }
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
        m.Check("S.Shelf.ViewGrid", !_vm.IsListView, () => ShelfCommands.SetViewMode(box, BoxViewMode.Grid));
        m.Check("S.Shelf.ViewList", _vm.IsListView, () => ShelfCommands.SetViewMode(box, BoxViewMode.List));
        m.Item("S.Shelf.Filter", "\uE721", () => OpenFilter(null), !IsRolledUp, gesture: "Ctrl+F");
        m.Separator();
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
            var bin = ShelfCommands.IsVirtualItemShown(ShelfItemKind.RecycleBin);
            var pc = ShelfCommands.IsVirtualItemShown(ShelfItemKind.ThisPc);
            m.Check("S.Shelf.ShowRecycleBin", bin, () => ShelfCommands.SetVirtualItem(ShelfItemKind.RecycleBin, !bin, box));
            m.Check("S.Shelf.ShowThisPc", pc, () => ShelfCommands.SetVirtualItem(ShelfItemKind.ThisPc, !pc, box));
        }
        m.Separator();
        m.Item("S.Shelf.NewBox", "\uE710", () => ShelfCommands.CreateBoxInteractive());
        m.Item("S.Shelf.NewPortalBox", "\uE8B7", () => ShelfCommands.CreatePortalBoxInteractive());
        m.Item("S.Note.New", "\uE70B", () => NoteCommands.CreateInteractive());
        m.Item("S.Shelf.DeleteBox", "\uE74D", () => ShelfCommands.DeleteBox(box));
        m.Separator();
        m.Sub("S.Nav.Workspaces", "\uE7C4", TrayService.WorkspaceMenu);
        m.Item("S.Shelf.HideAll", "\uE7B3", () => AppHost.Current.ToggleDesktopWindows());
        AddDashboardMenuItem(m);
        return m;
    }

    /// <summary>Hook for the dashboard entry (set once the dashboard exists).</summary>
    public static Action<MenuBuilder>? DashboardMenuHook { get; set; }

    private static void AddDashboardMenuItem(MenuBuilder m) => DashboardMenuHook?.Invoke(m);

    // ------------------------------------------------------------------ tabs

    private static ShelfTabViewModel? TabOf(object sender) => (sender as FrameworkElement)?.DataContext as ShelfTabViewModel;

    /// <summary>The mouse wheel over the tab strip steps to the previous / next tab.</summary>
    private void OnTabStripWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (_vm.Tabs.Count < 2) return;
        var index = _vm.ActiveTab == null ? 0 : _vm.Tabs.IndexOf(_vm.ActiveTab);
        var next = Math.Clamp(index + (e.Delta > 0 ? -1 : 1), 0, _vm.Tabs.Count - 1);
        if (next == index && _vm.ActiveTab != null) return;
        var tab = _vm.Tabs[next];
        _selection.Clear();
        _vm.SelectTab(tab);
        _vm.ClearUnread(tab);
    }

    private void OnTabClick(object sender, MouseButtonEventArgs e)
    {
        if (TabOf(sender) is not { } tab) return;
        if (_vm.ActiveTab != tab) _selection.Clear();
        _vm.SelectTab(tab);
        _vm.ClearUnread(tab);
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

    private void OnDrillUp(object sender, RoutedEventArgs e)
    {
        _selection.Clear();
        _vm.DrillUp();
    }

    private void OnBreadcrumbClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not BreadcrumbSegment seg) return;
        _selection.Clear();
        _vm.DrillTo(seg);
    }

    private void OnOpenDrillInExplorer(object sender, RoutedEventArgs e)
    {
        if (_vm.CurrentFolder is { } f) ShellActions.OpenFolder(f);
    }

    // ------------------------------------------------------------------ selection (Ctrl / Shift / Ctrl+A / Esc)

    private List<string> VisibleOrder() => _vm.VisibleEntries.Select(e => e.Path).ToList();

    private List<ShelfEntryViewModel> SelectedEntries()
    {
        var order = _selection.InOrder(VisibleOrder()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return _vm.VisibleEntries.Where(e => order.Contains(e.Path)).ToList();
    }

    private void ApplySelectionFlags()
    {
        foreach (var e in _vm.Entries) e.IsSelected = _selection.Contains(e.Path);
    }

    /// <summary>After a refresh the selection keeps the entries that are still listed.</summary>
    private void OnEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        InvalidateTiles();
        if (_selectionSyncPending) return;
        _selectionSyncPending = true;
        Dispatcher.BeginInvoke(() =>
        {
            _selectionSyncPending = false;
            _selection.Retain(_vm.Entries.Select(x => x.Path).ToList());
            ApplySelectionFlags();
        }, DispatcherPriority.Background);
    }

    private void SelectAllVisible()
    {
        if (Body.Visibility != Visibility.Visible) return;
        _selection.SelectAll(VisibleOrder());
    }

    // ------------------------------------------------------------------ marquee selection

    private bool _marqueePending;
    private bool _marqueeActive;
    /// <summary>Where the marquee started, in list coordinates (it stays on the content while it scrolls).</summary>
    private Point _marqueeAnchor;
    /// <summary>The pointer over the scroll viewer (auto-scroll near its top and bottom edges).</summary>
    private Point _marqueePointer;
    private HashSet<string> _marqueeBase = new(StringComparer.OrdinalIgnoreCase);
    private List<(PixelRect Rect, string Path)> _marqueeTiles = new();
    private readonly DispatcherTimer _marqueeScroll = new() { Interval = TimeSpan.FromMilliseconds(30) };

    private static bool IsInScrollBar(object? source)
    {
        for (var d = source as DependencyObject; d != null; d = ParentOf(d))
            if (d is System.Windows.Controls.Primitives.ScrollBar) return true;
        return false;
    }

    /// <summary>Bounds (relative to <paramref name="target"/>) and paths of the tiles shown right now, in reading order.</summary>
    private List<(PixelRect Rect, string Path)> VisibleTileRects(Visual target)
    {
        var list = new List<(PixelRect, string)>();
        for (var i = 0; i < _vm.Entries.Count; i++)
        {
            if (EntriesList.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement c || !c.IsVisible) continue;
            var r = c.TransformToVisual(target).TransformBounds(new Rect(0, 0, c.ActualWidth, c.ActualHeight));
            list.Add((new PixelRect(r.X, r.Y, r.Width, r.Height), _vm.Entries[i].Path));
        }
        return list;
    }

    /// <summary>
    /// A press on the empty part of the list clears the selection (Ctrl keeps it) and starts a marquee: dragging
    /// selects every tile the blue rectangle touches, scrolling when it reaches the top or bottom edge.
    /// </summary>
    private void OnContentMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (DataFrom<ShelfEntryViewModel>(e.OriginalSource) != null || IsInScrollBar(e.OriginalSource)) return;
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (Keyboard.Modifiers == ModifierKeys.None) _selection.Clear();
        _marqueeBase = ctrl ? new HashSet<string>(_selection.Keys, StringComparer.OrdinalIgnoreCase) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _marqueeAnchor = e.GetPosition(EntriesList);
        _marqueePointer = e.GetPosition(ContentScroll);
        _marqueePending = true;
        ContentScroll.CaptureMouse();
        e.Handled = true;
    }

    private void OnContentMouseMove(object sender, MouseEventArgs e)
    {
        if (!_marqueePending && !_marqueeActive) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            EndMarquee();
            return;
        }
        _marqueePointer = e.GetPosition(ContentScroll);
        var current = e.GetPosition(EntriesList);
        if (!_marqueeActive)
        {
            if (Math.Abs(current.X - _marqueeAnchor.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(current.Y - _marqueeAnchor.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            _marqueeActive = true;
            _marqueeTiles = VisibleTileRects(EntriesList);
            _marqueeScroll.Start();
        }
        UpdateMarquee(current);
    }

    private void UpdateMarquee(Point current)
    {
        var area = GridNavigation.Between(_marqueeAnchor.X, _marqueeAnchor.Y, current.X, current.Y);
        var hits = GridNavigation.Hits(_marqueeTiles.Select(t => t.Rect).ToList(), area);
        var keys = new HashSet<string>(_marqueeBase, StringComparer.OrdinalIgnoreCase);
        foreach (var i in hits) keys.Add(_marqueeTiles[i].Path);
        _selection.SetExactly(keys, hits.Count > 0 ? _marqueeTiles[hits[^1]].Path : null);
        // Drawn in the drop layer, which clips it to the visible part of the list.
        var topLeft = EntriesList.TranslatePoint(new Point(area.X, area.Y), DropLayer);
        System.Windows.Controls.Canvas.SetLeft(Marquee, topLeft.X);
        System.Windows.Controls.Canvas.SetTop(Marquee, topLeft.Y);
        Marquee.Width = area.Width;
        Marquee.Height = area.Height;
        Marquee.Visibility = Visibility.Visible;
    }

    /// <summary>Scrolls while the marquee is held near the top or bottom edge of the list.</summary>
    private void MarqueeAutoScroll()
    {
        if (!_marqueeActive)
        {
            _marqueeScroll.Stop();
            return;
        }
        const double zone = 24;
        var y = _marqueePointer.Y;
        var delta = y < zone ? -((zone - y) / 2 + 2) : y > ContentScroll.ActualHeight - zone ? (y - (ContentScroll.ActualHeight - zone)) / 2 + 2 : 0;
        if (delta == 0) return;
        var before = ContentScroll.VerticalOffset;
        ContentScroll.ScrollToVerticalOffset(before + delta);
        ContentScroll.UpdateLayout();
        if (Math.Abs(ContentScroll.VerticalOffset - before) < 0.5) return;
        UpdateMarquee(ContentScroll.TranslatePoint(_marqueePointer, EntriesList));
    }

    private void OnContentMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_marqueePending && !_marqueeActive) return;
        EndMarquee();
        e.Handled = true;
    }

    private void OnContentLostCapture(object sender, MouseEventArgs e) => EndMarquee(releaseCapture: false);

    private void EndMarquee(bool releaseCapture = true)
    {
        if (!_marqueePending && !_marqueeActive) return;
        _marqueePending = false;
        _marqueeActive = false;
        _marqueeScroll.Stop();
        _marqueeTiles = new List<(PixelRect, string)>();
        Marquee.Visibility = Visibility.Collapsed;
        if (releaseCapture && ContentScroll.IsMouseCaptured) ContentScroll.ReleaseMouseCapture();
    }

    // ------------------------------------------------------------------ keyboard: arrows, F2, Delete

    /// <summary>Arrow keys, Home and End move the selection over the tiles shown; Shift extends it from the anchor.</summary>
    private void Navigate(NavDirection direction, bool extend)
    {
        if (Body.Visibility != Visibility.Visible) return;
        var tiles = VisibleTileRects(EntriesList);
        if (tiles.Count == 0) return;
        var caret = _selection.Caret;
        var current = caret == null ? -1 : tiles.FindIndex(t => string.Equals(t.Path, caret, StringComparison.OrdinalIgnoreCase));
        var next = GridNavigation.Next(tiles.Select(t => t.Rect).ToList(), current, direction);
        if (next < 0) return;
        var path = tiles[next].Path;
        if (extend) _selection.SelectRange(tiles.Select(t => t.Path).ToList(), path);
        else _selection.Select(path);
        var entry = _vm.Entries.FirstOrDefault(x => string.Equals(x.Path, path, StringComparison.OrdinalIgnoreCase));
        if (entry != null && EntriesList.ItemContainerGenerator.ContainerFromItem(entry) is FrameworkElement container) container.BringIntoView();
    }

    /// <summary>The entry the keyboard is on: the caret when it is selected, else the only selected entry.</summary>
    private ShelfEntryViewModel? KeyboardEntry()
    {
        var caret = _selection.Caret;
        if (caret != null && _selection.Contains(caret))
            return _vm.VisibleEntries.FirstOrDefault(e => string.Equals(e.Path, caret, StringComparison.OrdinalIgnoreCase));
        var selected = SelectedEntries();
        return selected.Count == 1 ? selected[0] : null;
    }

    /// <summary>F2: a stored reference gets a new display name; a file or folder listed from a folder is renamed.</summary>
    private void RenameKeyboardEntry()
    {
        if (KeyboardEntry() is not { } entry) return;
        if (entry.Item is { } item) ShelfCommands.RenameItem(item);
        else if (entry.IsRealPath) ShelfCommands.RenameFile(entry.Path);
    }

    /// <summary>
    /// Delete: selected references leave the box (the files stay where they are); in a folder box the selected files
    /// go to the Recycle Bin after a confirmation, with an undo notification.
    /// </summary>
    private void RemoveSelectedEntries()
    {
        var entries = SelectedEntries();
        if (entries.Count == 0) return;
        var stored = entries.Where(e => e.Item != null).Select(e => e.Item!.Id).ToList();
        if (stored.Count > 0)
        {
            _selection.Clear();
            ShelfCommands.RemoveItems(stored);
            return;
        }
        var files = entries.Where(e => e.IsRealPath).Select(e => e.Path).ToList();
        if (files.Count > 0) ShelfCommands.RecycleEntries(files);
    }

    // ------------------------------------------------------------------ colour tags

    private void BuildColorFilters()
    {
        foreach (var color in TagColors.All)
        {
            var c = color;
            var dot = new System.Windows.Shapes.Ellipse
            {
                Width = 12, Height = 12, Margin = new Thickness(2, 0, 2, 0), Fill = TagColors.Brush(c), StrokeThickness = 2,
                Cursor = Cursors.Hand, Tag = c,
            };
            dot.SetResourceReference(ToolTipProperty, TagColors.NameKey(c));
            dot.MouseLeftButtonUp += (_, e) =>
            {
                _vm.FilterColor = _vm.FilterColor == c ? ItemColor.None : c;
                e.Handled = true;
            };
            ColorFilters.Children.Add(dot);
        }
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShelfBoxViewModel.FilterColor)) MarkColorFilter();
        };
    }

    /// <summary>The chosen colour gets a ring; the others fade while one is chosen.</summary>
    private void MarkColorFilter()
    {
        foreach (var dot in ColorFilters.Children.OfType<System.Windows.Shapes.Ellipse>())
        {
            var chosen = dot.Tag is ItemColor c && c == _vm.FilterColor;
            if (chosen) dot.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Glass.Text");
            else dot.ClearValue(System.Windows.Shapes.Shape.StrokeProperty);
            dot.Opacity = _vm.FilterColor == ItemColor.None || chosen ? 1 : 0.4;
        }
    }

    /// <summary>The six colours and "clear" for the given stored items.</summary>
    private static void ColorMenu(MenuBuilder s, IReadOnlyCollection<long> ids, ItemColor current)
    {
        foreach (var color in TagColors.All)
        {
            var c = color;
            s.ColorItem(TagColors.NameKey(c), TagColors.Brush(c), () => AppHost.Current.Repository.SetItemsColor(ids, c), current == c);
        }
        s.Separator();
        s.Item("S.Color.Clear", "\uE711", () => AppHost.Current.Repository.SetItemsColor(ids, ItemColor.None), current != ItemColor.None);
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
        if (_pressedEntry == null)
        {
            // A click on the empty part of the list clears the selection.
            if (Keyboard.Modifiers == ModifierKeys.None) _selection.Clear();
            return;
        }
        _pressModifiers = Keyboard.Modifiers;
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
        // Dragging a selected entry drags the whole selection; any other entry is dragged on its own.
        var entries = _selection.Contains(entry.Path) && _selection.Count > 1 ? SelectedEntries() : new List<ShelfEntryViewModel> { entry };
        StartDrag(entries, entry);
        e.Handled = true;
    }

    private void OnEntriesMouseUp(object sender, MouseButtonEventArgs e)
    {
        var pressed = _pressedEntry;
        var modifiers = _pressModifiers;
        ResetPress();
        if (pressed == null || _dragActive) return;
        // A click: released on the tile it was pressed on.
        var hit = EntriesList.InputHitTest(e.GetPosition(EntriesList)) as DependencyObject;
        if (DataFrom<ShelfEntryViewModel>(hit) != pressed) return;
        e.Handled = true;
        var ctrl = modifiers.HasFlag(ModifierKeys.Control);
        if (modifiers.HasFlag(ModifierKeys.Shift))
        {
            _selection.SelectRange(VisibleOrder(), pressed.Path, additive: ctrl);
            return;
        }
        if (ctrl)
        {
            _selection.Toggle(pressed.Path);
            return;
        }
        _selection.Clear();
        Activate(pressed);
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

    private void OnEntryMouseEnter(object sender, MouseEventArgs e) => _hoveredEntry = (sender as FrameworkElement)?.DataContext as ShelfEntryViewModel;

    private void OnEntryMouseLeave(object sender, MouseEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext == _hoveredEntry) _hoveredEntry = null;
    }

    private void OnEntryMiddleDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || (sender as FrameworkElement)?.DataContext is not ShelfEntryViewModel entry) return;
        if (entry.IsVirtual) ShellActions.Launch(entry.Path);
        else if (entry.IsDirectory) ShellActions.OpenFolder(entry.Path);
        else ShellActions.Reveal(entry.Path);
        e.Handled = true;
    }

    private void Activate(ShelfEntryViewModel entry)
    {
        _vm.ClearUnread(_vm.CurrentFolder == null ? _vm.ActiveTab : null);
        if (entry.IsDirectory && !entry.IsOffline)
        {
            _selection.Clear();
            _vm.BeginDrillFromItem(entry.Path);
            return;
        }
        ShellActions.Launch(entry.Path, entry.Item);
    }

    private static string DragPayload(long boxId, long tabId, IReadOnlyList<ShelfEntryViewModel> entries) =>
        $"{boxId}|{tabId}|{string.Join(",", entries.Select(e => e.Item?.Id ?? 0))}|{string.Join("\n", entries.Select(e => e.Path))}";

    /// <summary>
    /// One drag for every destination: another place in this tab, another tab or box, a folder or tool tile, the
    /// Recycle Bin tile, or another program (Explorer, chat apps, the drop shelf) via the file list.
    /// </summary>
    private void StartDrag(IReadOnlyList<ShelfEntryViewModel> entries, ShelfEntryViewModel lead)
    {
        var data = new DataObject();
        var files = entries.Where(e => e.IsRealPath).Select(e => e.Path).ToArray();
        if (files.Length > 0) data.SetData(DataFormats.FileDrop, files);
        data.SetData(InternalFormat, DragPayload(_vm.Id, _vm.ActiveTab?.Id ?? 0, entries));
        // Other programs may copy or link a stored reference or a portable tool, but never move the original.
        var allowed = entries.Any(e => e.IsStored || e.IsTool)
            ? DragDropEffects.Copy | DragDropEffects.Link
            : DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link;

        _dragActive = true;
        foreach (var e in entries) e.IsDragSource = true;
        // One ghost window for the whole app, kept between drags: no window start-up when a drag begins.
        _ghost = DragGhostWindow.Present(lead.Icon, lead.Name, _vm.IconSize, entries.Count);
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
            _ghost?.Conceal();
            _ghost = null;
            foreach (var e in entries) e.IsDragSource = false;
            _dragActive = false;
            _plainDragCursor = false;
            EndDropHover();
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

    // ------------------------------------------------------------------ entries: context menus

    private void OnEntryRightClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not ShelfEntryViewModel entry) return;
        e.Handled = true;
        if (_selection.Count > 1 && _selection.Contains(entry.Path))
        {
            OpenMenu(BuildBatchMenu(SelectedEntries()), null);
            return;
        }
        if (entry.IsVirtual)
        {
            OpenMenu(BuildVirtualMenu(entry), null);
            return;
        }
        var item = entry.Item;
        var m = new MenuBuilder();
        m.Item("S.Item.Open", "\uE8E5", () => Activate(entry), !entry.IsOffline);
        m.Item("S.Preview.Quick", "\uE7B3", () => PreviewEntry(entry), entry.IsRealPath, gesture: "Space");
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
            m.Item("S.Item.Rename", "\uE8AC", () => ShelfCommands.RenameItem(item), gesture: "F2");
            m.Sub("S.Item.ColorTag", "\uE8EC", s => ColorMenu(s, new[] { item.Id }, item.Color));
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
        else if (entry.IsRealPath)
        {
            m.Item("S.Item.Rename", "\uE8AC", () => ShelfCommands.RenameFile(entry.Path), gesture: "F2");
        }
        m.Check("S.Item.PinExempt", ShelfCommands.IsPinnedExempt(entry.Path), () => ShelfCommands.TogglePinnedExempt(entry.Path));
        m.Separator();
        if (item != null)
            m.Item("S.Item.RemoveFromBox", "\uE738", () => AppHost.Current.Repository.DeleteItem(item.Id), gesture: "Del");
        else
            m.Item("S.Common.Recycle", "\uE74D", () => ShelfCommands.RecycleEntries(new[] { entry.Path }), !entry.IsOffline, gesture: "Del");
        OpenMenu(m, null);
    }

    /// <summary>Recycle Bin / This PC: open, empty (Recycle Bin, always confirmed) and remove the tile.</summary>
    private MenuBuilder BuildVirtualMenu(ShelfEntryViewModel entry)
    {
        var m = new MenuBuilder();
        if (entry.Kind == ShelfItemKind.RecycleBin)
        {
            m.Item("S.Virtual.OpenRecycleBin", "\uE8E5", () => ShellActions.Launch(entry.Path));
            m.Item("S.Virtual.EmptyRecycleBin", "\uE74D", () => ShelfCommands.EmptyRecycleBin(this), IconService.RecycleBinFull);
        }
        else
        {
            m.Item("S.Item.Open", "\uE8E5", () => ShellActions.Launch(entry.Path));
        }
        if (entry.Item is { } item)
        {
            m.Separator();
            m.Item("S.Item.Rename", "\uE8AC", () => ShelfCommands.RenameItem(item));
            m.Item("S.Item.RemoveFromBox", "\uE738", () => AppHost.Current.Repository.DeleteItem(item.Id));
        }
        return m;
    }

    /// <summary>Several selected entries: move to a tab, pin exemption, copy paths, remove from the box (never the files).</summary>
    private MenuBuilder BuildBatchMenu(IReadOnlyList<ShelfEntryViewModel> entries)
    {
        var m = new MenuBuilder();
        var stored = entries.Where(e => e.Item != null).Select(e => e.Item!).ToList();
        var paths = entries.Where(e => !e.IsVirtual).Select(e => e.Path).ToList();
        if (stored.Count > 0 && !_vm.IsPortal && _vm.Tabs.Count > 1)
            m.Sub("S.Item.MoveToTab", "\uE8DE", s =>
            {
                foreach (var t in _vm.Tabs.Where(t => t.Id != _vm.ActiveTab?.Id))
                {
                    var target = t;
                    s.Item("S.Item.MoveToTab", null, () =>
                    {
                        _selection.Clear();
                        AppHost.Current.Repository.PlaceItems(target.Id, stored.Select(i => i.Id).ToList(), int.MaxValue);
                    }, headerOverride: target.Name);
                }
            });
        if (stored.Count > 0)
        {
            var colors = stored.Select(i => i.Color).Distinct().ToList();
            m.Sub("S.Item.ColorTag", "\uE8EC", s => ColorMenu(s, stored.Select(i => i.Id).ToList(), colors.Count == 1 ? colors[0] : ItemColor.None));
        }
        if (paths.Count > 0)
        {
            m.Check("S.Item.PinExempt", paths.All(ShelfCommands.IsPinnedExempt), () => ShelfCommands.TogglePinnedExempt(paths));
            m.Item("S.Item.CopyPath", "\uE8C8", () => ShellActions.CopyPath(string.Join(Environment.NewLine, paths)));
        }
        m.Separator();
        if (stored.Count > 0)
            m.Item("S.Item.RemoveFromBox", "\uE738", () =>
            {
                _selection.Clear();
                ShelfCommands.RemoveItems(stored.Select(i => i.Id).ToList());
            });
        else if (paths.Count > 0)
            m.Item("S.Common.Recycle", "\uE74D", () => ShelfCommands.RecycleEntries(paths), entries.All(e => e.IsRealPath));
        return m;
    }

    // ------------------------------------------------------------------ keyboard and the in-box filter

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Handled) return;
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var inFilter = FilterBox.IsKeyboardFocusWithin;
        switch (e.Key)
        {
            case Key.F when ctrl:
                OpenFilter(null);
                e.Handled = true;
                break;
            case Key.A when ctrl && !inFilter:
                SelectAllVisible();
                e.Handled = true;
                break;
            case Key.Escape:
                if (!_selection.IsEmpty) _selection.Clear();
                else if (_vm.IsFilterOpen) CloseFilter();
                e.Handled = true;
                break;
            case Key.Enter when !inFilter:
                if (KeyboardEntry() is { } chosen) Activate(chosen);
                e.Handled = true;
                break;
            case Key.Space when !inFilter && Keyboard.Modifiers == ModifierKeys.None:
                PreviewEntry(FocusEntry());
                e.Handled = true;
                break;
            case Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End when !inFilter && !ctrl:
                Navigate(e.Key switch
                {
                    Key.Left => NavDirection.Left,
                    Key.Right => NavDirection.Right,
                    Key.Up => NavDirection.Up,
                    Key.Down => NavDirection.Down,
                    Key.Home => NavDirection.Home,
                    _ => NavDirection.End,
                }, Keyboard.Modifiers.HasFlag(ModifierKeys.Shift));
                e.Handled = true;
                break;
            case Key.F2 when !inFilter:
                RenameKeyboardEntry();
                e.Handled = true;
                break;
            case Key.Delete when !inFilter:
                RemoveSelectedEntries();
                e.Handled = true;
                break;
        }
    }

    /// <summary>Typing on a focused box opens the filter with what was typed.</summary>
    protected override void OnPreviewTextInput(TextCompositionEventArgs e)
    {
        base.OnPreviewTextInput(e);
        if (e.Handled || FilterBox.IsKeyboardFocusWithin || string.IsNullOrEmpty(e.Text) || char.IsControl(e.Text[0]) || char.IsWhiteSpace(e.Text[0])) return;
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) != 0) return;
        OpenFilter(e.Text);
        e.Handled = true;
    }

    private void OnFilterButtonClick(object sender, RoutedEventArgs e)
    {
        if (_vm.IsFilterOpen) CloseFilter();
        else OpenFilter(null);
    }

    private void OnFilterClear(object sender, RoutedEventArgs e) => CloseFilter();

    private void OnFilterKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                CloseFilter();
                e.Handled = true;
                break;
            case Key.Enter:
                if (_vm.VisibleEntries.FirstOrDefault() is { } first) Activate(first);
                e.Handled = true;
                break;
        }
    }

    /// <summary>Slides the filter bar open (pinyin initials, full pinyin and substrings of the names in this view).</summary>
    public void OpenFilter(string? initialText)
    {
        if (Body.Visibility != Visibility.Visible) return;
        if (!_vm.IsFilterOpen)
        {
            _vm.IsFilterOpen = true;
            FilterBar.Visibility = Visibility.Visible;
            FilterBar.BeginAnimation(HeightProperty,
                new DoubleAnimation(0, 28, TimeSpan.FromMilliseconds(150)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
        if (initialText != null) _vm.FilterText = initialText;
        Activate();
        FilterBox.Focus();
        FilterBox.CaretIndex = FilterBox.Text.Length;
    }

    public void CloseFilter()
    {
        if (!_vm.IsFilterOpen) return;
        _vm.IsFilterOpen = false;
        var anim = new DoubleAnimation(FilterBar.ActualHeight, 0, TimeSpan.FromMilliseconds(120));
        anim.Completed += (_, _) =>
        {
            if (!_vm.IsFilterOpen) FilterBar.Visibility = Visibility.Collapsed;
        };
        FilterBar.BeginAnimation(HeightProperty, anim);
        Keyboard.Focus(this);
        RearmAutoCollapse();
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
        /// <summary>Send real files to the system Recycle Bin (the Recycle Bin tile).</summary>
        IntoRecycleBin,
    }

    private readonly record struct DropPlan(DropKind Kind, DragDropEffects Effects, string? Hint = null, ShelfEntryViewModel? Entry = null,
        ShelfTabViewModel? Tab = null, InsertionPoint Insertion = default, bool InternalMove = false);

    /// <summary>A drag that started in a DeskVault box: its entries' item ids (0 for folder listings) and paths.</summary>
    private readonly record struct InternalDrag(long BoxId, long TabId, long[] ItemIds, string[] Paths)
    {
        /// <summary>Stored shelf references (they are re-arranged, never turned into file moves).</summary>
        public bool IsStored => ItemIds.Length > 0 && ItemIds.All(id => id > 0);
    }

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
        if (parts.Length < 4 || !long.TryParse(parts[0], out var box) || !long.TryParse(parts[1], out var tab)) return false;
        var ids = parts[2].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => long.TryParse(s, out var v) ? v : 0).ToArray();
        var paths = parts[3].Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (ids.Length == 0 || ids.Length != paths.Length) return false;
        info = new InternalDrag(box, tab, ids, paths);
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

    /// <summary>
    /// Tile bounds for a drag hover: measured once and then reused for every DragOver until the tiles move (scroll,
    /// re-layout, list, filter or tab change), instead of transforming every tile twice per mouse move.
    /// </summary>
    private PixelRect[] Tiles()
    {
        if (_tileCache != null) return _tileCache;
        var rects = TileRects();
        // Only a finished layout of a shown box is kept: otherwise the next DragOver simply measures again.
        if (Body.IsVisible && EntriesList.IsArrangeValid
            && EntriesList.ItemContainerGenerator.Status == System.Windows.Controls.Primitives.GeneratorStatus.ContainersGenerated)
            _tileCache = rects;
        return rects;
    }

    private void InvalidateTiles() => _tileCache = null;

    /// <summary>Tile bounds relative to <see cref="DropLayer"/> in reading order (empty while containers are being rebuilt or filtered).</summary>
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

    private List<long> CurrentItemIds() => _vm.Entries.Select(e => e.Item?.Id ?? 0).ToList();

    /// <summary>Decides what a drop at the current pointer position would do.</summary>
    private DropPlan Evaluate(DragEventArgs e)
    {
        var isInternal = TryGetInternal(e, out var info);
        var files = DroppedFiles(e);
        if (!isInternal && files == null) return default;
        var copy = e.KeyStates.HasFlag(DragDropKeyStates.ControlKey);
        var storedRef = isInternal && info.IsStored;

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

        // 2. A folder, tool or Recycle Bin tile (its middle part; the edges mean "insert next to it").
        var point = e.GetPosition(DropLayer);
        var overEntries = Body.IsVisible && point.X >= 0 && point.Y >= 0 && point.X < DropLayer.ActualWidth && point.Y < DropLayer.ActualHeight;
        var tiles = overEntries ? Tiles() : Array.Empty<PixelRect>();
        var tileIndex = InsertionMath.TileAt(tiles, point.X, point.Y);
        if (tileIndex >= 0 && files != null && InsertionMath.IsOnCenter(tiles[tileIndex], point.X, point.Y))
        {
            var entry = _vm.Entries[tileIndex];
            if (entry.Kind == ShelfItemKind.RecycleBin)
                return new DropPlan(DropKind.IntoRecycleBin, DragDropEffects.Move, Loc.T("S.Common.Recycle"), Entry: entry);
            if (!entry.IsOffline && !entry.IsVirtual && !files.Any(f => DataPaths.PathEquals(f, entry.Path)))
            {
                // Stored shelf references are never turned into real file moves.
                if (entry.IsDirectory && !storedRef && !files.Any(f => IsSameOrInside(f, entry.Path)))
                    return new DropPlan(DropKind.IntoEntryFolder, copy ? DragDropEffects.Copy : DragDropEffects.Move,
                        Loc.F(copy ? "S.Shelf.DropCopyInto" : "S.Shelf.DropMoveInto", entry.Name), Entry: entry);
                // Dragging tools onto another tool re-arranges them; documents (or anything from outside) open with the tool.
                if (entry.IsTool && !(isInternal && info.Paths.All(AutoCategorizer.IsToolPath)))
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
                var current = CurrentItemIds();
                if (ItemOrdering.MoveBlock(current, info.ItemIds, insertion.Gap).SequenceEqual(current))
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
        _dragLeaveTimer.Stop();
        AutoScroll(e);
        var plan = Evaluate(e);
        e.Effects = plan.Effects;
        ShowDropFeedback(plan);
        e.Handled = true;
    }

    /// <summary>
    /// WPF also raises DragLeave (followed by DragEnter) whenever the pointer crosses from one child element to
    /// another inside the box; clearing the feedback on each of them made the insertion line and the highlights
    /// flicker. The feedback is cleared at once only when the pointer really left the box; otherwise it waits 30 ms
    /// for the DragOver that follows (a cancelled drag never sends one, so its feedback still goes away).
    /// </summary>
    private void OnBoxDragLeave(object sender, DragEventArgs e)
    {
        _dragLeaveTimer.Stop();
        var (x, y) = Win32.DesktopLayerHelper.GetCursorPosition();
        var b = CurrentPhysicalBounds();
        if (x < b.Left || y < b.Top || x >= b.Right || y >= b.Bottom) EndDropHover();
        else _dragLeaveTimer.Start();
    }

    /// <summary>The drag hover is over (left the box, dropped or cancelled): no feedback, tiles measured afresh next time.</summary>
    private void EndDropHover()
    {
        _dragLeaveTimer.Stop();
        ClearDropFeedback();
        InvalidateTiles();
    }

    private void OnBoxDrop(object sender, DragEventArgs e)
    {
        var plan = Evaluate(e);
        EndDropHover();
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
        var stored = isInternal && info.IsStored;
        switch (plan.Kind)
        {
            case DropKind.IntoTab when plan.Tab != null:
                if (stored) repo.PlaceItems(plan.Tab.Id, info.ItemIds, int.MaxValue, copy);
                else repo.AddPathsToTabAt(plan.Tab.Id, files, int.MaxValue);
                _selection.Clear();
                _vm.SelectTab(plan.Tab);
                return plan.Effects;

            case DropKind.Insert when _vm.ActiveTab is { } active:
                if (stored) PlaceStoredItems(info.ItemIds, info.TabId, plan.Insertion.Gap, copy);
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

            case DropKind.IntoRecycleBin:
                // After the OLE drop returns: the source is not kept waiting while DeskVault may ask for confirmation.
                var ids = stored ? info.ItemIds : Array.Empty<long>();
                var dropped = files.ToList();
                Dispatcher.BeginInvoke(() => ShelfCommands.RecycleDropped(dropped, ids));
                return DragDropEffects.None;

            default:
                return DragDropEffects.None;
        }
    }

    /// <summary>
    /// Puts stored references at a gap of the active tab: re-ordered in place when they come from this tab (shown
    /// immediately, then saved), otherwise moved here from their tab or box (copied with Ctrl). A selection keeps its
    /// display order. The reload that the save triggers finds the tab already in the saved order and keeps every
    /// tile (<see cref="ShelfBoxViewModel.Load"/> reconciles instead of rebuilding), so the drop is drawn once.
    /// </summary>
    private void PlaceStoredItems(IReadOnlyList<long> itemIds, long sourceTabId, int gap, bool copy)
    {
        if (_vm.ActiveTab is not { } active) return;
        var sameTab = sourceTabId == active.Id;
        if (sameTab)
        {
            var target = ItemOrdering.MoveBlock(CurrentItemIds(), itemIds, gap);
            for (var i = 0; i < target.Count; i++)
            {
                var from = IndexOfItem(target[i]);
                if (from >= 0 && from != i) _vm.Entries.Move(from, i);
            }
        }
        AppHost.Current.Repository.PlaceItems(active.Id, itemIds, gap, copy && !sameTab);
    }

    // ------------------------------------------------------------------ sandbox walkthrough (--demo)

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
        PlaceStoredItems(new[] { item.Id }, item.TabId, gap, copy: false);
    }

    /// <summary>Sandbox walkthrough (--demo): Ctrl+click on the given entries.</summary>
    internal void DemoSelect(params int[] indices)
    {
        _selection.Clear();
        foreach (var i in indices.Where(i => i >= 0 && i < _vm.Entries.Count)) _selection.Toggle(_vm.Entries[i].Path);
    }

    /// <summary>Sandbox walkthrough (--demo): the ghost a multi-selection drag shows, next to the box.</summary>
    internal Window? DemoShowDragGhost()
    {
        var entries = SelectedEntries();
        if (entries.Count == 0) return null;
        var ghost = DragGhostWindow.Present(entries[0].Icon, entries[0].Name, _vm.IconSize, entries.Count);
        ghost.Show();
        var b = CurrentPhysicalBounds();
        DesktopLayerHelperBridge.MoveTopmost(ghost, (int)(b.Right + 8), (int)(b.Y + 40));
        return ghost;
    }

    internal void DemoClearSelection() => _selection.Clear();

    /// <summary>Sandbox walkthrough (--demo): a marquee drawn from the tile at <paramref name="from"/> to the one at <paramref name="to"/>.</summary>
    internal void DemoMarquee(int from, int to)
    {
        UpdateLayout();
        var tiles = VisibleTileRects(EntriesList);
        if (tiles.Count == 0) return;
        var a = tiles[Math.Clamp(from, 0, tiles.Count - 1)].Rect;
        var b = tiles[Math.Clamp(to, 0, tiles.Count - 1)].Rect;
        _marqueeBase = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _marqueeTiles = tiles;
        _marqueeAnchor = new Point(a.X + a.Width * 0.3, a.Y + a.Height * 0.25);
        UpdateMarquee(new Point(b.X + b.Width * 0.7, b.Y + b.Height * 0.75));
        _marqueeTiles = new List<(PixelRect, string)>();
    }

    /// <summary>Sandbox walkthrough (--demo): hides the demo marquee and clears the selection.</summary>
    internal void DemoEndMarquee()
    {
        Marquee.Visibility = Visibility.Collapsed;
        _selection.Clear();
    }

    /// <summary>Sandbox walkthrough (--demo): opens <paramref name="folder"/> inside the box, as a folder tile would.</summary>
    internal bool DemoDrillInto(string folder)
    {
        if (!Directory.Exists(folder)) return false;
        _vm.BeginDrillFromItem(folder);
        return true;
    }

    internal void DemoDrillUp()
    {
        while (_vm.IsDrilled) _vm.DrillUp();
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
        HighlightEntry(plan.Kind is DropKind.IntoEntryFolder or DropKind.OpenWithTool or DropKind.IntoRecycleBin ? plan.Entry : null);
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

        var tiles = plan.Kind == DropKind.Insert && plan.Insertion.AnchorIndex >= 0 ? Tiles() : Array.Empty<PixelRect>();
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

    /// <summary>Space: quick preview of the entry, stepping through the files and folders listed in this view.</summary>
    private void PreviewEntry(ShelfEntryViewModel? entry)
    {
        var paths = _vm.VisibleEntries.Where(e => e.IsRealPath).Select(e => e.Path).ToList();
        if (paths.Count == 0) return;
        var index = entry is { IsRealPath: true } ? paths.FindIndex(p => string.Equals(p, entry.Path, StringComparison.OrdinalIgnoreCase)) : 0;
        QuickPreviewWindow.ShowFor(paths, Math.Max(0, index), () => Activate());
    }

    /// <summary>The entry a keyboard action (Space preview) applies to: the single selection, else the hovered tile.</summary>
    internal ShelfEntryViewModel? FocusEntry()
    {
        var selected = SelectedEntries();
        return selected.Count == 1 ? selected[0] : selected.Count == 0 ? _hoveredEntry : selected[0];
    }
}

/// <summary>Moves a plain WPF window in physical pixels (demo capture of the drag ghost).</summary>
internal static class DesktopLayerHelperBridge
{
    public static void MoveTopmost(Window window, int x, int y)
    {
        var hwnd = new System.Windows.Interop.WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero) Win32.DesktopLayerHelper.MoveTopmost(hwnd, x, y);
    }
}
