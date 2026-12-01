using System.Globalization;
using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeskVault.App.Services;
using DeskVault.App.Views;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Core.Theming;
using DeskVault.Win32;
using Microsoft.Win32;

namespace DeskVault.App.ViewModels.Dashboard;

public sealed record HistoryEntryRow(HistoryEntry Entry)
{
    public string Name => Path.GetFileName(Entry.SourcePath.TrimEnd('\\'));
    public string OpText => Loc.T("S.Hist.Op." + Entry.Op);
    public string From => Entry.SourcePath;
    public string? To => Entry.DestPath;
    public bool HasTo => !string.IsNullOrEmpty(Entry.DestPath);
    public string StatusText => Loc.T("S.Hist.Status." + Entry.Status) + (string.IsNullOrEmpty(Entry.Message) ? "" : " · " + Entry.Message);
    public bool CanUndo => Entry.Status == HistoryEntryStatus.Done;
    public bool IsProblem => Entry.Status is HistoryEntryStatus.Failed or HistoryEntryStatus.Skipped;
}

public sealed record HistoryBatchRow(HistoryBatch Batch)
{
    public string Title => Batch.Description;
    public string When => Batch.CreatedAt.ToString("g");
    public string SourceText => Loc.T("S.Hist.Source." + Batch.Source);
    public string Summary => Loc.F("S.Toast.BatchSummary", Batch.DoneCount, Batch.SkippedCount);
    public bool CanUndo => Batch.Entries.Any(e => e.Status == HistoryEntryStatus.Done);
    public bool IsUndone => Batch.IsUndone;
    public IReadOnlyList<HistoryEntryRow> Entries { get; } = Batch.Entries.Select(e => new HistoryEntryRow(e)).ToList();
}

/// <summary>Dashboard page 6: batch history with batch / single undo.</summary>
public sealed partial class HistoryPageViewModel : ObservableObject
{
    public HistoryPageViewModel() => Refresh();

    public ObservableCollection<HistoryBatchRow> Batches { get; } = new();

    [ObservableProperty] private bool _isEmpty;

    [RelayCommand]
    public void Refresh()
    {
        Batches.Clear();
        foreach (var b in AppHost.Current.Repository.GetBatches(300)) Batches.Add(new HistoryBatchRow(b));
        IsEmpty = Batches.Count == 0;
    }

    [RelayCommand]
    private void UndoBatch(HistoryBatchRow? row)
    {
        if (row == null) return;
        UndoToasts.Undo(row.Batch.Id);
        Refresh();
    }

    [RelayCommand]
    private void UndoEntry(HistoryEntryRow? row)
    {
        if (row == null) return;
        var ok = AppHost.Current.Executor.UndoEntry(row.Entry.Id, out var message);
        ToastService.ShowInfo(ok ? Loc.T("S.Toast.UndoDone") : Loc.T("S.Hist.UndoFailed"), message ?? row.Name);
        Refresh();
    }

    [RelayCommand]
    private void Reveal(HistoryEntryRow? row)
    {
        if (row == null) return;
        var target = row.Entry.Status == HistoryEntryStatus.Done && row.Entry.DestPath != null ? row.Entry.DestPath : row.Entry.SourcePath;
        ShellActions.Reveal(target);
    }

    [RelayCommand]
    private void ClearHistory()
    {
        if (!InputDialog.Confirm(Loc.T("S.Hist.ClearConfirm"), Loc.T("S.Hist.ClearDetail"), Loc.T("S.Hist.Clear"), danger: true)) return;
        AppHost.Current.Repository.ClearHistory();
        Refresh();
    }
}

public sealed record LanguageOption(string Code, string Name);

/// <summary>One round accent swatch on the settings page.</summary>
public sealed partial class AccentSwatch : ObservableObject
{
    public AccentSwatch(string hex, string nameKey)
    {
        Hex = hex;
        NameKey = nameKey;
        Fill = ThemeService.Brush(hex);
        RefreshName();
    }

    public string Hex { get; }

    public string NameKey { get; }

    public System.Windows.Media.SolidColorBrush Fill { get; }

    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private string _name = "";

    public void RefreshName() => Name = Loc.T(NameKey);
}

/// <summary>Dashboard page 7: appearance, language, paths, hotkeys, whitelist, startup, backup and about.</summary>
public sealed partial class SettingsPageViewModel : ObservableObject, IDisposable
{
    private readonly EventSubscriptions _events = new();
    private bool _loading;

    public SettingsPageViewModel()
    {
        Load();
        // Theme, material and language also change outside this page (box and tray menus, the shelves page, an
        // imported backup): the selected cards always follow the stored settings.
        _events.Add(h => AppHost.Current.SettingsChanged += h, h => AppHost.Current.SettingsChanged -= h, (_, _) => SyncAppearance());
        _events.Add(h => ThemeService.ThemeChanged += h, h => ThemeService.ThemeChanged -= h, (_, _) => SyncAppearance());
    }

    /// <summary>The dashboard closed: no more reloads for this page.</summary>
    public void Dispose() => _events.Dispose();

    private void SyncAppearance()
    {
        var s = AppHost.Current.Settings;
        var wasLoading = _loading;
        _loading = true;
        try
        {
            Theme = s.Theme;
            Material = s.Material;
            Language = CoreText.Normalize(s.Language);
            SyncLook(s);
        }
        finally
        {
            _loading = wasLoading;
        }
    }

    // ------------------------------------------------------------------ 1.3: style presets and accent colour

    /// <summary>The eight hand-picked accents (AccentPalette.Swatches), named in the interface language.</summary>
    public IReadOnlyList<AccentSwatch> Swatches { get; } = AccentPalette.Swatches
        .Zip(new[] { "S.Accent.Blue", "S.Accent.Ocean", "S.Accent.Sky", "S.Accent.Emerald", "S.Accent.Amber", "S.Accent.Coral", "S.Accent.Berry", "S.Accent.Indigo" },
            (hex, key) => new AccentSwatch(hex, key))
        .ToList();

    /// <summary>The preset whose every value is in place (none after any tweak).</summary>
    [ObservableProperty] private StylePresetId? _selectedPreset;
    /// <summary>An accent that is not one of the swatches (from the wallpaper or a preset) shows as one more swatch.</summary>
    [ObservableProperty] private bool _hasCustomAccent;
    [ObservableProperty] private System.Windows.Media.SolidColorBrush? _customAccentFill;
    [ObservableProperty] private string _customAccentName = "";
    [ObservableProperty] private bool _autoWallpaperAccent;

    private void SyncLook(AppSettings s)
    {
        SelectedPreset = StylePresets.Match(s);
        var hex = AccentPalette.EffectiveHex(s.AccentColorHex);
        foreach (var swatch in Swatches)
        {
            swatch.IsSelected = swatch.Hex == hex;
            swatch.RefreshName();
        }
        HasCustomAccent = Swatches.All(w => w.Hex != hex);
        CustomAccentFill = HasCustomAccent ? ThemeService.Brush(hex) : null;
        CustomAccentName = Loc.T("S.Accent.Custom");
        AutoWallpaperAccent = s.AutoWallpaperAccent;
    }

    [RelayCommand]
    private void ApplyPreset(string? id)
    {
        if (Enum.TryParse<StylePresetId>(id, out var preset)) Appearance.ApplyPreset(preset);
    }

    /// <summary>A swatch: that colour, chosen by hand (no longer following the wallpaper).</summary>
    [RelayCommand]
    private void PickAccent(string? hex) => Appearance.SetAccent(hex);

    [RelayCommand]
    private void ResetAccent() => Appearance.SetAccent("");

    /// <summary>The colour of the current wallpaper, once (the button is disabled while it is read).</summary>
    [RelayCommand]
    private Task PickFromWallpaper() => Appearance.PickFromWallpaperAsync(notify: true);

    partial void OnAutoWallpaperAccentChanged(bool value)
    {
        if (_loading) return;
        // WallpaperAccentService attaches its listener (and reads the wallpaper) or removes it when the setting is saved.
        AppHost.Current.Settings.AutoWallpaperAccent = value;
        Save();
    }

    public IReadOnlyList<LanguageOption> Languages { get; } = new[]
    {
        new LanguageOption(CoreText.TraditionalChinese, "繁體中文"),
        new LanguageOption(CoreText.SimplifiedChinese, "简体中文"),
        new LanguageOption(CoreText.English, "English"),
    };

    public ObservableCollection<string> PinnedPaths { get; } = new();

    [ObservableProperty] private ThemeMode _theme;
    [ObservableProperty] private BoxMaterial _material;
    [ObservableProperty] private string _language = "";
    [ObservableProperty] private string _archiveRoot = "";
    [ObservableProperty] private string _hotkeySearch = "";
    [ObservableProperty] private string _hotkeyDropShelf = "";
    [ObservableProperty] private string _hotkeyToggle = "";
    [ObservableProperty] private string _hotkeyLaunchpad = "";
    [ObservableProperty] private string _whitelistExtensions = "";
    [ObservableProperty] private string _whitelistNames = "";
    [ObservableProperty] private bool _autoStart;
    [ObservableProperty] private bool _restoreIconsOnExit;
    [ObservableProperty] private string? _hotkeyMessage;
    [ObservableProperty] private bool _autoCheckUpdates;
    [ObservableProperty] private bool _associateBackupFiles;

    public string Version => typeof(SettingsPageViewModel).Assembly.GetName().Version?.ToString(3) ?? "1.0.0";
    public string DataFolder => DataPaths.AppDataDir;

    private void Load()
    {
        _loading = true;
        var s = AppHost.Current.Settings;
        Theme = s.Theme;
        Material = s.Material;
        Language = CoreText.Normalize(s.Language);
        ArchiveRoot = s.ArchiveRoot;
        HotkeySearch = s.HotkeySearch;
        HotkeyDropShelf = s.HotkeyDropShelf;
        HotkeyToggle = s.HotkeyToggleDesktop;
        HotkeyLaunchpad = s.HotkeyLaunchpad;
        WhitelistExtensions = string.Join(", ", s.WhitelistExtensions);
        WhitelistNames = string.Join(", ", s.WhitelistNames);
        AutoStart = StartupManager.IsEnabled(AppHost.ExecutablePath);
        RestoreIconsOnExit = s.RestoreIconsOnExit;
        AutoCheckUpdates = s.AutoCheckUpdates;
        AssociateBackupFiles = s.AssociateBackupFiles;
        QuietOnFullScreen = s.QuietOnFullScreen;
        PinnedPaths.Clear();
        foreach (var p in s.PinnedPaths) PinnedPaths.Add(p);
        SyncQuiet();
        SyncLook(s);
        _loading = false;
    }

    // ------------------------------------------------------------------ quiet mode

    [ObservableProperty] private bool _quietOnFullScreen;
    [ObservableProperty] private bool _quietIsManual;
    [ObservableProperty] private string _quietStatus = "";

    /// <summary>What quiet mode is doing right now (empty while it is off).</summary>
    private void SyncQuiet()
    {
        var quiet = AppHost.Current.Quiet;
        quiet?.Evaluate();
        QuietIsManual = quiet?.IsManual == true;
        var until = AppHost.Current.Settings.QuietUntil;
        QuietStatus = quiet?.Reason switch
        {
            QuietReason.Manual when until == QuietMode.Indefinitely => Loc.T("S.Quiet.State.UntilOff"),
            QuietReason.Manual when until is { } u => Loc.F("S.Quiet.State.Until", u.ToString("t", CultureInfo.CurrentCulture)),
            QuietReason.FullScreen => Loc.T("S.Quiet.State.FullScreen"),
            QuietReason.Presentation => Loc.T("S.Quiet.State.Presentation"),
            _ => "",
        };
    }

    partial void OnQuietOnFullScreenChanged(bool value)
    {
        if (_loading) return;
        AppHost.Current.Settings.QuietOnFullScreen = value;
        Save();
        SyncQuiet();
    }

    [RelayCommand]
    private void QuietOneHour()
    {
        AppHost.Current.Quiet?.QuietFor(TimeSpan.FromHours(1));
        SyncQuiet();
    }

    [RelayCommand]
    private void QuietUntilOff()
    {
        AppHost.Current.Quiet?.QuietFor(null);
        SyncQuiet();
    }

    [RelayCommand]
    private void QuietEnd()
    {
        AppHost.Current.Quiet?.EndManual();
        SyncQuiet();
    }

    private void Save() => AppHost.Current.SaveSettings();

    partial void OnThemeChanged(ThemeMode value)
    {
        if (_loading) return;
        AppHost.Current.Settings.Theme = value;
        ThemeService.ApplyTheme(value);
        Save();
    }

    partial void OnMaterialChanged(BoxMaterial value)
    {
        if (_loading) return;
        ShelfCommands.SetMaterial(value);
    }

    partial void OnLanguageChanged(string value)
    {
        if (_loading || string.IsNullOrEmpty(value)) return;
        AppHost.Current.Settings.Language = value;
        Loc.Apply(value);
        Save();
    }

    partial void OnAutoCheckUpdatesChanged(bool value)
    {
        if (_loading) return;
        AppHost.Current.Settings.AutoCheckUpdates = value;
        Save();
    }

    partial void OnAssociateBackupFilesChanged(bool value)
    {
        if (_loading) return;
        if (!FullBackupCommands.SetAssociation(value))
        {
            // The registry refused: the switch shows what is really in place.
            _loading = true;
            AssociateBackupFiles = !value;
            _loading = false;
            return;
        }
        AppHost.Current.Settings.AssociateBackupFiles = value;
        Save();
    }

    [RelayCommand]
    private async Task CheckUpdates()
    {
        if (AppHost.Current.Updates is { } updates) await updates.CheckAsync(manual: true);
    }

    [RelayCommand] private Task CreateFull() => FullBackupCommands.CreateAsync();

    [RelayCommand] private Task RestoreFull() => FullBackupCommands.RestoreAsync();

    [RelayCommand] private void OpenLicenses() => LicenseWindow.ShowWindow();

    partial void OnRestoreIconsOnExitChanged(bool value)
    {
        if (_loading) return;
        AppHost.Current.Settings.RestoreIconsOnExit = value;
        Save();
    }

    partial void OnAutoStartChanged(bool value)
    {
        if (_loading) return;
        try
        {
            StartupManager.SetEnabled(value, AppHost.ExecutablePath);
            AppHost.Current.Settings.AutoStart = value;
            Save();
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            ToastService.ShowInfo(Loc.T("S.Toast.ErrorTitle"), ex.Message);
        }
    }

    [RelayCommand]
    private void BrowseArchiveRoot()
    {
        var folder = InputDialog.PickFolder(ArchiveRoot);
        if (folder == null) return;
        if (!AppHost.Current.TryEnsureArchiveRoot(folder, notify: true, confirmShared: true)) return;
        ArchiveRoot = folder;
        AppHost.Current.Settings.ArchiveRoot = folder;
        Save();
    }

    [RelayCommand]
    private void ApplyHotkeys()
    {
        foreach (var h in new[] { HotkeySearch, HotkeyDropShelf, HotkeyToggle, HotkeyLaunchpad })
        {
            if (!string.IsNullOrWhiteSpace(h) && !HotkeyGesture.TryParse(h, out _))
            {
                HotkeyMessage = Loc.F("S.Set.HotkeyInvalid", h);
                return;
            }
        }
        var s = AppHost.Current.Settings;
        s.HotkeySearch = Normalize(HotkeySearch);
        s.HotkeyDropShelf = Normalize(HotkeyDropShelf);
        s.HotkeyToggleDesktop = Normalize(HotkeyToggle);
        s.HotkeyLaunchpad = Normalize(HotkeyLaunchpad);
        Save();
        var failed = AppHost.Current.Hotkeys?.RegisterFromSettings() ?? Array.Empty<string>();
        HotkeyMessage = failed.Count == 0 ? Loc.T("S.Set.HotkeysApplied") : Loc.F("S.Set.HotkeysFailed", string.Join("、", failed));
    }

    private static string Normalize(string text) => HotkeyGesture.TryParse(text, out var g) ? g.ToString() : "";

    [RelayCommand]
    private void ApplyWhitelist()
    {
        var s = AppHost.Current.Settings;
        s.WhitelistExtensions = Core.Rules.RuleEvaluator.SplitList(WhitelistExtensions)
            .Select(Core.Rules.FileGuards.NormalizeExtension).Where(e => e.Length > 1).Distinct().ToList();
        s.WhitelistNames = WhitelistNames.Split(new[] { ',', ';', '，' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        Save();
        Load();
        ToastService.ShowInfo(Loc.T("S.Set.WhitelistSaved"), "");
    }

    [RelayCommand]
    private void RemovePinned(string? path)
    {
        if (path == null) return;
        AppHost.Current.Settings.PinnedPaths.RemoveAll(p => DataPaths.PathEquals(p, path));
        Save();
        PinnedPaths.Remove(path);
    }

    [RelayCommand]
    private void Export()
    {
        var dlg = new SaveFileDialog
        {
            FileName = $"DeskVault-backup-{DateTime.Now:yyyyMMdd}.json",
            Filter = "JSON|*.json",
            Title = Loc.T("S.Set.Export"),
        };
        if (dlg.ShowDialog() != true) return;
        File.WriteAllText(dlg.FileName, SettingsPorter.Export(AppHost.Current.Settings, AppHost.Current.Repository.GetRules()));
        ToastService.ShowInfo(Loc.T("S.Set.Exported"), dlg.FileName);
    }

    [RelayCommand]
    private void Import()
    {
        var dlg = new OpenFileDialog { Filter = "JSON|*.json", Title = Loc.T("S.Set.Import") };
        if (dlg.ShowDialog() != true) return;
        try
        {
            var backup = SettingsPorter.Import(File.ReadAllText(dlg.FileName));
            if (!InputDialog.Confirm(Loc.T("S.Set.ImportConfirm"), Loc.F("S.Set.ImportDetail", backup.Rules.Count), Loc.T("S.Set.Import"))) return;
            backup.Settings.OnboardingCompleted = true;
            // Settings and rules are stored together: an import never leaves half of it behind.
            AppHost.Current.ReplaceSettings(backup.Settings, () => AppHost.Current.Repository.ReplaceRules(backup.Rules));
            Loc.Apply(backup.Settings.Language);
            ThemeService.ApplyTheme(backup.Settings.Theme, backup.Settings.AccentColorHex);
            ThemeService.ApplyMaterial(backup.Settings.Material, backup.Settings.BoxOpacity);
            ThemeService.ApplyBoxShape(backup.Settings.BoxFontSize, backup.Settings.BoxCornerRadius);
            AppHost.Current.Hotkeys?.RegisterFromSettings();
            Load();
            ToastService.ShowInfo(Loc.T("S.Set.Imported"), dlg.FileName);
        }
        catch (InvalidDataException ex)
        {
            ToastService.ShowInfo(Loc.T("S.Set.ImportFailed"), ex.Message);
        }
    }

    [RelayCommand] private void OpenDataFolder() => ShellActions.OpenFolder(DataPaths.AppDataDir);
    [RelayCommand] private void OpenLogsFolder() => ShellActions.OpenFolder(DataPaths.LogsDir);
}
