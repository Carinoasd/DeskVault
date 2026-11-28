using DeskVault.Core.Infrastructure;

namespace DeskVault.Core.Models;

public sealed class ShelfBox
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public BoxMode Mode { get; set; } = BoxMode.Virtual;
    public string? PortalPath { get; set; }
    public double X { get; set; } = 40;
    public double Y { get; set; } = 40;
    public double Width { get; set; } = 360;
    public double Height { get; set; } = 420;
    public bool IsCollapsed { get; set; }
    public bool AutoCollapse { get; set; }
    public bool IsLocked { get; set; }
    public bool IsVisible { get; set; } = true;
    public long ActiveTabId { get; set; }
    public int SortOrder { get; set; }
    public BoxViewMode ViewMode { get; set; } = BoxViewMode.Grid;

    public PixelRect Bounds
    {
        get => new(X, Y, Width, Height);
        set { X = value.X; Y = value.Y; Width = value.Width; Height = value.Height; }
    }
}

public sealed class ShelfTab
{
    public long Id { get; set; }
    public long BoxId { get; set; }
    public string Name { get; set; } = "";
    public int SortOrder { get; set; }

    /// <summary>Entries that arrived on their own (desktop intake) since the tab was last looked at.</summary>
    public int UnreadCount { get; set; }
}

public sealed class ShelfItem
{
    public long Id { get; set; }
    public long TabId { get; set; }
    public string Path { get; set; } = "";
    public string? Alias { get; set; }
    public bool RunAsAdmin { get; set; }
    public string? CustomOpener { get; set; }
    public bool CustomOpenerAsAdmin { get; set; }
    public int SortOrder { get; set; }
    public DateTime AddedAt { get; set; } = DateTime.Now;
    public ItemColor Color { get; set; }

    public ShelfItemKind Kind => VirtualItems.KindOf(Path);

    /// <summary>Any <c>virtual://</c> reference (also unknown ones from a newer version): never treated as a file.</summary>
    public bool IsVirtual => VirtualItems.IsVirtual(Path);

    public string DisplayName => !string.IsNullOrWhiteSpace(Alias) ? Alias! : DisplayNameFor(Path);

    public static string DisplayNameFor(string path)
    {
        if (VirtualItems.IsVirtual(path)) return VirtualItems.DisplayName(path);
        var trimmed = path.TrimEnd('\\', '/');
        var name = System.IO.Path.GetFileName(trimmed);
        if (string.IsNullOrEmpty(name)) return trimmed;
        var ext = System.IO.Path.GetExtension(name).ToLowerInvariant();
        return ext is ".lnk" or ".url" ? System.IO.Path.GetFileNameWithoutExtension(name) : name;
    }
}

/// <summary>
/// Built-in shell items stored as <c>virtual://</c> references. The scheme can never be a file-system path, so they
/// are never opened, moved, recycled or archived as files.
/// </summary>
public static class VirtualItems
{
    public const string Scheme = "virtual://";
    public const string RecycleBin = "virtual://recycle-bin";
    public const string ThisPc = "virtual://this-pc";

    public static bool IsVirtual(string? path) => path != null && path.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase);

    public static ShelfItemKind KindOf(string? path)
    {
        if (string.Equals(path, RecycleBin, StringComparison.OrdinalIgnoreCase)) return ShelfItemKind.RecycleBin;
        if (string.Equals(path, ThisPc, StringComparison.OrdinalIgnoreCase)) return ShelfItemKind.ThisPc;
        return ShelfItemKind.Path;
    }

    public static string PathOf(ShelfItemKind kind) => kind switch
    {
        ShelfItemKind.RecycleBin => RecycleBin,
        ShelfItemKind.ThisPc => ThisPc,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public static string DisplayName(string path) => KindOf(path) switch
    {
        ShelfItemKind.RecycleBin => CoreText.Get("Virtual.RecycleBin"),
        ShelfItemKind.ThisPc => CoreText.Get("Virtual.ThisPc"),
        _ => path,
    };
}
