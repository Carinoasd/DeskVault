namespace DeskVault.Core.Models;

public sealed class LayoutSnapshot
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string MonitorSignature { get; set; } = "";
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public List<WindowPlacement> Placements { get; set; } = new();
}

public sealed class WindowPlacement
{
    /// <summary>"box" or "note".</summary>
    public string Kind { get; set; } = "box";
    public long Id { get; set; }
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public bool IsCollapsed { get; set; }
}

public sealed record MonitorDescriptor(string DeviceName, PixelRect Bounds, PixelRect WorkArea, bool IsPrimary, double DpiScale);
