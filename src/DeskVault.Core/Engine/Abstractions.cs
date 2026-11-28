using DeskVault.Core.Models;

namespace DeskVault.Core.Engine;

/// <summary>Sends entries to the OS recycle bin. Implemented with SHFileOperation in DeskVault.Win32.</summary>
public interface IRecycleBin
{
    bool SendToRecycleBin(string path, out string? error);

    /// <summary>Best-effort restore of an entry that was recycled from <paramref name="originalPath"/>.</summary>
    bool TryRestore(string originalPath);
}

public interface IFileLockChecker
{
    /// <summary>True when the file is currently opened for writing by another process.</summary>
    bool IsLocked(string path);
}

/// <summary>Lets the tidy engine keep shelf references in sync with moved files.</summary>
public interface IShelfLinker
{
    bool AddReference(long boxId, string path);
    bool RemoveReference(long boxId, string path);
    void Relink(string oldPath, string newPath);

    /// <summary>
    /// Runs several reference changes (and, when the same store keeps the history, the history batch) as one
    /// transaction. The default simply runs them.
    /// </summary>
    void RunInTransaction(Action body) => body();
}

public interface IHistoryStore
{
    void SaveBatch(HistoryBatch batch);
    HistoryBatch? GetBatch(long batchId);
    HistoryEntry? GetEntry(long entryId);
    void UpdateEntry(HistoryEntry entry);
    void SetBatchUndone(long batchId, bool undone);
}

/// <summary>Managed lock probe: tries to open the file with FileShare.None.</summary>
public sealed class ManagedFileLockChecker : IFileLockChecker
{
    public bool IsLocked(string path)
    {
        if (!File.Exists(path)) return false;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
