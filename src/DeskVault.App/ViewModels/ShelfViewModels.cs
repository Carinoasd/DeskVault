using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using DeskVault.App.Services;
using DeskVault.Core.Engine;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Core.Rules;
using DeskVault.Core.Search;

namespace DeskVault.App.ViewModels;

public sealed partial class ShelfEntryViewModel : ObservableObject
{
    public ShelfEntryViewModel(string path, ShelfItem? item)
    {
        Path = path;
        Item = item;
        IsVirtual = VirtualItems.IsVirtual(path);
        Kind = VirtualItems.KindOf(path);
        IsDirectory = !IsVirtual && Directory.Exists(path);
        IsOffline = !IsVirtual && !IsDirectory && !File.Exists(path);
        RunAsAdmin = item?.RunAsAdmin ?? false;
    }

    /// <summary>A built-in shell item (Recycle Bin, This PC): never a file.</summary>
    public bool IsVirtual { get; }

    public ShelfItemKind Kind { get; }

    /// <summary>A real file or folder that exists (what can be dragged out, recycled or previewed).</summary>
    public bool IsRealPath => !IsVirtual && !IsOffline;

    public string Path { get; }

    /// <summary>The stored reference (null for entries listed from a folder portal or drill-down).</summary>
    public ShelfItem? Item { get; }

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

    public string ToolTipText => IsVirtual ? Name : IsOffline ? Loc.T("S.Shelf.Offline") + "\n" + Path : Path;

    partial void OnIsOfflineChanged(bool value) => OnPropertyChanged(nameof(ToolTipText));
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

    public bool IsPortal => Box.Mode == BoxMode.FolderPortal;
    public bool IsDrilled => DrillPath != null;
    public bool ShowTabs => !IsPortal && !IsDrilled && Tabs.Count > 1;
    public double TileWidth => IconSize + 40;

    /// <summary>The badge next to the box name when the tab strip is hidden (one tab only).</summary>
    public int TitleUnread => !ShowTabs && !IsPortal && !IsDrilled ? ActiveTab?.Unread ?? 0 : 0;

    public bool IsFiltering => IsFilterOpen && FilterText.Trim().Length > 0;

    /// <summary>Entries shown right now (the filter hides the others).</summary>
    public IEnumerable<ShelfEntryViewModel> VisibleEntries => Entries.Where(e => !e.IsFilteredOut);

    partial void OnFilterTextChanged(string value) => ApplyFilter();

    partial void OnIsFilterOpenChanged(bool value)
    {
        if (!value) FilterText = "";
        ApplyFilter();
    }

    /// <summary>In-box type-to-filter: substring, pinyin initials and full pinyin (no loose fuzzy matches).</summary>
    public void ApplyFilter()
    {
        var q = IsFilterOpen ? FilterText.Trim() : "";
        foreach (var e in Entries) e.IsFilteredOut = q.Length > 0 && SearchMatcher.Score(q, e.Name) < 45;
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

    /// <summary>Re-requests the Recycle Bin icons (its empty / full state changed).</summary>
    public void RefreshVirtualIcons()
    {
        var size = (int)Math.Round(IconSize * 1.5);
        foreach (var e in Entries.Where(e => e.Kind == ShelfItemKind.RecycleBin).ToList())
            AppHost.Current.Icons.Request(e.Path, size, img => e.Icon = img);
    }

    /// <summary>Folder whose contents are listed (portal root or drilled folder); null for virtual tabs.</summary>
    public string? CurrentFolder => DrillPath ?? (IsPortal ? Box.PortalPath : null);

    partial void OnIconSizeChanged(double value) => OnPropertyChanged(nameof(TileWidth));

    partial void OnDrillPathChanged(string? value)
    {
        OnPropertyChanged(nameof(IsDrilled));
        OnPropertyChanged(nameof(ShowTabs));
        OnPropertyChanged(nameof(CurrentFolder));
        OnPropertyChanged(nameof(TitleUnread));
    }

    /// <summary>
    /// Reloads tabs and entries from storage (keeps the drill-down when it still exists). Unchanged tabs and
    /// items are kept as they are, so a drop that was already shown in place does not flicker.
    /// </summary>
    public void Load(ShelfBox box)
    {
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
        }
        ActiveTab = Tabs.FirstOrDefault(t => t.Id == box.ActiveTabId) ?? Tabs.FirstOrDefault();
        foreach (var t in Tabs) t.IsActive = t == ActiveTab;
        if (DrillPath != null && !Directory.Exists(DrillPath)) DrillPath = null;
        OnPropertyChanged(nameof(IsPortal));
        OnPropertyChanged(nameof(ShowTabs));
        OnPropertyChanged(nameof(CurrentFolder));
        OnPropertyChanged(nameof(TitleUnread));
        RefreshEntries(force: false);
    }

    private static bool SameItem(ShelfItem? a, ShelfItem b) =>
        a != null && a.Id == b.Id && a.Path == b.Path && a.Alias == b.Alias && a.RunAsAdmin == b.RunAsAdmin
        && a.CustomOpener == b.CustomOpener && a.CustomOpenerAsAdmin == b.CustomOpenerAsAdmin;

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

    /// <param name="force">False: a virtual tab whose stored items are unchanged (same order) is left as it is.</param>
    public void RefreshEntries(bool force = true)
    {
        var size = (int)Math.Round(IconSize * 1.5);
        var folder = CurrentFolder;
        List<ShelfItem>? items = null;
        if (folder == null && ActiveTab != null)
        {
            items = AppHost.Current.Repository.GetItems(ActiveTab.Id);
            if (!force && _folderWatcher == null && Entries.Count == items.Count && Entries.Zip(items).All(p => SameItem(p.First.Item, p.Second)))
            {
                UpdateBreadcrumb();
                return;
            }
        }
        Entries.Clear();
        StopWatcher();
        IEnumerable<ShelfEntryViewModel> entries;
        if (folder != null)
        {
            entries = ListFolder(folder);
            StartWatcher(folder);
        }
        else if (items != null)
        {
            entries = items.Select(i => new ShelfEntryViewModel(i.Path, i));
        }
        else
        {
            entries = Array.Empty<ShelfEntryViewModel>();
        }
        foreach (var e in entries)
        {
            Entries.Add(e);
            var entry = e;
            AppHost.Current.Icons.Request(e.Path, size, img => entry.Icon = img);
        }
        UpdateBreadcrumb();
        ApplyFilter();
    }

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

    private void UpdateBreadcrumb()
    {
        Breadcrumb.Clear();
        if (DrillPath == null) return;
        Breadcrumb.Add(new BreadcrumbSegment(IsPortal ? Name : ActiveTab?.Name ?? Name, ""));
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
        foreach (var p in chain) Breadcrumb.Add(new BreadcrumbSegment(System.IO.Path.GetFileName(p), p));
    }

    private void StartWatcher(string folder)
    {
        try
        {
            _folderDebouncer = new Debouncer(TimeSpan.FromMilliseconds(400), () =>
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(RefreshEntries));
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
