using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using DeskVault.App.Services;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Layout;
using DeskVault.Core.Models;
using DeskVault.Core.Rules;

namespace DeskVault.App.ViewModels;

public sealed record CategoryOption(string Key, string Name);

public sealed partial class CategorizeEntryViewModel : ObservableObject
{
    public CategorizeEntryViewModel(CategorizedEntry entry)
    {
        Path = entry.Path;
        IsDirectory = entry.IsDirectory;
        _categoryKey = entry.CategoryKey;
    }

    public string Path { get; }
    public bool IsDirectory { get; }
    public string Name => ShelfItem.DisplayNameFor(Path);

    [ObservableProperty] private bool _include = true;
    [ObservableProperty] private string _categoryKey;
    [ObservableProperty] private ImageSource? _icon;
}

/// <summary>"One-click smart categorisation": scan the desktop, let the user adjust, then build boxes/tabs.</summary>
public sealed partial class CategorizeViewModel : ObservableObject
{
    public ObservableCollection<CategorizeEntryViewModel> Entries { get; } = new();

    public IReadOnlyList<CategoryOption> Categories { get; } =
        AutoCategorizer.CategoryOrder.Select(k => new CategoryOption(k, CoreText.Get(k))).ToList();

    [ObservableProperty] private bool _singleBox = true;
    [ObservableProperty] private bool _includeLooseFiles;
    [ObservableProperty] private int _selectedCount;

    public void Load(bool skipAlreadyShelved = true)
    {
        var roots = new[] { DataPaths.UserDesktop, DataPaths.PublicDesktop }.Where(r => !string.IsNullOrWhiteSpace(r));
        var existing = skipAlreadyShelved
            ? new HashSet<string>(AppHost.Current.Repository.GetAllItems().Select(i => i.Path), StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var portals = AppHost.Current.Repository.GetPortalPaths();
        var entries = AutoCategorizer.Categorize(AutoCategorizer.ScanDesktopEntries(roots))
            .Where(e => !existing.Contains(e.Path) && !portals.Any(p => DataPaths.PathEquals(p, e.Path)))
            .OrderBy(e => IndexOf(e.CategoryKey)).ThenBy(e => System.IO.Path.GetFileName(e.Path), StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        Entries.Clear();
        foreach (var e in entries)
        {
            var vm = new CategorizeEntryViewModel(e) { Include = e.CategoryKey != AutoCategorizer.Inbox || IncludeLooseFiles };
            vm.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(CategorizeEntryViewModel.Include)) UpdateCount();
            };
            Entries.Add(vm);
            AppHost.Current.Icons.Request(e.Path, 32, img => vm.Icon = img);
        }
        UpdateCount();
    }

    partial void OnIncludeLooseFilesChanged(bool value)
    {
        foreach (var e in Entries.Where(e => e.CategoryKey == AutoCategorizer.Inbox)) e.Include = value;
    }

    private static int IndexOf(string key)
    {
        for (var i = 0; i < AutoCategorizer.CategoryOrder.Count; i++)
            if (AutoCategorizer.CategoryOrder[i] == key) return i;
        return int.MaxValue;
    }

    private void UpdateCount() => SelectedCount = Entries.Count(e => e.Include);

    public void SelectAll(bool include)
    {
        foreach (var e in Entries) e.Include = include;
    }

    /// <summary>Writes the selection into shelf boxes. Returns the number of entries placed.</summary>
    public int Apply()
    {
        var chosen = Entries.Where(e => e.Include)
            .Select(e => new CategorizedEntry(e.Path, e.CategoryKey, AutoCategorizer.IsToolPath(e.Path), e.IsDirectory))
            .ToList();
        if (chosen.Count == 0) return 0;
        var layout = AppHost.Current.Layout;
        var work = layout?.PrimaryWorkArea ?? new PixelRect(0, 0, 1920, 1040);
        var scale = layout?.PrimaryScale ?? 1;
        var boxes = new ShelfArrangementService(AppHost.Current.Repository).ApplyCategorization(chosen, SingleBox, work, scale);
        ShelfWindowManager.RequestHeightFit(boxes.Select(b => b.Id), restack: true);
        return chosen.Count;
    }
}
