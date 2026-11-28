namespace DeskVault.Core.Models;

/// <summary>A named working setup ("Network check", "Dev mode") that opens programs, folders and sites in one go.</summary>
public sealed class WorkspaceProfile
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Colour tag as #RRGGBB.</summary>
    public string Color { get; set; } = "#005FB8";
    public int SortOrder { get; set; }
    public List<WorkspaceEntry> Entries { get; set; } = new();
}

public sealed class WorkspaceEntry
{
    public long Id { get; set; }
    public long ProfileId { get; set; }
    public WorkspaceEntryKind Kind { get; set; }
    /// <summary>Program or folder path, or an http(s) URL.</summary>
    public string Target { get; set; } = "";
    public string? Arguments { get; set; }
    public bool RunAsAdmin { get; set; }
    /// <summary>When the program already has a window, bring that window back instead of starting another copy.</summary>
    public bool FocusExisting { get; set; } = true;
    /// <summary>Window position to restore (physical pixels); null leaves the program where it opens.</summary>
    public PixelRect? Bounds { get; set; }
    /// <summary>Device name of the monitor the bounds were captured on.</summary>
    public string? Monitor { get; set; }
    public int SortOrder { get; set; }
}
