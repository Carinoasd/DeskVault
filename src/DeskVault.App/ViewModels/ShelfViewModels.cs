using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using DeskVault.App.Controls;
using DeskVault.App.Services;
using DeskVault.Core.Engine;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Core.Rules;
using DeskVault.Core.Search;

namespace DeskVault.App.ViewModels;

public sealed partial class ShelfEntryViewModel : ObservableObject
{
    /// <summary>What the tile shows of its reference (the stored item is edited in place, so it is kept apart).</summary>
    private readonly (string Path, string? Alias, bool Admin, string? Opener, bool OpenerAdmin) _shown;

    public ShelfEntryViewModel(string path, ShelfItem? item)
    {
        Path = path;
        Item = item;
        IsVirtual = VirtualItems.IsVirtual(path);
        Kind = VirtualItems.KindOf(path);
        IsDirectory = !IsVirtual && Directory.Exists(path);
        IsOffline = !IsVirtual && !IsDirectory && !File.Exists(path);
        RunAsAdmin = item?.RunAsAdmin ?? false;
        Color = item?.Color ?? ItemColor.None;
        _shown = Shown(path, item);
    }

    private static (string, string?, bool, string?, bool) Shown(string path, ShelfItem? item) =>
        (path, item?.Alias, item?.RunAsAdmin ?? false, item?.CustomOpener, item?.CustomOpenerAsAdmin ?? false);

    /// <summary>True when the stored <paramref name="item"/> would draw exactly this tile (no file access).</summary>
    internal bool LooksLike(ShelfItem item) => Item?.Id == item.Id && _shown == Shown(item.Path, item);

    /// <summary>True when a fresh folder listing shows the same file or folder.</summary>
    internal bool LooksLike(ShelfEntryViewModel listed) => Item == null && listed.Item == null && Path == listed.Path && IsDirectory == listed.IsDirectory;

    /// <summary>Takes the freshly stored copy of the reference (its tab, position or colour may differ) without rebuilding the tile.</summary>
    internal void Rebind(ShelfItem item)
    {
        Item = item;
        Color = item.Color;
    }

    /// <summary>A built-in shell item (Recycle Bin, This PC): never a file.</summary>
    public bool IsVirtual { get; }

    public ShelfItemKind Kind { get; }

    /// <summary>A real file or folder that exists (what can be dragged out, recycled or previewed).</summary>
    public bool IsRealPath => !IsVirtual && !IsOffline;

    public string Path { get; }

    /// <summary>The stored reference (null for entries listed from a folder portal or drill-down).</summary>
    public ShelfItem? Item { get; private set; }

    public bool IsStored => Item != null;

    public string Name => Item?.DisplayName ?? ShelfItem.DisplayNameFor(Path);

    public bool IsDirectory { get; }

    public bool IsTool => !IsVirtual && !IsDirectory && AutoCategorizer.IsToolPath(Path) && !Path.EndsWith(".rdp", StringComparison.OrdinalIgnoreCase)
                          && !string.Equals(System.IO.Path.GetFileName(Path), "hosts", StringComparison.OrdinalIgnoreCase);

    public bool HasCustomOpener => !string.IsNullOrWhiteSpace(Item?.CustomOpener);

    [ObservableProperty] private ImageSource? _icon;
    [ObservableProperty] private bool _isOffline;
    [ObservableProperty] private bool _runAsAdmin;
    [ObservableProperty] private bool _isDropTarget;
    [ObservableProperty] private bool _isDragSource;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private bool _isFilteredOut;
    [ObservableProperty] private ItemColor _color;

    public Brush? ColorBrush => TagColors.Brush(Color);

    public bool HasColor => Color != ItemColor.None;

    partial void OnColorChanged(ItemColor value)
    {
        OnPropertyChanged(nameof(ColorBrush));
        OnPropertyChanged(nameof(HasColor));
    }

    public string ToolTipText => IsVirtual ? Name : IsOffline ? Loc.T("S.Shelf.Offline") + "\n" + Path : Path;

    /// <summary>
    /// The icon as drawn: the grey version only while the entry is offline, made once per icon when it is first
    /// needed. Every other tile is a single plain image (no converter, no opacity mask).
    /// </summary>
    public ImageSource? DisplayIcon => IsOffline ? IconEffects.Grayscale(Icon) : Icon;

    partial void OnIconChanged(ImageSource? value) => OnPropertyChanged(nameof(DisplayIcon));

    partial void OnIsOfflineChanged(bool value)
    {
        OnPropertyChanged(nameof(ToolTipText));
        OnPropertyChanged(nameof(DisplayIcon));
    }
}

public sealed partial class ShelfTabViewModel : ObservableObject
{
    public ShelfTabViewModel(ShelfTab tab) => Tab = tab;

    public ShelfTab Tab { get; }
    public long Id => Tab.Id;

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private bool _isDropHover;
    /// <summary>Entries that arrived on their own (desktop intake) and were not looked at yet.</summary>
    [ObservableProperty] private int _unread;
}

public sealed record BreadcrumbSegment(string Name, string Path);

public sealed partial class ShelfBoxViewModel : ObservableObject, IDisposable
{
    private FileSystemWatcher? _folderWatcher;
    private Debouncer? _folderDebouncer;

    public ShelfBoxViewModel(ShelfBox box) => Box = box;

    public ShelfBox Box { get; private set; }
    public long Id => Box.Id;

    public ObservableCollection<ShelfTabViewModel> Tabs { get; } = new();
    public ObservableCollection<ShelfEntryViewModel> Entries { get; } = new();
    public ObservableCollection<BreadcrumbSegment> Breadcrumb { get; } = new();

    [ObservableProperty] private string _name = "";
    [ObservableProperty] private ShelfTabViewModel? _activeTab;
    [ObservableProperty] private string? _drillPath;
    [ObservableProperty] private bool _isCollapsed;
    [ObservableProperty] private string? _dropHint;
    [ObservableProperty] private double _iconSize = 40;
    [ObservableProperty] private bool _isListView;
    [ObservableProperty] private double _listTileWidth = 150;
    [ObservableProperty] private bool _isFilterOpen;
    [ObservableProperty] private string _filterText = "";
    /// <summary>The colour the filter bar shows only (None: every colour).</summary>
    [ObservableProperty] private ItemColor _filterColor;

    public bool IsPortal => Box.Mode == BoxMode.FolderPortal;
    public bool IsDrilled => DrillPath != null;
    public bool ShowTabs => !IsPortal && !IsDrilled && Tabs.Count > 1;
    public double TileWidth => IconSize + 40;

    /// <summary>The badge next to the box name when the tab strip is hidden (one tab only).</summary>
    public int TitleUnread => !ShowTabs && !IsPortal && !IsDrilled ? ActiveTab?.Unread ?? 0 : 0;

    public bool IsFiltering => IsFilterOpen && (FilterText.Trim().Length > 0 || FilterColor != ItemColor.None);

    /// <summary>Entries shown right now (the filter hides the others).</summary>
    public IEnumerable<ShelfEntryViewModel> VisibleEntries => Entries.Where(e => !e.IsFilteredOut);

    partial void OnFilterTextChanged(string value) => ApplyFilter();

    partial void OnFilterColorChanged(ItemColor value) => ApplyFilter();

    partial void OnIsFilterOpenChanged(bool value)
    {
        if (!value)
        {
            FilterText = "";
            FilterColor = ItemColor.None;
        }
        ApplyFilter();
    }

    /// <summary>In-box filter: substring, pinyin initials and full pinyin of the name (no loose fuzzy matches), and one colour tag.</summary>
    public void ApplyFilter()
    {
        var q = IsFilterOpen ? FilterText.Trim() : "";
        var color = IsFilterOpen ? FilterColor : ItemColor.None;
        foreach (var e in Entries)
            e.IsFilteredOut = (q.Length > 0 && SearchMatcher.Score(q, e.Name) < 45) || (color != ItemColor.None && e.Color != color);
        OnPropertyChanged(nameof(IsFiltering));
    }

    /// <summary>Clears a tab's badge (opening the tab or clicking one of its items).</summary>
    public void ClearUnread(ShelfTabViewModel? tab)
    {
        if (tab == null || tab.Unread == 0) return;
        tab.Unread = 0;
        OnPropertyChanged(nameof(TitleUnread));
        AppHost.Current.Repository.ClearTabUnread(tab.Id);
    }

    /// <summary>Rebuilds the tiles with freshly loaded icons (kept tiles of other tabs are dropped as well).</summary>
    public void ReloadIcons()
    {
        _visitedTabs.Clear();
        RefreshEntries();
    }

    /// <summary>Re-requests the Recycle Bin icons (its empty / full state changed).</summary>
    public void RefreshVirtualIcons()
    {
        var size = (int)Math.Round(IconSize * 1.5);
        foreach (var e in Entries.Where(e => e.Kind == ShelfItemKind.RecycleBin).ToList())
            AppHost.Current.Icons.Request(e.Path, size, img => e.Icon = img);
    }

    /// <summary>Folder whose contents are listed (portal root or drilled folder); null for virtual tabs.</summary>
    public string? CurrentFolder => DrillPath ?? (IsPortal ? Box.PortalPath : null);

    partial void OnIconSizeChanged(double value)
    {
        OnPropertyChanged(nameof(TileWidth));
        // Icons are loaded for one size: tiles kept from other tabs would show them blurred.
        _visitedTabs.Clear();
    }

    partial void OnDrillPathChanged(string? value)
    {
        OnPropertyChanged(nameof(IsDrilled));
        OnPropertyChanged(nameof(ShowTabs));
        OnPropertyChanged(nameof(CurrentFolder));
        OnPropertyChanged(nameof(TitleUnread));
    }

    /// <summary>
    /// Reloads tabs and entries from storage (keeps the drill-down when it still exists). Unchanged tabs and
    /// tiles are kept exactly as they are and nothing is announced for values that did not change, so the reload
    /// that follows every save (a drop already shown in place, a rename, a new desktop file) redraws only what changed.
    /// </summary>
    public void Load(ShelfBox box)
    {
        var before = (IsPortal, ShowTabs, CurrentFolder, TitleUnread);
        Box = box;
        Name = box.Name;
        IconSize = AppHost.Current.Settings.IconSize;
        IsListView = box.ViewMode == BoxViewMode.List;
        var repo = AppHost.Current.Repository;
        var tabs = repo.GetTabs(box.Id);
        if (Tabs.Select(t => t.Id).SequenceEqual(tabs.Select(t => t.Id)))
        {
            for (var i = 0; i < tabs.Count; i++)
            {
                Tabs[i].Tab.Name = tabs[i].Name;
                Tabs[i].Name = tabs[i].Name;
                Tabs[i].Unread = tabs[i].UnreadCount;
            }
        }
        else
        {
            Tabs.Clear();
            foreach (var t in tabs) Tabs.Add(new ShelfTabViewModel(t) { Name = t.Name, Unread = t.UnreadCount });
            foreach (var gone in _visitedTabs.Keys.Where(id => tabs.All(t => t.Id != id)).ToList()) _visitedTabs.Remove(gone);
        }
        ActiveTab = Tabs.FirstOrDefault(t => t.Id == box.ActiveTabId) ?? Tabs.FirstOrDefault();
        foreach (var t in Tabs) t.IsActive = t == ActiveTab;
        if (DrillPath != null && !Directory.Exists(DrillPath)) DrillPath = null;
        if (before.IsPortal != IsPortal) OnPropertyChanged(nameof(IsPortal));
        if (before.ShowTabs != ShowTabs) OnPropertyChanged(nameof(ShowTabs));
        if (!string.Equals(before.CurrentFolder, CurrentFolder, StringComparison.Ordinal)) OnPropertyChanged(nameof(CurrentFolder));
        if (before.TitleUnread != TitleUnread) OnPropertyChanged(nameof(TitleUnread));
        RefreshEntries(force: false);
    }

    public void SelectTab(ShelfTabViewModel tab)
    {
        if (ActiveTab == tab && DrillPath == null) return;
        DrillPath = null;
        ActiveTab = tab;
        foreach (var t in Tabs) t.IsActive = t == tab;
        Box.ActiveTabId = tab.Id;
        AppHost.Current.Repository.UpdateBox(Box, notify: false);
        RefreshEntries();
        ClearUnread(tab);
        OnPropertyChanged(nameof(TitleUnread));
    }

    public void DrillInto(string folder)
    {
        if (!Directory.Exists(folder)) return;
        DrillPath = folder;
        RefreshEntries();
    }

    /// <summary>"Back one level": returns to the tab / portal root when leaving the first drilled folder.</summary>
    public void DrillUp()
    {
        if (DrillPath == null) return;
        var parent = System.IO.Path.GetDirectoryName(DrillPath.TrimEnd('\\'));
        if (IsPortal)
            DrillPath = parent == null || DataPaths.PathEquals(parent, Box.PortalPath) || !IsInside(parent, Box.PortalPath) ? null : parent;
        else
            DrillPath = parent == null || _drillRoot == null || DataPaths.PathEquals(DrillPath, _drillRoot) || !IsInside(parent, _drillRoot) ? null : parent;
        RefreshEntries();
    }

    public void DrillTo(BreadcrumbSegment segment)
    {
        DrillPath = string.IsNullOrEmpty(segment.Path) ? null : segment.Path;
        RefreshEntries();
    }

    private string? _drillRoot;

    private static bool IsInside(string path, string? root) =>
        root != null && (path.TrimEnd('\\') + "\\").StartsWith(root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Opens a folder entry inside the box. In a portal box the drill is relative to the portal root.</summary>
    public void BeginDrillFromItem(string folder)
    {
        if (!IsPortal && DrillPath == null) _drillRoot = folder;
        DrillInto(folder);
    }

    /// <summary>The tab or folder <see cref="Entries"/> currently lists ("t:&lt;id&gt;", "f:&lt;path&gt;").</summary>
    private string? _listed;

    /// <summary>The tab <see cref="Entries"/> currently lists (null for a folder view).</summary>
    private long? _listedTab;

    /// <summary>
    /// Tiles of tabs opened earlier, reused when the tab is opened again: no file checks for unchanged references and
    /// the icons are there at once. Dropped when the icon size changes.
    /// </summary>
    private readonly Dictionary<long, List<ShelfEntryViewModel>> _visitedTabs = new();

    private string? ViewKey(string? folder) => folder != null ? "f:" + folder : ActiveTab != null ? "t:" + ActiveTab.Id : null;

    /// <param name="force">
    /// False: when the same tab or folder is still on screen, only what changed is updated (see <see cref="Reconcile"/>);
    /// true: the list is rebuilt (another tab or folder was opened, or the icon size changed).
    /// </param>
    public void RefreshEntries(bool force = true)
    {
        var size = (int)Math.Round(IconSize * 1.5);
        var folder = CurrentFolder;
        var key = ViewKey(folder);
        var items = folder == null && ActiveTab != null ? AppHost.Current.Repository.GetItems(ActiveTab.Id) : null;
        if (!force && key != null && key == _listed)
        {
            var next = items != null ? ReuseFor(items, Entries) : ReuseFor(ListFolder(folder!).ToList());
            // A kept tile may have changed colour under an active colour filter.
            if (Reconcile(next, size) || IsFiltering) ApplyFilter();
            UpdateBreadcrumb();
            return;
        }
        if (_listedTab is { } leaving && key != _listed) _visitedTabs[leaving] = Entries.ToList();
        Entries.Clear();
        StopWatcher();
        _listed = key;
        _listedTab = items != null ? ActiveTab!.Id : null;
        IEnumerable<ShelfEntryViewModel> entries;
        if (folder != null)
        {
            entries = ListFolder(folder);
            StartWatcher(folder);
        }
        else if (items != null)
        {
            entries = _visitedTabs.Remove(ActiveTab!.Id, out var kept)
                ? ReuseFor(items, kept)
                : items.Select(i => new ShelfEntryViewModel(i.Path, i));
        }
        else
        {
            entries = Enumerable.Empty<ShelfEntryViewModel>();
        }
        foreach (var e in entries)
        {
            Entries.Add(e);
            if (e.Icon != null) continue;
            var entry = e;
            AppHost.Current.Icons.Request(e.Path, size, img => entry.Icon = img);
        }
        UpdateBreadcrumb();
        ApplyFilter();
    }

    /// <summary>
    /// The tiles for the stored items of a tab: an unchanged reference keeps its tile from <paramref name="shown"/>
    /// (only the stored copy is swapped in); only new or edited references get a new tile, so unchanged ones cost no
    /// file access at all.
    /// </summary>
    private static List<ShelfEntryViewModel> ReuseFor(IReadOnlyList<ShelfItem> items, IEnumerable<ShelfEntryViewModel> shown)
    {
        var current = new Dictionary<long, ShelfEntryViewModel>();
        foreach (var e in shown)
            if (e.Item != null) current.TryAdd(e.Item.Id, e);
        var next = new List<ShelfEntryViewModel>(items.Count);
        foreach (var item in items)
        {
            if (current.TryGetValue(item.Id, out var e) && e.LooksLike(item))
            {
                e.Rebind(item);
                next.Add(e);
                continue;
            }
            var fresh = new ShelfEntryViewModel(item.Path, item);
            // Same file with a new name or badge: the new tile starts with the icon already on screen.
            if (e != null && string.Equals(e.Path, item.Path, StringComparison.OrdinalIgnoreCase)) fresh.Icon = e.Icon;
            next.Add(fresh);
        }
        return next;
    }

    /// <summary>The tiles for a fresh listing of the folder on screen: files and folders still there keep their tile.</summary>
    private List<ShelfEntryViewModel> ReuseFor(IReadOnlyList<ShelfEntryViewModel> listed)
    {
        var current = new Dictionary<string, ShelfEntryViewModel>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in Entries) current.TryAdd(e.Path, e);
        return listed.Select(l => current.TryGetValue(l.Path, out var e) && e.LooksLike(l) ? e : l).ToList();
    }

    /// <summary>
    /// Brings <see cref="Entries"/> to <paramref name="next"/> touching only what changed: kept tiles stay (with their
    /// icon, selection and container), new ones are inserted, gone ones removed, moved ones moved. A drop that already
    /// re-ordered the tab on screen therefore finds nothing to do.
    /// </summary>
    /// <returns>True when the list changed.</returns>
    private bool Reconcile(IReadOnlyList<ShelfEntryViewModel> next, int size) =>
        ListSync.Apply(Entries, next, e => AppHost.Current.Icons.Request(e.Path, size, img => e.Icon = img));

    private static IEnumerable<ShelfEntryViewModel> ListFolder(string folder)
    {
        List<string> dirs, files;
        try
        {
            var opts = new EnumerationOptions { AttributesToSkip = FileAttributes.Hidden | FileAttributes.System, IgnoreInaccessible = true };
            dirs = Directory.EnumerateDirectories(folder, "*", opts).OrderBy(p => p, StringComparer.CurrentCultureIgnoreCase).ToList();
            files = Directory.EnumerateFiles(folder, "*", opts).OrderBy(p => p, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Array.Empty<ShelfEntryViewModel>();
        }
        return dirs.Concat(files).Select(p => new ShelfEntryViewModel(p, null));
    }

    /// <summary>Rebuilds the breadcrumb only when its segments change (a reload of the same view leaves it alone).</summary>
    private void UpdateBreadcrumb()
    {
        var segments = new List<BreadcrumbSegment>();
        if (DrillPath != null)
        {
            segments.Add(new BreadcrumbSegment(IsPortal ? Name : ActiveTab?.Name ?? Name, ""));
            // Segments below the portal root, or from the drilled shelf folder downwards.
            var stopAt = IsPortal ? Box.PortalPath?.TrimEnd('\\') : System.IO.Path.GetDirectoryName(_drillRoot?.TrimEnd('\\') ?? "")?.TrimEnd('\\');
            var chain = new List<string>();
            var current = DrillPath.TrimEnd('\\');
            var guard = 0;
            while (!string.IsNullOrEmpty(current) && !string.Equals(current, stopAt, StringComparison.OrdinalIgnoreCase) && guard++ < 64)
            {
                chain.Insert(0, current);
                current = System.IO.Path.GetDirectoryName(current)?.TrimEnd('\\') ?? "";
            }
            segments.AddRange(chain.Select(p => new BreadcrumbSegment(System.IO.Path.GetFileName(p), p)));
        }
        if (Breadcrumb.SequenceEqual(segments)) return;
        Breadcrumb.Clear();
        foreach (var s in segments) Breadcrumb.Add(s);
    }

    private void StartWatcher(string folder)
    {
        try
        {
            // A change inside the listed folder only adds or removes the tiles concerned.
            _folderDebouncer = new Debouncer(TimeSpan.FromMilliseconds(400), () =>
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => RefreshEntries(force: false)));
            _folderWatcher = new FileSystemWatcher(folder)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
            };
            _folderWatcher.Created += (_, _) => _folderDebouncer.Trigger();
            _folderWatcher.Deleted += (_, _) => _folderDebouncer.Trigger();
            _folderWatcher.Renamed += (_, _) => _folderDebouncer.Trigger();
            _folderWatcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            AppLogger.Warn("Folder portal watcher failed: " + folder, ex);
        }
    }

    private void StopWatcher()
    {
        if (_folderWatcher != null)
        {
            _folderWatcher.EnableRaisingEvents = false;
            _folderWatcher.Dispose();
            _folderWatcher = null;
        }
        _folderDebouncer?.Dispose();
        _folderDebouncer = null;
    }

    /// <summary>Background existence check: offline entries turn grey but are never removed.</summary>
    public void RecheckOffline()
    {
        var snapshot = Entries.Where(e => !e.IsVirtual).ToList();
        Task.Run(() => snapshot.Select(e => (e, offline: !File.Exists(e.Path) && !Directory.Exists(e.Path))).ToList())
            .ContinueWith(t =>
            {
                if (t.IsFaulted) return;
                foreach (var (e, offline) in t.Result)
                {
                    if (e.IsOffline == offline) continue;
                    e.IsOffline = offline;
                    if (!offline) AppHost.Current.Icons.Request(e.Path, (int)Math.Round(IconSize * 1.5), img => e.Icon = img);
                }
            }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    public void Dispose() => StopWatcher();
}
