using System.Security.Cryptography;
using DeskVault.Core.Models;

namespace DeskVault.Core.Cleaners;

public sealed class DuplicateFile
{
    public string Path { get; init; } = "";
    public long Size { get; init; }
    public DateTime Modified { get; init; }
    public bool IsSuggestedKeep { get; set; }
    /// <summary>Selected for removal (to the recycle bin).</summary>
    public bool IsSelected { get; set; }
}

public sealed class DuplicateGroup
{
    public long Size { get; init; }
    public string Hash { get; init; } = "";
    public List<DuplicateFile> Files { get; init; } = new();
    public long ReclaimableBytes => Files.Count(f => f.IsSelected) * Size;
}

public sealed record ScanProgress(string Stage, int Processed, int Total);

/// <summary>
/// Three-stage duplicate detection: (1) group by size, (2) SHA-256 of first+last 4 KB,
/// (3) full streamed SHA-256 for the survivors.
/// </summary>
public static class DuplicateScanner
{
    public const int PartialChunk = 4096;

    public static IEnumerable<string> EnumerateFiles(IEnumerable<string> roots, bool recursive)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = recursive,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.System | FileAttributes.ReparsePoint | FileAttributes.Hidden,
            ReturnSpecialDirectories = false,
        };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(root, "*", options); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            foreach (var f in files)
                if (seen.Add(f)) yield return f;
        }
    }

    public static Task<List<DuplicateGroup>> ScanAsync(IEnumerable<string> roots, bool recursive = true,
        DuplicateKeepStrategy keep = DuplicateKeepStrategy.Newest, IProgress<ScanProgress>? progress = null, CancellationToken ct = default) =>
        Task.Run(() => Scan(roots, recursive, keep, progress, ct), ct);

    public static List<DuplicateGroup> Scan(IEnumerable<string> roots, bool recursive = true,
        DuplicateKeepStrategy keep = DuplicateKeepStrategy.Newest, IProgress<ScanProgress>? progress = null, CancellationToken ct = default)
    {
        // Stage 1: size buckets.
        var bySize = new Dictionary<long, List<FileInfo>>();
        var count = 0;
        foreach (var path in EnumerateFiles(roots, recursive))
        {
            ct.ThrowIfCancellationRequested();
            FileInfo fi;
            try { fi = new FileInfo(path); if (fi.Length == 0) continue; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            if (!bySize.TryGetValue(fi.Length, out var list)) bySize[fi.Length] = list = new List<FileInfo>();
            list.Add(fi);
            if (++count % 200 == 0) progress?.Report(new ScanProgress("size", count, 0));
        }
        var sizeCandidates = bySize.Values.Where(l => l.Count > 1).ToList();

        // Stage 2: partial hash (head + tail).
        var partialGroups = new List<List<FileInfo>>();
        var total = sizeCandidates.Sum(l => l.Count);
        var processed = 0;
        foreach (var bucket in sizeCandidates)
        {
            var byPartial = new Dictionary<string, List<FileInfo>>();
            foreach (var fi in bucket)
            {
                ct.ThrowIfCancellationRequested();
                var h = TryHash(() => PartialHash(fi.FullName));
                processed++;
                progress?.Report(new ScanProgress("partial", processed, total));
                if (h == null) continue;
                if (!byPartial.TryGetValue(h, out var l)) byPartial[h] = l = new List<FileInfo>();
                l.Add(fi);
            }
            partialGroups.AddRange(byPartial.Values.Where(l => l.Count > 1));
        }

        // Stage 3: full hash confirmation.
        var result = new List<DuplicateGroup>();
        total = partialGroups.Sum(l => l.Count);
        processed = 0;
        foreach (var group in partialGroups)
        {
            var byFull = new Dictionary<string, List<FileInfo>>();
            foreach (var fi in group)
            {
                ct.ThrowIfCancellationRequested();
                var h = TryHash(() => FullHash(fi.FullName, ct));
                processed++;
                progress?.Report(new ScanProgress("full", processed, total));
                if (h == null) continue;
                if (!byFull.TryGetValue(h, out var l)) byFull[h] = l = new List<FileInfo>();
                l.Add(fi);
            }
            foreach (var (hash, files) in byFull)
            {
                if (files.Count < 2) continue;
                var dg = new DuplicateGroup
                {
                    Size = files[0].Length,
                    Hash = hash,
                    Files = files.Select(f => new DuplicateFile { Path = f.FullName, Size = f.Length, Modified = f.LastWriteTime }).ToList(),
                };
                ApplyKeepSuggestion(dg, keep);
                result.Add(dg);
            }
        }
        return result.OrderByDescending(g => g.Size * (g.Files.Count - 1)).ToList();
    }

    public static void ApplyKeepSuggestion(DuplicateGroup group, DuplicateKeepStrategy keep)
    {
        var keeper = keep == DuplicateKeepStrategy.Newest
            ? group.Files.OrderByDescending(f => f.Modified).ThenBy(f => f.Path.Length).First()
            : group.Files.OrderBy(f => f.Path.Length).ThenByDescending(f => f.Modified).First();
        foreach (var f in group.Files)
        {
            f.IsSuggestedKeep = ReferenceEquals(f, keeper);
            f.IsSelected = !f.IsSuggestedKeep;
        }
    }

    public static string PartialHash(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, PartialChunk);
        using var sha = SHA256.Create();
        var length = stream.Length;
        var buffer = new byte[PartialChunk];
        var head = ReadFully(stream, buffer, (int)Math.Min(PartialChunk, length));
        sha.TransformBlock(buffer, 0, head, null, 0);
        if (length > PartialChunk)
        {
            var tailStart = Math.Max(PartialChunk, length - PartialChunk);
            stream.Seek(tailStart, SeekOrigin.Begin);
            var tail = ReadFully(stream, buffer, (int)(length - tailStart));
            sha.TransformBlock(buffer, 0, tail, null, 0);
        }
        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(sha.Hash!);
    }

    public static string FullHash(string path, CancellationToken ct = default)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        using var sha = SHA256.Create();
        var buffer = new byte[1 << 16];
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            sha.TransformBlock(buffer, 0, read, null, 0);
        }
        sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(sha.Hash!);
    }

    private static int ReadFully(Stream stream, byte[] buffer, int count)
    {
        var total = 0;
        while (total < count)
        {
            var n = stream.Read(buffer, total, count - total);
            if (n == 0) break;
            total += n;
        }
        return total;
    }

    private static string? TryHash(Func<string> hash)
    {
        try { return hash(); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }
}
