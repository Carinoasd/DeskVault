using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeskVault.App.Services;
using DeskVault.App.Views;
using DeskVault.Core.Cleaners;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;

namespace DeskVault.App.ViewModels.Dashboard;

/// <summary>Shared scan scope (desktop, Downloads, archive, custom folder).</summary>
public abstract partial class ScanScopeViewModel : ObservableObject, IDisposable
{
    [ObservableProperty] private bool _includeDesktop = true;
    [ObservableProperty] private bool _includeDownloads = true;
    [ObservableProperty] private bool _includeArchive = true;
    [ObservableProperty] private string? _customFolder;
    [ObservableProperty] private bool _isScanning;
    [ObservableProperty] private string _status = "";

    private CancellationTokenSource? _cts;

    protected IReadOnlyList<string> Roots()
    {
        var list = new List<string>();
        if (IncludeDesktop) list.Add(DataPaths.UserDesktop);
        if (IncludeDownloads) list.Add(DataPaths.Downloads);
        if (IncludeArchive && !string.IsNullOrWhiteSpace(AppHost.Current.Settings.ArchiveRoot)) list.Add(AppHost.Current.Settings.ArchiveRoot);
        if (!string.IsNullOrWhiteSpace(CustomFolder)) list.Add(CustomFolder!);
        return list.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    [RelayCommand]
    private void BrowseCustom()
    {
        var f = InputDialog.PickFolder(CustomFolder);
        if (f != null) CustomFolder = f;
    }

    [RelayCommand]
    private void ClearCustom() => CustomFolder = null;

    [RelayCommand]
    private async Task Scan()
    {
        if (IsScanning) return;
        _cts = new CancellationTokenSource();
        IsScanning = true;
        try
        {
            await RunScanAsync(Roots(), _cts.Token);
        }
        catch (OperationCanceledException)
        {
            Status = Loc.T("S.Clean.Cancelled");
        }
        finally
        {
            IsScanning = false;
            _cts.Dispose();
            _cts = null;
        }
    }

    [RelayCommand]
    private void CancelScan() => _cts?.Cancel();

    /// <summary>The dashboard closed: a running scan stops instead of hashing on for a page nobody sees.</summary>
    public void Dispose() => _cts?.Cancel();

    protected abstract Task RunScanAsync(IReadOnlyList<string> roots, CancellationToken ct);

    protected IProgress<ScanProgress> ProgressReporter() => new Progress<ScanProgress>(p =>
        Status = p.Total > 0 ? Loc.F("S.Clean.ProgressOf", StageName(p.Stage), p.Processed, p.Total) : Loc.F("S.Clean.Progress", StageName(p.Stage), p.Processed));

    private static string StageName(string stage) => Loc.T("S.Clean.Stage." + stage);
}

public sealed partial class DuplicateFileRow : ObservableObject
{
    private readonly Action _changed;

    public DuplicateFileRow(DuplicateFile file, Action changed)
    {
        File = file;
        _changed = changed;
        _isSelected = file.IsSelected;
    }

    public DuplicateFile File { get; }
    public string Name => Path.GetFileName(File.Path);
    public string Folder => Path.GetDirectoryName(File.Path) ?? "";
    public string Modified => File.Modified.ToString("g");
    public bool IsKeep => File.IsSuggestedKeep;

    [ObservableProperty] private bool _isSelected;

    partial void OnIsSelectedChanged(bool value)
    {
        File.IsSelected = value;
        _changed();
    }

    public void Sync()
    {
        IsSelected = File.IsSelected;
        OnPropertyChanged(nameof(IsKeep));
    }
}

public sealed class DuplicateGroupRow
{
    public DuplicateGroupRow(DuplicateGroup group, Action changed)
    {
        Group = group;
        Files = new ObservableCollection<DuplicateFileRow>(group.Files.Select(f => new DuplicateFileRow(f, changed)));
    }

    public DuplicateGroup Group { get; }
    public ObservableCollection<DuplicateFileRow> Files { get; }
    public string Header => Loc.F("S.Dup.GroupHeader", Files.Count, LargeFileScanner.FormatSize(Group.Size));
}

/// <summary>Dashboard page 4: duplicate cleaner (3-stage hashing, keep suggestion, recycle bin).</summary>
public sealed partial class DuplicatesPageViewModel : ScanScopeViewModel
{
    public ObservableCollection<DuplicateGroupRow> Groups { get; } = new();

    [ObservableProperty] private DuplicateKeepStrategy _keep = DuplicateKeepStrategy.Newest;
    [ObservableProperty] private string _reclaimText = "";
    [ObservableProperty] private int _selectedCount;

    partial void OnKeepChanged(DuplicateKeepStrategy value)
    {
        foreach (var g in Groups)
        {
            DuplicateScanner.ApplyKeepSuggestion(g.Group, value);
            foreach (var f in g.Files) f.Sync();
        }
        Recalculate();
    }

    protected override async Task RunScanAsync(IReadOnlyList<string> roots, CancellationToken ct)
    {
        Groups.Clear();
        Recalculate();
        Status = Loc.T("S.Clean.Scanning");
        var groups = await DuplicateScanner.ScanAsync(roots, true, Keep, ProgressReporter(), ct);
        foreach (var g in groups) Groups.Add(new DuplicateGroupRow(g, Recalculate));
        Recalculate();
        Status = groups.Count == 0 ? Loc.T("S.Dup.None") : Loc.F("S.Dup.Found", groups.Count);
    }

    private void Recalculate()
    {
        var selected = Groups.SelectMany(g => g.Files).Where(f => f.IsSelected).ToList();
        SelectedCount = selected.Count;
        ReclaimText = LargeFileScanner.FormatSize(selected.Sum(f => f.File.Size));
    }

    [RelayCommand]
    private void RecycleSelected()
    {
        var paths = Groups.SelectMany(g => g.Files).Where(f => f.IsSelected).Select(f => f.File.Path).ToList();
        if (paths.Count == 0) return;
        // Never remove every copy of a group.
        foreach (var g in Groups.Where(g => g.Files.All(f => f.IsSelected)))
        {
            ToastService.ShowInfo(Loc.T("S.Dup.KeepOneTitle"), g.Files[0].Name);
            return;
        }
        if (!InputDialog.Confirm(Loc.F("S.Dup.RecycleConfirm", paths.Count, ReclaimText), Loc.T("S.Shelf.RecycleDetail"), Loc.T("S.Common.Recycle"), danger: true)) return;
        var batch = AppHost.Current.Executor.RecyclePaths(paths, HistorySource.DuplicateCleaner, CoreText.Format("Batch.Duplicates", paths.Count));
        UndoToasts.ShowBatch(batch, Loc.T("S.Toast.Recycled"));
        var removed = new HashSet<string>(batch.Entries.Where(e => e.Status == HistoryEntryStatus.Done).Select(e => e.SourcePath), StringComparer.OrdinalIgnoreCase);
        foreach (var g in Groups.ToList())
        {
            foreach (var f in g.Files.Where(f => removed.Contains(f.File.Path)).ToList()) g.Files.Remove(f);
            if (g.Files.Count < 2) Groups.Remove(g);
        }
        Recalculate();
    }
}

public sealed record RadarRow(LargeFileInfo Info, double Fraction)
{
    public string Name => Info.Name;
    public string Folder => Info.Folder;
    public string Ext => string.IsNullOrEmpty(Info.Extension) ? "—" : Info.Extension.TrimStart('.').ToUpperInvariant();
    public string SizeText => LargeFileScanner.FormatSize(Info.Size);
    public string Modified => Info.Modified.ToString("d");
}

/// <summary>Dashboard page 5: large file radar (top 50).</summary>
public sealed partial class RadarPageViewModel : ScanScopeViewModel
{
    public RadarPageViewModel()
    {
        View = CollectionViewSource.GetDefaultView(Results);
        View.Filter = o => o is RadarRow r && Matches(r);
    }

    public ObservableCollection<RadarRow> Results { get; } = new();
    public ICollectionView View { get; }

    [ObservableProperty] private double _minSizeMb = 10;
    [ObservableProperty] private string _extensionFilter = "";
    [ObservableProperty] private string _totalText = "";

    partial void OnExtensionFilterChanged(string value) => View.Refresh();

    private bool Matches(RadarRow r)
    {
        if (string.IsNullOrWhiteSpace(ExtensionFilter)) return true;
        var wanted = ExtensionFilter.Split(new[] { ',', ' ', ';', '，' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(e => e.Trim().TrimStart('.').ToLowerInvariant());
        return wanted.Contains(r.Info.Extension.TrimStart('.').ToLowerInvariant());
    }

    protected override async Task RunScanAsync(IReadOnlyList<string> roots, CancellationToken ct)
    {
        Results.Clear();
        Status = Loc.T("S.Clean.Scanning");
        var files = await LargeFileScanner.ScanAsync(roots, 50, (long)(Math.Max(0, MinSizeMb) * 1024 * 1024), ProgressReporter(), ct);
        var max = files.Count == 0 ? 1 : files.Max(f => f.Size);
        foreach (var f in files) Results.Add(new RadarRow(f, (double)f.Size / max));
        TotalText = LargeFileScanner.FormatSize(files.Sum(f => f.Size));
        Status = files.Count == 0 ? Loc.T("S.Radar.None") : Loc.F("S.Radar.Found", files.Count, TotalText);
    }

    [RelayCommand]
    private void OpenFolder(RadarRow? row)
    {
        if (row != null) ShellActions.Reveal(row.Info.Path);
    }

    [RelayCommand]
    private void MoveToArchive(RadarRow? row)
    {
        if (row == null) return;
        if (!AppHost.Current.EnsureArchiveRoot()) return;
        var target = Path.Combine(AppHost.Current.Settings.ArchiveRoot, CoreText.Get("Folder.Large"));
        var batch = AppHost.Current.Executor.MovePathsToFolder(new[] { row.Info.Path }, target, HistorySource.LargeFileRadar, CoreText.Get("Batch.RadarArchive"));
        UndoToasts.ShowBatch(batch, Loc.F("S.Toast.MovedInto", CoreText.Get("Folder.Large")));
        if (batch.DoneCount > 0) Results.Remove(row);
    }

    [RelayCommand]
    private void Recycle(RadarRow? row)
    {
        if (row == null) return;
        if (!InputDialog.Confirm(Loc.F("S.Shelf.RecycleConfirm", row.Name), Loc.T("S.Shelf.RecycleDetail"), Loc.T("S.Common.Recycle"), danger: true)) return;
        var batch = AppHost.Current.Executor.RecyclePaths(new[] { row.Info.Path }, HistorySource.LargeFileRadar, CoreText.Get("Batch.RadarRecycle"));
        UndoToasts.ShowBatch(batch, Loc.T("S.Toast.Recycled"));
        if (batch.DoneCount > 0) Results.Remove(row);
    }
}
