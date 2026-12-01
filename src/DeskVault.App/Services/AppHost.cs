using System.IO;
using System.Windows;
using DeskVault.Core.Engine;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Core.Search;
using DeskVault.Core.Storage;
using DeskVault.Win32;

namespace DeskVault.App.Services;

/// <summary>Application service hub: storage, settings, engines and window managers.</summary>
public sealed class AppHost : IDisposable
{
    private static AppHost? _current;
    private Dictionary<string, UsageRecord>? _usage;

    public static AppHost Current => _current ?? throw new InvalidOperationException("AppHost not initialised.");

    public static bool IsInitialized => _current != null;

    private AppHost(SqliteRepository repository)
    {
        Repository = repository;
        Settings = repository.LoadSettings();
        RecycleBin = new RecycleBinHelper();
        LockChecker = new FileLockChecker();
        Executor = new TidyExecutor(repository, RecycleBin, LockChecker, repository);
        Coordinator = new TidyCoordinator(Executor, () => Settings, () => Repository.GetRules(), ProtectedPaths);
        Icons = new IconService();
    }

    public static AppHost Create()
    {
        var repo = new SqliteRepository(DataPaths.DatabasePath);
        _current = new AppHost(repo);
        return _current;
    }

    public SqliteRepository Repository { get; }
    public AppSettings Settings { get; private set; }
    public RecycleBinHelper RecycleBin { get; }
    public FileLockChecker LockChecker { get; }
    public TidyExecutor Executor { get; }
    public TidyCoordinator Coordinator { get; }
    public IconService Icons { get; }

    public MessageWindow? Messages { get; private set; }
    public HotkeyService? Hotkeys { get; private set; }
    public ShelfWindowManager? Shelves { get; private set; }
    public NoteWindowManager? Notes { get; private set; }
    public DropShelfService? DropShelf { get; private set; }
    public SearchService? Search { get; private set; }
    public BackgroundTidyService? BackgroundTidy { get; private set; }
    public TrayService? Tray { get; private set; }
    public LayoutService? Layout { get; private set; }
    public DesktopIntakeService? DesktopIntake { get; private set; }
    public DesktopBehaviorService? DesktopBehavior { get; private set; }
    public ClipboardHistoryService? ClipboardHistory { get; private set; }
    public UpdateService? Updates { get; private set; }
    public QuietModeService? Quiet { get; private set; }
    public DockService? Dock { get; private set; }
    public TopBarService? TopBar { get; private set; }
    public WeatherService? Weather { get; private set; }
    public WallpaperAccentService? WallpaperAccent { get; private set; }
    public NativeIconService NativeIcons { get; } = new();

    public static string ExecutablePath => Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "DeskVault.exe");

    public event EventHandler? SettingsChanged;

    public void SaveSettings()
    {
        Repository.SaveSettings(Settings);
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ReplaceSettings(AppSettings settings)
    {
        Settings = settings;
        SaveSettings();
    }

    /// <summary>
    /// Stores new settings together with <paramref name="alsoStore"/> (e.g. imported rules) in one transaction, then
    /// switches to them; listeners hear about it after the commit, never while the database is held.
    /// </summary>
    public void ReplaceSettings(AppSettings settings, Action alsoStore)
    {
        Repository.RunInTransaction(() =>
        {
            Repository.SaveSettings(settings);
            alsoStore();
        });
        Settings = settings;
        SettingsChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Single gate for every archive-root creation: creates it (private ACL outside the profile) or
    /// refuses folders that are reparse points or owned by another account (also on any ancestor).
    /// <paramref name="confirmShared"/>: a user-chosen folder that other accounts can access needs a yes from the user.
    /// </summary>
    public bool TryEnsureArchiveRoot(string path, bool notify, bool confirmShared = false)
    {
        try
        {
            var trust = PrivateFolder.Ensure(path);
            if (trust == FolderTrust.SharedAccess && confirmShared)
                return Views.InputDialog.Confirm(Loc.T("S.Set.SharedFolderConfirm"), Loc.F("S.Set.SharedFolderDetail", path), Loc.T("S.Common.OK"));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException or NotSupportedException)
        {
            AppLogger.Warn("Archive root rejected: " + path, ex);
            if (notify) ToastService.ShowInfo(Loc.T("S.Toast.ArchiveRootUnsafe"), path);
            return false;
        }
    }

    /// <summary>Checks the configured archive root before anything is moved into it.</summary>
    public bool EnsureArchiveRoot() => TryEnsureArchiveRoot(Settings.ArchiveRoot, notify: true);

    /// <summary>Folder-portal targets plus the archive root: never moved by rules.</summary>
    public IReadOnlyCollection<string> ProtectedPaths()
    {
        var list = Repository.GetPortalPaths();
        if (!string.IsNullOrWhiteSpace(Settings.ArchiveRoot)) list.Add(Settings.ArchiveRoot);
        return list;
    }

    public void RecordUsage(string path)
    {
        var now = DateTime.Now;
        Repository.RecordUsage(path, now);
        if (_usage != null)
        {
            _usage.TryGetValue(path, out var old);
            _usage[path] = new UsageRecord(path, (old?.Count ?? 0) + 1, now);
        }
    }

    public UsageRecord? GetUsage(string path)
    {
        _usage ??= Repository.GetAllUsage();
        return _usage.GetValueOrDefault(path);
    }

    /// <summary>Starts every desktop-side service (after onboarding has completed).</summary>
    public void StartServices()
    {
        Messages = new MessageWindow();
        Layout = new LayoutService();
        Shelves = new ShelfWindowManager();
        Notes = new NoteWindowManager();
        DropShelf = new DropShelfService();
        Search = new SearchService();
        BackgroundTidy = new BackgroundTidyService();
        Tray = new TrayService(Messages);
        Hotkeys = new HotkeyService(Messages);
        DesktopIntake = new DesktopIntakeService();
        DesktopBehavior = new DesktopBehaviorService();
        ClipboardHistory = new ClipboardHistoryService(Messages);
        Updates = new UpdateService();
        Quiet = new QuietModeService();
        Weather = new WeatherService();
        Dock = new DockService();
        TopBar = new TopBarService();
        WallpaperAccent = new WallpaperAccentService();
        Quiet.Changed += (_, _) => DropShelf?.SetQuiet(Quiet.IsQuiet);

        NativeIcons.RecoverAfterCrash();
        NativeIcons.ApplyPreference();
        Shelves.LoadAll();
        Notes.LoadAll();
        Layout.Start();
        DropShelf.Start();
        Tray.Show();
        BackgroundTidy.Start();
        DesktopIntake.Start();
        DesktopBehavior.Start();
        ClipboardHistory.Start();
        Updates.Start();
        Quiet.Start();
        // Wired before the dock starts, so its first icons already include a working rocket.
        Dock.LaunchpadRequested += (_, _) => Views.LaunchpadWindow.Toggle();
        // The weather first: the dock listens to it from its first icons (both off by default, then nothing runs).
        Weather.Start();
        Dock.Start();
        TopBar.Start();
        // Off by default: then no system listener is attached and no wallpaper is read.
        WallpaperAccent.Start();
        Hotkeys.SetHandler(HotkeyKind.ToggleDesktop, ToggleDesktopWindows);
        Hotkeys.SetHandler(HotkeyKind.DropShelf, DropShelf.ToggleAtCursor);
        Hotkeys.SetHandler(HotkeyKind.Search, Search.Toggle);
        Hotkeys.SetHandler(HotkeyKind.Launchpad, Views.LaunchpadWindow.Toggle);
        Hotkeys.RegisterFromSettings();
    }

    /// <summary>
    /// After a .deskvault restore: settings, language, theme, hotkeys, the drop shelf queue, boxes, notes and the
    /// native icon switch follow the restored data. The icon state of this session is kept so exit restores correctly.
    /// </summary>
    public void ReloadAfterRestore(AppSettings previous)
    {
        var restored = Repository.LoadSettings();
        restored.OnboardingCompleted = true;
        restored.NativeIconsHiddenByApp = previous.NativeIconsHiddenByApp;
        var hideIcons = restored.HideNativeIcons;
        restored.HideNativeIcons = previous.HideNativeIcons;
        // A backup may come from someone else: every restored workspace is confirmed before its first launch.
        restored.UnreviewedWorkspaces = Repository.GetWorkspaces().Select(w => w.Id).ToList();
        Settings = restored;
        Loc.Apply(restored.Language);
        ThemeService.ApplyTheme(restored.Theme, restored.AccentColorHex);
        ThemeService.ApplyMaterial(restored.Material, restored.BoxOpacity);
        ThemeService.ApplyBoxShape(restored.BoxFontSize, restored.BoxCornerRadius);
        SaveSettings();
        if (hideIcons != previous.HideNativeIcons) NativeIcons.SetHideWhileRunning(hideIcons);
        Hotkeys?.RegisterFromSettings();
        DropShelf?.ReloadQueue();
        Shelves?.RequestSync();
        Notes?.Sync();
        // An open dock shows the restored pins and stacks at once (settings it turns off are applied by its listener).
        Dock?.ReloadAfterRestore();
        ViewModels.CountdownEvents.RaiseChanged();
    }

    /// <summary>Alt+H: shows / hides every box and note together.</summary>
    public void ToggleDesktopWindows()
    {
        if (Shelves == null) return;
        var visible = !Shelves.AreVisible;
        Shelves.SetAllVisible(visible);
        Notes?.SetAllVisible(visible);
        DesktopVisibilityChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool DesktopWindowsVisible => Shelves?.AreVisible ?? true;

    public event EventHandler? DesktopVisibilityChanged;

    public void Dispose()
    {
        WallpaperAccent?.Dispose();
        TopBar?.Dispose();
        Dock?.Dispose();
        Weather?.Dispose();
        Quiet?.Dispose();
        Updates?.Dispose();
        ClipboardHistory?.Dispose();
        DesktopBehavior?.Dispose();
        DesktopIntake?.Dispose();
        Hotkeys?.Dispose();
        BackgroundTidy?.Dispose();
        Tray?.Dispose();
        DropShelf?.Dispose();
        Layout?.Dispose();
        Shelves?.Dispose();
        Notes?.Dispose();
        if (Settings.RestoreIconsOnExit) NativeIcons.RestoreIfHiddenByApp();
        Icons.Dispose();
        Messages?.Dispose();
        ToastService.CloseAll();
    }
}
