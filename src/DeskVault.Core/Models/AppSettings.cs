namespace DeskVault.Core.Models;

public sealed class AppSettings
{
    /// <summary>"zh-TW", "zh-CN" or "en". Empty means detect from the OS on first start.</summary>
    public string Language { get; set; } = "";
    public ThemeMode Theme { get; set; } = ThemeMode.Light;
    public BoxMaterial Material { get; set; } = BoxMaterial.Frost;
    public double BoxOpacity { get; set; } = 0.82;
    public int IconSize { get; set; } = 40;
    /// <summary>Font size of the names in boxes (11–16).</summary>
    public double BoxFontSize { get; set; } = 12;
    /// <summary>Corner radius of boxes and notes in DIP (0–16).</summary>
    public double BoxCornerRadius { get; set; } = 8;
    /// <summary>Keep quiet automatically while a full-screen game, video or presentation is in front.</summary>
    public bool QuietOnFullScreen { get; set; } = true;
    /// <summary>Quiet turned on by hand until this time (DateTime.MaxValue: until turned off).</summary>
    public DateTime? QuietUntil { get; set; }
    public bool ShelvesEnabled { get; set; } = true;
    public ShelfLayoutStyle LayoutStyle { get; set; } = ShelfLayoutStyle.LeftTabbed;
    public bool GridSnap { get; set; } = true;
    public bool LockLayout { get; set; }
    public bool AutoApplySnapshots { get; set; } = true;

    public bool TidyEnabled { get; set; } = true;
    public TidyMode TidyMode { get; set; } = TidyMode.Suggest;
    public string ArchiveRoot { get; set; } = "";
    public List<string> WatchFolders { get; set; } = new();
    public List<string> WhitelistExtensions { get; set; } = new() { ".lnk", ".url", ".exe", ".rdp", ".ini" };
    public List<string> WhitelistNames { get; set; } = new() { "hosts", "desktop.ini" };
    public List<string> PinnedPaths { get; set; } = new();
    public int ScanIntervalMinutes { get; set; } = 10;
    public DateTime? TidyPausedUntil { get; set; }

    public string HotkeySearch { get; set; } = "Alt+Q";
    public string HotkeyDropShelf { get; set; } = "Alt+W";
    public string HotkeyToggleDesktop { get; set; } = "Alt+H";

    public bool AutoStart { get; set; }
    public bool RestoreIconsOnExit { get; set; } = true;
    public bool NativeIconsHiddenByApp { get; set; }

    /// <summary>Hide the Windows desktop icons while DeskVault runs (shown again on exit).</summary>
    public bool HideNativeIcons { get; set; }

    /// <summary>False for settings written by 1.0.0, whose first box filled 72 % of the screen height.</summary>
    public bool BoxHeightsFitted { get; set; }

    public bool NotesEnabled { get; set; } = true;
    public bool CountdownReminderOnStartup { get; set; } = true;
    public bool DropShelfEnabled { get; set; } = true;
    public DropShelfEdge DropShelfEdge { get; set; } = DropShelfEdge.Right;

    public bool OnboardingCompleted { get; set; }

    // ---- 1.1: desktop intake
    /// <summary>New files and shortcuts on the desktop are added to a box automatically.</summary>
    public bool AutoIntakeEnabled { get; set; } = true;
    public IntakeStrategy AutoIntakeStrategy { get; set; } = IntakeStrategy.Smart;
    /// <summary>A reference to a file deleted from the local user desktop is removed (never for other locations).</summary>
    public bool AutoIntakeRemoveDeleted { get; set; } = true;

    // ---- 1.1: desktop behaviour
    /// <summary>Win+D / "Show desktop" leaves the boxes and notes visible.</summary>
    public bool KeepVisibleOnShowDesktop { get; set; } = true;
    /// <summary>Double-clicking empty wallpaper hides / shows every box and note.</summary>
    public bool DoubleClickDesktopToggle { get; set; } = true;

    // ---- 1.1: clipboard history (drop shelf)
    public bool ClipboardHistoryEnabled { get; set; } = true;
    public bool ClipboardCaptureImages { get; set; } = true;
    public bool ClipboardPaused { get; set; }
    /// <summary>Unpinned entries kept; pinned snippets are never pruned.</summary>
    public int ClipboardMaxItems { get; set; } = 50;

    /// <summary>
    /// Workspaces that came from a restored backup: each one lists every program, argument and folder for a
    /// confirmation before it starts for the first time (or until it is saved in the editor).
    /// </summary>
    public List<long> UnreviewedWorkspaces { get; set; } = new();

    /// <summary>Double-clicking a .deskvault file opens DeskVault's restore confirmation (per-user file association).</summary>
    public bool AssociateBackupFiles { get; set; }

    // ---- 1.1: updates
    public bool AutoCheckUpdates { get; set; } = true;
    public DateTime? LastUpdateCheck { get; set; }

    public bool IsTidyPaused(DateTime now) => TidyPausedUntil is { } until && until > now;

    /// <summary>
    /// Repairs what a damaged or hand-edited settings file can hold although it is valid JSON: missing lists and
    /// texts, unknown enum values, numbers outside the ranges the settings pages allow, NaN. Returns this instance.
    /// </summary>
    public AppSettings Normalize()
    {
        var d = new AppSettings();
        Language = Language is { } lang && new[] { "zh-TW", "zh-CN", "en" }.FirstOrDefault(l => l.Equals(lang, StringComparison.OrdinalIgnoreCase)) is { } known
            ? known
            : "";
        if (!Enum.IsDefined(Theme)) Theme = d.Theme;
        if (!Enum.IsDefined(Material)) Material = d.Material;
        if (!Enum.IsDefined(LayoutStyle)) LayoutStyle = d.LayoutStyle;
        if (!Enum.IsDefined(TidyMode)) TidyMode = d.TidyMode;
        if (!Enum.IsDefined(DropShelfEdge)) DropShelfEdge = d.DropShelfEdge;
        if (!Enum.IsDefined(AutoIntakeStrategy)) AutoIntakeStrategy = d.AutoIntakeStrategy;
        BoxOpacity = InRange(BoxOpacity, d.BoxOpacity, 0.3, 1.0);
        BoxFontSize = InRange(BoxFontSize, d.BoxFontSize, 11, 16);
        BoxCornerRadius = InRange(BoxCornerRadius, d.BoxCornerRadius, 0, 16);
        IconSize = Math.Clamp(IconSize, 24, 72);
        ScanIntervalMinutes = Math.Clamp(ScanIntervalMinutes, 1, 240);
        ClipboardMaxItems = Clipboard.ClipboardPolicy.ClampMaxItems(ClipboardMaxItems);
        // Only a fully qualified folder: "" (filled in with the default archive root on load) for anything else.
        ArchiveRoot = ArchiveRoot is { } root && Path.IsPathFullyQualified(root.Trim()) ? root.Trim() : "";
        HotkeySearch ??= d.HotkeySearch;
        HotkeyDropShelf ??= d.HotkeyDropShelf;
        HotkeyToggleDesktop ??= d.HotkeyToggleDesktop;
        WatchFolders = Texts(WatchFolders);
        WhitelistExtensions = Texts(WhitelistExtensions);
        WhitelistNames = Texts(WhitelistNames);
        PinnedPaths = Texts(PinnedPaths);
        UnreviewedWorkspaces ??= new List<long>();
        return this;
    }

    private static double InRange(double value, double fallback, double min, double max) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    private static List<string> Texts(List<string>? list) =>
        list?.Where(s => !string.IsNullOrWhiteSpace(s)).ToList() ?? new List<string>();

    public AppSettings Clone()
    {
        var c = (AppSettings)MemberwiseClone();
        c.WatchFolders = new List<string>(WatchFolders);
        c.WhitelistExtensions = new List<string>(WhitelistExtensions);
        c.WhitelistNames = new List<string>(WhitelistNames);
        c.PinnedPaths = new List<string>(PinnedPaths);
        c.UnreviewedWorkspaces = new List<long>(UnreviewedWorkspaces);
        return c;
    }
}
