namespace DeskVault.Core.Models;

public sealed class HistoryBatch
{
    public long Id { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public HistorySource Source { get; set; }
    public string Description { get; set; } = "";
    public bool IsUndone { get; set; }
    public List<HistoryEntry> Entries { get; set; } = new();

    public int DoneCount => Entries.Count(e => e.Status == HistoryEntryStatus.Done);
    public int SkippedCount => Entries.Count(e => e.Status is HistoryEntryStatus.Skipped or HistoryEntryStatus.Failed);
}

public sealed class HistoryEntry
{
    public long Id { get; set; }
    public long BatchId { get; set; }
    public HistoryOp Op { get; set; }
    public string SourcePath { get; set; } = "";
    public string? DestPath { get; set; }
    public HistoryEntryStatus Status { get; set; }
    public string? Message { get; set; }
    public string? RuleName { get; set; }
    public bool IsDirectory { get; set; }
    public long? BoxId { get; set; }
    /// <summary>Bytes of the file when the operation ran (0 for folders and entries from before 1.1).</summary>
    public long Size { get; set; }
}

/// <summary>Totals for the dashboard statistics cards.</summary>
/// <param name="ArchivedCount">Files and folders the tidy rules archived (manual or automatic, not undone).</param>
/// <param name="FreedBytes">Bytes archived off the desktop plus bytes the duplicate and large-file clean-ups recycled.</param>
public sealed record CleanupStats(long ArchivedCount, long FreedBytes);
