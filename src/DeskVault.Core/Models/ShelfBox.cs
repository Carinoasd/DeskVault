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

    public string DisplayName => !string.IsNullOrWhiteSpace(Alias) ? Alias! : DisplayNameFor(Path);

    public static string DisplayNameFor(string path)
    {
        var trimmed = path.TrimEnd('\\', '/');
        var name = System.IO.Path.GetFileName(trimmed);
        if (string.IsNullOrEmpty(name)) return trimmed;
        var ext = System.IO.Path.GetExtension(name).ToLowerInvariant();
        return ext is ".lnk" or ".url" ? System.IO.Path.GetFileNameWithoutExtension(name) : name;
    }
}
