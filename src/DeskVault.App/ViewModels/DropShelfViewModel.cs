using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using DeskVault.App.Services;
using DeskVault.Core.Cleaners;
using DeskVault.Core.DropShelf;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;

namespace DeskVault.App.ViewModels;

public sealed partial class DropShelfEntryViewModel : ObservableObject
{
    public DropShelfEntryViewModel(ShelfEntry entry)
    {
        Path = entry.Path;
        Name = entry.Name;
        IsDirectory = entry.IsDirectory;
        SizeText = LargeFileScanner.FormatSize(entry.Size);
    }

    public string Path { get; }
    public string Name { get; }
    public bool IsDirectory { get; }
    public string SizeText { get; }

    [ObservableProperty] private ImageSource? _thumbnail;
}

/// <summary>State of the edge drop shelf: reference-only queue, zip packaging, pin.</summary>
public sealed partial class DropShelfViewModel : ObservableObject
{
    private readonly DropShelfQueue _queue;

    public DropShelfViewModel(DropShelfQueue queue)
    {
        _queue = queue;
        _queue.Changed += (_, _) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(Refresh);
        Refresh();
    }

    public DropShelfQueue Queue => _queue;

    public ObservableCollection<DropShelfEntryViewModel> Items { get; } = new();

    [ObservableProperty] private int _count;
    [ObservableProperty] private string _totalSizeText = "";
    [ObservableProperty] private bool _isPinned;
    [ObservableProperty] private bool _isPacking;
    [ObservableProperty] private string? _zipPath;
    [ObservableProperty] private string? _zipName;

    public bool HasItems => Count > 0;

    partial void OnCountChanged(int value) => OnPropertyChanged(nameof(HasItems));

    public void Refresh()
    {
        var entries = _queue.Items;
        Items.Clear();
        foreach (var e in entries)
        {
            var vm = new DropShelfEntryViewModel(e);
            Items.Add(vm);
            AppHost.Current.Icons.Request(e.Path, 64, img => vm.Thumbnail = img, thumbnail: !e.IsDirectory);
        }
        Count = entries.Count;
        TotalSizeText = LargeFileScanner.FormatSize(_queue.TotalSize);
        if (ZipPath != null && !File.Exists(ZipPath)) ZipPath = null;
    }

    public int Add(IEnumerable<string> paths)
    {
        var added = _queue.Add(paths);
        if (added > 0) ZipPath = null;
        return added;
    }

    public void Remove(string path)
    {
        _queue.Remove(path);
        ZipPath = null;
    }

    public void Clear()
    {
        _queue.Clear();
        ZipPath = null;
    }

    public bool CopyAllToClipboard()
    {
        var ok = ShellActions.CopyFilesToClipboard(_queue.Paths);
        if (ok) ToastService.ShowInfo(Loc.T("S.Drop.Copied"), Loc.F("S.Common.ItemsCount", Count));
        return ok;
    }

    /// <summary>Packs the queued entries into a temporary zip (originals stay untouched).</summary>
    public async Task PackAsync()
    {
        if (Count == 0 || IsPacking) return;
        IsPacking = true;
        try
        {
            var paths = _queue.Paths;
            var zip = await Task.Run(() => ZipPackager.CreateZip(paths));
            ZipPath = zip;
            ZipName = System.IO.Path.GetFileName(zip);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            AppLogger.Warn("Zip packing failed", ex);
            ToastService.ShowInfo(Loc.T("S.Drop.ZipFailed"), ex.Message);
        }
        finally
        {
            IsPacking = false;
        }
    }

    /// <summary>Removes DeskVault's own temporary zips older than one day.</summary>
    public static void CleanupOldZips()
    {
        try
        {
            foreach (var f in new DirectoryInfo(DataPaths.DropShelfTempDir).GetFiles("DeskVault_*.zip"))
                if (f.LastWriteTime < DateTime.Now.AddDays(-1)) f.Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLogger.Warn("Temp zip cleanup failed", ex);
        }
    }
}
