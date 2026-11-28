using System.IO.Compression;
using DeskVault.Core.Infrastructure;

namespace DeskVault.Core.DropShelf;

public sealed record ShelfEntry(string Path, bool IsDirectory, long Size, DateTime AddedAt)
{
    public string Name => System.IO.Path.GetFileName(Path.TrimEnd('\\', '/'));
}

/// <summary>Reference-only queue of files collected on the drop shelf (originals are never touched).</summary>
public sealed class DropShelfQueue
{
    private readonly List<ShelfEntry> _items = new();
    private readonly object _gate = new();

    public event EventHandler? Changed;

    public IReadOnlyList<ShelfEntry> Items
    {
        get { lock (_gate) return _items.ToList(); }
    }

    public int Count
    {
        get { lock (_gate) return _items.Count; }
    }

    public long TotalSize
    {
        get { lock (_gate) return _items.Sum(i => i.Size); }
    }

    public IReadOnlyList<string> Paths
    {
        get { lock (_gate) return _items.Select(i => i.Path).ToList(); }
    }

    /// <summary>Adds existing paths that are not yet queued; returns how many were added.</summary>
    public int Add(IEnumerable<string> paths)
    {
        var added = 0;
        lock (_gate)
        {
            foreach (var raw in paths)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var path = raw.TrimEnd('\\', '/');
                if (_items.Any(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase))) continue;
                if (File.Exists(path))
                {
                    _items.Add(new ShelfEntry(path, false, SafeLength(path), DateTime.Now));
                    added++;
                }
                else if (Directory.Exists(path))
                {
                    _items.Add(new ShelfEntry(path, true, DirectorySize(path), DateTime.Now));
                    added++;
                }
            }
        }
        if (added > 0) Changed?.Invoke(this, EventArgs.Empty);
        return added;
    }

    public bool Remove(string path)
    {
        bool removed;
        lock (_gate) removed = _items.RemoveAll(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase)) > 0;
        if (removed) Changed?.Invoke(this, EventArgs.Empty);
        return removed;
    }

    public void Clear()
    {
        lock (_gate) _items.Clear();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Drops entries whose files disappeared.</summary>
    public int Prune()
    {
        int removed;
        lock (_gate) removed = _items.RemoveAll(i => !File.Exists(i.Path) && !Directory.Exists(i.Path));
        if (removed > 0) Changed?.Invoke(this, EventArgs.Empty);
        return removed;
    }

    private static long SafeLength(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return 0; }
    }

    public static long DirectorySize(string path, int maxFiles = 20000)
    {
        long total = 0;
        var n = 0;
        try
        {
            var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            foreach (var f in new DirectoryInfo(path).EnumerateFiles("*", opts))
            {
                total += f.Length;
                if (++n >= maxFiles) break;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return total;
    }
}

/// <summary>Packs queued entries into a temporary .zip for one-shot sending.</summary>
public static class ZipPackager
{
    public static string CreateZip(IEnumerable<string> paths, string? outputDirectory = null, string? fileName = null)
    {
        var dir = outputDirectory ?? DataPaths.DropShelfTempDir;
        Directory.CreateDirectory(dir);
        var name = fileName ?? $"DeskVault_{DateTime.Now:yyyyMMdd_HHmmss}.zip";
        var zipPath = Engine.PathConflictResolver.GetUniquePath(Path.Combine(dir, name));
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            foreach (var raw in paths)
            {
                var path = raw.TrimEnd('\\', '/');
                if (File.Exists(path))
                {
                    archive.CreateEntryFromFile(path, UniqueEntry(Path.GetFileName(path), used), CompressionLevel.Optimal);
                }
                else if (Directory.Exists(path))
                {
                    var rootName = UniqueEntry(Path.GetFileName(path), used);
                    var opts = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
                    var any = false;
                    foreach (var file in Directory.EnumerateFiles(path, "*", opts))
                    {
                        var rel = Path.GetRelativePath(path, file).Replace('\\', '/');
                        archive.CreateEntryFromFile(file, rootName + "/" + rel, CompressionLevel.Optimal);
                        any = true;
                    }
                    if (!any) archive.CreateEntry(rootName + "/");
                }
            }
        }
        return zipPath;
    }

    private static string UniqueEntry(string name, ISet<string> used)
    {
        if (used.Add(name)) return name;
        var ext = Path.GetExtension(name);
        var stem = string.IsNullOrEmpty(ext) ? name : name[..^ext.Length];
        for (var i = 2; ; i++)
        {
            var candidate = $"{stem} ({i}){ext}";
            if (used.Add(candidate)) return candidate;
        }
    }
}
