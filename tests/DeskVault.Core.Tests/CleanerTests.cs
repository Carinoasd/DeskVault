using DeskVault.Core.Cleaners;
using DeskVault.Core.Models;

namespace DeskVault.Core.Tests;

public class CleanerTests : IDisposable
{
    private readonly Sandbox _sb = new();
    public void Dispose() => _sb.Dispose();

    private static byte[] Pattern(int size, byte seed)
    {
        var b = new byte[size];
        for (var i = 0; i < size; i++) b[i] = (byte)((i * 31 + seed) % 251);
        return b;
    }

    [Fact]
    public void Duplicates_ThreeStage_FindsOnlyTrueDuplicates()
    {
        var content = Pattern(20000, 1);
        _sb.Bytes(@"a\one.bin", content);
        _sb.Bytes(@"b\two.bin", content);
        _sb.Bytes(@"c\three.bin", content);

        // Same size, same head and tail, different middle: must be rejected by stage 3 (full hash).
        var sneaky = (byte[])content.Clone();
        sneaky[10000] ^= 0xFF;
        _sb.Bytes(@"d\sneaky.bin", sneaky);

        // Same size, different tail: rejected by stage 2.
        var tail = (byte[])content.Clone();
        tail[^1] ^= 0xFF;
        _sb.Bytes(@"d\tail.bin", tail);

        // Unique size: rejected by stage 1.
        _sb.Bytes(@"d\unique.bin", Pattern(12345, 2));

        var stages = new List<string>();
        var groups = DuplicateScanner.Scan(new[] { _sb.Root }, progress: new SyncProgress<ScanProgress>(p => stages.Add(p.Stage)));
        var g = Assert.Single(groups);
        Assert.Equal(3, g.Files.Count);
        Assert.DoesNotContain(g.Files, f => f.Path.EndsWith("sneaky.bin") || f.Path.EndsWith("tail.bin"));
        Assert.Contains("partial", stages);
        Assert.Contains("full", stages);
    }

    [Fact]
    public void Duplicates_SuggestKeepingNewest_OrShortestPath()
    {
        var content = Pattern(5000, 3);
        var oldOne = _sb.Bytes(@"short.bin", content, ageDays: 10);
        var newOne = _sb.Bytes(@"deep\deeper\newer.bin", content, ageDays: 1);
        var g = Assert.Single(DuplicateScanner.Scan(new[] { _sb.Root }, keep: DuplicateKeepStrategy.Newest));
        Assert.True(g.Files.Single(f => f.Path == newOne).IsSuggestedKeep);
        Assert.True(g.Files.Single(f => f.Path == oldOne).IsSelected);
        Assert.Equal(5000, g.ReclaimableBytes);

        DuplicateScanner.ApplyKeepSuggestion(g, DuplicateKeepStrategy.ShortestPath);
        Assert.True(g.Files.Single(f => f.Path == oldOne).IsSuggestedKeep);
        Assert.False(g.Files.Single(f => f.Path == oldOne).IsSelected);
    }

    [Fact]
    public void Duplicates_SmallFilesAndEmptyFiles()
    {
        _sb.File(@"x\a.txt", "same");
        _sb.File(@"y\b.txt", "same");
        _sb.File(@"x\empty1.txt", "");
        _sb.File(@"y\empty2.txt", "");
        var g = Assert.Single(DuplicateScanner.Scan(new[] { _sb.Root }));
        Assert.Equal(4, g.Size);
    }

    [Fact]
    public void Duplicates_HonourCancellation()
    {
        _sb.File(@"a.txt", "1");
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.Throws<OperationCanceledException>(() => DuplicateScanner.Scan(new[] { _sb.Root }, ct: cts.Token));
    }

    [Fact]
    public void LargeFileRadar_ReturnsTopNDescending()
    {
        for (var i = 1; i <= 8; i++) _sb.Bytes($@"f{i}\file{i}.iso", new byte[i * 1000]);
        var top = LargeFileScanner.Scan(new[] { _sb.Root }, top: 3);
        Assert.Equal(new long[] { 8000, 7000, 6000 }, top.Select(t => t.Size));
        Assert.Equal(".iso", top[0].Extension);
        var min = LargeFileScanner.Scan(new[] { _sb.Root }, top: 50, minBytes: 7500);
        Assert.Single(min);
    }

    [Fact]
    public void FormatSize_IsHumanReadable()
    {
        Assert.Equal("512 B", LargeFileScanner.FormatSize(512));
        Assert.Equal("1.5 KB", LargeFileScanner.FormatSize(1536));
        Assert.Equal("2 GB", LargeFileScanner.FormatSize(2L * 1024 * 1024 * 1024));
    }

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
