namespace DeskVault.Core.Cleaners;

public sealed record LargeFileInfo(string Path, long Size, string Extension, DateTime Modified)
{
    public string Name => System.IO.Path.GetFileName(Path);
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";
}

/// <summary>Finds the top-N biggest files below a set of roots using a bounded min-heap.</summary>
public static class LargeFileScanner
{
    public static Task<List<LargeFileInfo>> ScanAsync(IEnumerable<string> roots, int top = 50, long minBytes = 0,
        IProgress<ScanProgress>? progress = null, CancellationToken ct = default) =>
        Task.Run(() => Scan(roots, top, minBytes, progress, ct), ct);

    public static List<LargeFileInfo> Scan(IEnumerable<string> roots, int top = 50, long minBytes = 0,
        IProgress<ScanProgress>? progress = null, CancellationToken ct = default)
    {
        if (top <= 0) return new List<LargeFileInfo>();
        var heap = new PriorityQueue<LargeFileInfo, long>();
        var count = 0;
        foreach (var path in DuplicateScanner.EnumerateFiles(roots, recursive: true))
        {
            ct.ThrowIfCancellationRequested();
            FileInfo fi;
            try { fi = new FileInfo(path); _ = fi.Length; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            if (fi.Length < minBytes) continue;
            var info = new LargeFileInfo(fi.FullName, fi.Length, fi.Extension.ToLowerInvariant(), fi.LastWriteTime);
            if (heap.Count < top) heap.Enqueue(info, info.Size);
            else if (heap.TryPeek(out _, out var smallest) && info.Size > smallest) heap.EnqueueDequeue(info, info.Size);
            if (++count % 500 == 0) progress?.Report(new ScanProgress("scan", count, 0));
        }
        var list = new List<LargeFileInfo>(heap.Count);
        while (heap.Count > 0) list.Add(heap.Dequeue());
        list.Reverse();
        return list;
    }

    public static string FormatSize(long bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes} B" : $"{value:0.##} {units[unit]}";
    }
}
