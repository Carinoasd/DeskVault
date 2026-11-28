namespace DeskVault.Core.Models;

public sealed class AppSettings
{
    /// <summary>"zh-TW", "zh-CN" or "en". Empty means detect from the OS on first start.</summary>
    public string Language { get; set; } = "";
    public ThemeMode Theme { get; set; } = ThemeMode.Light;
    public BoxMaterial Material { get; set; } = BoxMaterial.Frost;
    public double BoxOpacity { get; set; } = 0.82;
    public int IconSize { get; set; } = 40;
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

    public bool IsTidyPaused(DateTime now) => TidyPausedUntil is { } until && until > now;

    public AppSettings Clone()
    {
        var c = (AppSettings)MemberwiseClone();
        c.WatchFolders = new List<string>(WatchFolders);
        c.WhitelistExtensions = new List<string>(WhitelistExtensions);
        c.WhitelistNames = new List<string>(WhitelistNames);
        c.PinnedPaths = new List<string>(PinnedPaths);
        return c;
    }
}
