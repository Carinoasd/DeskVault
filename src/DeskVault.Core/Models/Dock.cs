namespace DeskVault.Core.Models;

/// <summary>Screen edge the floating dock sits on.</summary>
public enum DockEdge { Bottom = 0, Left = 1, Right = 2 }

/// <summary>Look of the dock capsule.</summary>
public enum DockStyle
{
    /// <summary>Translucent glass that follows the light / dark theme.</summary>
    Glass = 0,
    /// <summary>Deep dark-blue glass with a soft glow, whatever the theme.</summary>
    DeepDark = 1,
    /// <summary>Nearly opaque flat capsule with a quiet border.</summary>
    Flat = 2,
}

/// <summary>When the dock is on screen.</summary>
public enum DockVisibility
{
    /// <summary>Shown until a window covers its area, then tucked away; the screen edge brings it back.</summary>
    SmartHide = 0,
    /// <summary>Tucked away until the pointer reaches the screen edge.</summary>
    AutoHide = 1,
    /// <summary>Always floating on top.</summary>
    AlwaysShow = 2,
}

/// <summary>Which monitor shows the dock.</summary>
public enum DockMonitorMode { Primary = 0, FollowMouse = 1 }

/// <summary>What a stored dock entry is.</summary>
public enum DockItemKind
{
    /// <summary>A pinned program, shortcut, document or folder (opened on click).</summary>
    App = 0,
    /// <summary>A folder stack on the right side (its newest entries pop up).</summary>
    FolderStack = 1,
    /// <summary>A stack showing one shelf tab.</summary>
    TabStack = 2,
}

/// <summary>A pinned dock entry or a stack (table dock_items, schema v5).</summary>
public sealed class DockItem
{
    public long Id { get; set; }
    public DockItemKind Kind { get; set; }
    /// <summary>Program / shortcut / folder path (App and FolderStack); empty for a tab stack.</summary>
    public string Path { get; set; } = "";
    /// <summary>The shelf tab of a <see cref="DockItemKind.TabStack"/>.</summary>
    public long TabId { get; set; }
    public string? Alias { get; set; }
    public bool RunAsAdmin { get; set; }
    public int SortOrder { get; set; }
    public DateTime AddedAt { get; set; } = DateTime.Now;

    public bool IsStack => Kind is DockItemKind.FolderStack or DockItemKind.TabStack;
}

/// <summary>How a stack opens: an arc for a few entries and a grid for many (Auto), always an arc, or always a grid.</summary>
public enum DockStackStyle { Auto = 0, Fan = 1, Grid = 2 }

/// <summary>What minimising a window from the dock looks like.</summary>
public enum DockMinimizeEffect { Genie = 0, Scale = 1, None = 2 }

/// <summary>When the top status bar is on screen (it always steps aside for full-screen quiet).</summary>
public enum TopBarVisibility
{
    /// <summary>Always there; the space is reserved so maximised windows stay below it.</summary>
    AlwaysShow = 0,
    /// <summary>Tucked away until the pointer rests on the top edge.</summary>
    AutoHide = 1,
    /// <summary>Tucked away while a window is maximised on its monitor.</summary>
    HideWhenMaximized = 2,
}
