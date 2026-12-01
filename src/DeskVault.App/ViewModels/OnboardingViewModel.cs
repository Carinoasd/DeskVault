using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeskVault.App.Services;
using DeskVault.Core.Cleaners;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;

namespace DeskVault.App.ViewModels;

public sealed partial class DriveOption : ObservableObject
{
    public DriveOption(string root, string label, string archivePath, string freeText, double usedFraction, bool recommended)
    {
        Root = root;
        Label = label;
        ArchivePath = archivePath;
        FreeText = freeText;
        UsedFraction = usedFraction;
        IsRecommended = recommended;
    }

    public string Root { get; }
    public string Label { get; }
    public string ArchivePath { get; }
    public string FreeText { get; }
    public double UsedFraction { get; }
    public bool IsRecommended { get; }

    [ObservableProperty] private bool _isSelected;
}

/// <summary>30-second welcome wizard: archive location → smart shelves preview → run mode.</summary>
public sealed partial class OnboardingViewModel : ObservableObject
{
    public OnboardingViewModel()
    {
        _archiveRoot = AppHost.Current.Settings.ArchiveRoot;
        _hideNativeIcons = AppHost.Current.NativeIcons.HideWhileRunning;
        LoadDrives();
        Categorize.Load(skipAlreadyShelved: true);
    }

    public ObservableCollection<DriveOption> Drives { get; } = new();
    public CategorizeViewModel Categorize { get; } = new();

    [ObservableProperty] private int _step = 1;
    [ObservableProperty] private string _archiveRoot;
    [ObservableProperty] private bool _createNote = true;
    [ObservableProperty] private TidyMode _mode = TidyMode.Suggest;
    [ObservableProperty] private bool _hideNativeIcons;
    /// <summary>New installs choose here (on by default); upgrades from 1.1 keep the dock off until it is turned on.</summary>
    [ObservableProperty] private bool _enableDock = true;

    public bool NativeIconsAvailable => AppHost.Current.NativeIcons.IsAvailable;

    /// <summary>The ten interface languages, each by its own name (preselected from Windows on the first start).</summary>
    public IReadOnlyList<LanguageOption> Languages => Loc.Languages;

    [ObservableProperty] private string _language = Loc.Current;

    /// <summary>
    /// Switches the whole interface at once and keeps the choice. Names already made in the previous language (the
    /// drive labels, the categories of the preview) are made again; the chosen archive folder stays.
    /// </summary>
    partial void OnLanguageChanged(string value)
    {
        if (string.IsNullOrEmpty(value) || value == Loc.Current) return;
        var host = AppHost.Current;
        host.Settings.Language = value;
        Loc.Apply(value);
        host.SaveSettings();
        var archive = ArchiveRoot;
        LoadDrives();
        var match = Drives.FirstOrDefault(d => DataPaths.PathEquals(d.ArchivePath, archive));
        foreach (var d in Drives) d.IsSelected = d == match;
        ArchiveRoot = archive;
        Categorize.Load(skipAlreadyShelved: true);
    }

    public bool IsStep1 => Step == 1;
    public bool IsStep2 => Step == 2;
    public bool IsStep3 => Step == 3;
    public bool CanGoBack => Step > 1;
    public bool IsLastStep => Step == 3;

    partial void OnStepChanged(int value)
    {
        OnPropertyChanged(nameof(IsStep1));
        OnPropertyChanged(nameof(IsStep2));
        OnPropertyChanged(nameof(IsStep3));
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(IsLastStep));
    }

    /// <summary>Lists fixed drives; recommends a non-system drive with plenty of free space (sandboxed runs keep the sandbox path).</summary>
    private void LoadDrives()
    {
        Drives.Clear();
        var defaultRoot = DataPaths.DefaultArchiveRoot;
        if (DataPaths.IsSandboxed)
        {
            var only = new DriveOption(Path.GetPathRoot(defaultRoot) ?? "", Loc.T("S.Onb.DefaultLocation"), defaultRoot, "", 0, true) { IsSelected = true };
            Drives.Add(only);
            ArchiveRoot = defaultRoot;
            return;
        }
        var systemRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        var drives = new List<DriveInfo>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType == DriveType.Fixed && d.IsReady) drives.Add(d);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        // The per-user Documents folder stays the default; another drive is only recommended when the
        // system drive is nearly full. Archives on other drives live in a per-user subfolder that is
        // created with a private ACL (see PrivateFolder).
        var system = drives.FirstOrDefault(d => string.Equals(d.Name, systemRoot, StringComparison.OrdinalIgnoreCase));
        var systemLow = system == null || system.AvailableFreeSpace < 10L * 1024 * 1024 * 1024;
        var best = !systemLow ? null : drives
            .Where(d => !string.Equals(d.Name, systemRoot, StringComparison.OrdinalIgnoreCase) && d.AvailableFreeSpace > 20L * 1024 * 1024 * 1024)
            .OrderByDescending(d => d.AvailableFreeSpace).FirstOrDefault();
        foreach (var d in drives)
        {
            var isSystem = string.Equals(d.Name, systemRoot, StringComparison.OrdinalIgnoreCase);
            var path = isSystem ? defaultRoot : Path.Combine(d.Name, "DeskVault_Archive_" + Core.Rules.FilenameTemplateResolver.SanitizeFileName(Environment.UserName));
            var label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? d.Name.TrimEnd('\\') : $"{d.VolumeLabel} ({d.Name.TrimEnd('\\')})";
            var used = d.TotalSize > 0 ? 1 - (double)d.AvailableFreeSpace / d.TotalSize : 0;
            var recommended = best == null ? isSystem : d == best;
            Drives.Add(new DriveOption(d.Name, label, path,
                Loc.F("S.Onb.FreeOf", LargeFileScanner.FormatSize(d.AvailableFreeSpace), LargeFileScanner.FormatSize(d.TotalSize)), used, recommended));
        }
        var preferred = Drives.FirstOrDefault(d => d.IsRecommended) ?? Drives.FirstOrDefault();
        if (preferred != null)
        {
            preferred.IsSelected = true;
            ArchiveRoot = preferred.ArchivePath;
        }
    }

    [RelayCommand]
    private void SelectDrive(DriveOption? drive)
    {
        if (drive == null) return;
        foreach (var d in Drives) d.IsSelected = d == drive;
        ArchiveRoot = drive.ArchivePath;
    }

    [RelayCommand]
    private void BrowseArchive()
    {
        var folder = Views.InputDialog.PickFolder(ArchiveRoot);
        if (folder == null) return;
        foreach (var d in Drives) d.IsSelected = false;
        ArchiveRoot = folder;
    }

    [RelayCommand]
    private void Next()
    {
        if (Step < 3) Step++;
    }

    [RelayCommand]
    private void Back()
    {
        if (Step > 1) Step--;
    }

    /// <summary>Applies every choice; returns the number of shelved items.</summary>
    public int Finish()
    {
        var host = AppHost.Current;
        var s = host.Settings;
        s.ArchiveRoot = string.IsNullOrWhiteSpace(ArchiveRoot) ? DataPaths.DefaultArchiveRoot : ArchiveRoot;
        // Fail closed: an archive root that cannot be created privately falls back to Documents.
        if (!host.TryEnsureArchiveRoot(s.ArchiveRoot, notify: true, confirmShared: true))
        {
            s.ArchiveRoot = DataPaths.DefaultArchiveRoot;
            host.TryEnsureArchiveRoot(s.ArchiveRoot, notify: false);
        }
        s.TidyMode = Mode;
        s.TidyEnabled = true;
        s.DockEnabled = EnableDock;
        if (s.WatchFolders.Count == 0) s.WatchFolders.Add(DataPaths.UserDesktop);
        s.OnboardingCompleted = true;
        host.SaveSettings();
        var placed = Categorize.Apply();
        if (host.Repository.GetBoxes().Count == 0) ShelfCommands.CreateBox(CoreText.Get("Box.Default"));
        if (CreateNote && host.Repository.GetNotes().Count == 0) NoteCommands.Create(CoreText.Get("Note.Default"));
        if (HideNativeIcons != host.NativeIcons.HideWhileRunning) ShelfCommands.SetHideNativeIcons(HideNativeIcons);
        return placed;
    }

    /// <summary>Closing the wizard early keeps safe defaults and never asks again.</summary>
    public static void CompleteWithDefaults()
    {
        var host = AppHost.Current;
        host.Settings.OnboardingCompleted = true;
        host.SaveSettings();
        if (host.Repository.GetBoxes().Count == 0) ShelfCommands.CreateBox(CoreText.Get("Box.Default"));
    }
}
