namespace DeskVault.Core.Models;

public enum BoxMode { Virtual = 0, FolderPortal = 1 }

public enum BoxMaterial { Frost = 0, Dark = 1, Clear = 2 }

public enum ThemeMode { Light = 0, Dark = 1, System = 2 }

public enum TidyMode { Suggest = 0, Auto = 1, Manual = 2 }

public enum Recurrence { Once = 0, Monthly = 1, Yearly = 2 }

public enum MatchMode { All = 0, Any = 1 }

public enum RuleTargetKind { Files = 0, Folders = 1, Both = 2 }

public enum ConditionField
{
    ExtensionIn = 0,
    NameContains = 1,
    NameStartsWith = 2,
    NameEndsWith = 3,
    NameRegex = 4,
    NameWildcard = 5,
    OlderThanDays = 6,
    SizeGreaterThanMB = 7,
    SizeLessThanMB = 8,
}

public enum RuleActionType { MoveTo = 0, Rename = 1, AddToBox = 2, Recycle = 3 }

public enum HistoryOp { Move = 0, Copy = 1, Rename = 2, Recycle = 3, AddToBox = 4 }

public enum HistoryEntryStatus { Done = 0, Skipped = 1, Failed = 2, Undone = 3 }

public enum HistorySource { ManualTidy = 0, AutoTidy = 1, DragDrop = 2, DuplicateCleaner = 3, LargeFileRadar = 4, Shelf = 5 }

public enum DropShelfEdge { Right = 0, Left = 1, Both = 2 }

public enum ShelfLayoutStyle { LeftTabbed = 0, TwoColumn = 1, SlimStrip = 2, Symmetric = 3, Free = 4 }

public enum CountdownSeverity { Normal = 0, Warning = 1, Critical = 2 }

public enum NoteSection { Memo = 0, Todo = 1, Countdown = 2 }

public enum DuplicateKeepStrategy { Newest = 0, ShortestPath = 1 }

/// <summary>Grid of large icons (default) or a compact one-line list.</summary>
public enum BoxViewMode { Grid = 0, List = 1 }

/// <summary>A stored path, or one of the built-in shell items (never a real path).</summary>
public enum ShelfItemKind { Path = 0, RecycleBin = 1, ThisPc = 2 }

/// <summary>Colour tag of a shelf item (a small dot on the tile; the in-box filter can show one colour only).</summary>
public enum ItemColor { None = 0, Red = 1, Orange = 2, Green = 3, Blue = 4, Purple = 5, Gray = 6 }

/// <summary>The strip along the top of a note (None: no strip).</summary>
public enum NoteColor { None = 0, Yellow = 1, Red = 2, Green = 3, Blue = 4, Purple = 5 }

/// <summary>Why DeskVault is keeping quiet (no edge strip, no wallpaper double click, no pop-up notifications).</summary>
public enum QuietReason { None = 0, Manual = 1, FullScreen = 2, Presentation = 3 }

/// <summary>Where new desktop entries go: by smart category, or always into the inbox tab.</summary>
public enum IntakeStrategy { Smart = 0, Inbox = 1 }

public enum WorkspaceEntryKind { Program = 0, Folder = 1, Url = 2 }

public enum ClipKind { Text = 0, Image = 1 }
