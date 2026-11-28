namespace DeskVault.Core.Models;

/// <summary>One clipboard history entry (text, or an image stored as a PNG in the clip cache).</summary>
public sealed class ClipEntry
{
    public long Id { get; set; }
    public ClipKind Kind { get; set; }
    public string? Text { get; set; }
    /// <summary>File name inside the clip cache folder (images only).</summary>
    public string? ImageFile { get; set; }
    public int ImageWidth { get; set; }
    public int ImageHeight { get; set; }
    /// <summary>SHA-256 of the content, used to merge repeats.</summary>
    public string Hash { get; set; } = "";
    public bool IsPinned { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime LastUsedAt { get; set; } = DateTime.Now;
}
