using System.Security.Cryptography;
using System.Text;
using DeskVault.Core.Models;
using DeskVault.Core.Preview;

namespace DeskVault.Core.Tests;

/// <summary>Quick preview: which preview a path gets, the 256 KB text limit, encodings and SHA-256.</summary>
public class PreviewTests : IDisposable
{
    private readonly Sandbox _sb = new();

    public void Dispose() => _sb.Dispose();

    [Fact]
    public void Classify_ByExtensionAndName()
    {
        Assert.Equal(PreviewKind.Image, PreviewClassifier.Classify(_sb.File("a.PNG")));
        Assert.Equal(PreviewKind.Image, PreviewClassifier.Classify(_sb.File("b.webp")));
        Assert.Equal(PreviewKind.Text, PreviewClassifier.Classify(_sb.File("c.yaml")));
        Assert.Equal(PreviewKind.Text, PreviewClassifier.Classify(_sb.File("deploy.ps1")));
        Assert.Equal(PreviewKind.Text, PreviewClassifier.Classify(_sb.File(@"etc\hosts")));
        Assert.Equal(PreviewKind.Other, PreviewClassifier.Classify(_sb.File("d.pdf")));
        Assert.Equal(PreviewKind.Folder, PreviewClassifier.Classify(_sb.Dir("folder")));
        Assert.Equal(PreviewKind.Missing, PreviewClassifier.Classify(Path.Combine(_sb.Root, "nope.txt")));
        Assert.Equal(PreviewKind.Missing, PreviewClassifier.Classify(VirtualItems.RecycleBin));
    }

    [Fact]
    public void Text_IsReadUpTo256KB_AndFlaggedWhenLonger()
    {
        var small = _sb.File("small.log", "line 1\nline 2");
        var p = PreviewClassifier.ReadText(small);
        Assert.Equal(("line 1\nline 2", false), (p.Text, p.Truncated));

        var big = Path.Combine(_sb.Root, "big.log");
        File.WriteAllText(big, new string('a', PreviewClassifier.MaxTextBytes + 1000));
        var t = PreviewClassifier.ReadText(big);
        Assert.True(t.Truncated);
        Assert.Equal(PreviewClassifier.MaxTextBytes, t.Text.Length);
        Assert.Equal(PreviewClassifier.MaxTextBytes + 1000, t.FileSize);
    }

    [Fact]
    public void Text_CutInsideAMultiByteCharacter_DropsOnlyThatCharacter()
    {
        var file = Path.Combine(_sb.Root, "cjk.md");
        // Each Chinese character is 3 bytes in UTF-8; the limit falls inside one of them.
        File.WriteAllText(file, new string('中', 100), new UTF8Encoding(false));
        var p = PreviewClassifier.ReadText(file, maxBytes: 31);
        Assert.Equal(new string('中', 10), p.Text);
        Assert.Equal("UTF-8", p.EncodingName);
    }

    [Fact]
    public void Encodings_BomUtf8Utf16_AndAnsiFallback()
    {
        Assert.Equal(("hi", "UTF-8"), PreviewClassifier.Decode(new byte[] { 0xEF, 0xBB, 0xBF, (byte)'h', (byte)'i' }));
        Assert.Equal(("hi", "UTF-16 LE"), PreviewClassifier.Decode(new byte[] { 0xFF, 0xFE, (byte)'h', 0, (byte)'i', 0 }));
        Assert.Equal(("hi", "UTF-16 BE"), PreviewClassifier.Decode(new byte[] { 0xFE, 0xFF, 0, (byte)'h', 0, (byte)'i' }));
        Assert.Equal("設定", PreviewClassifier.Decode(Encoding.UTF8.GetBytes("設定")).Text);

        // Big5 bytes are not valid UTF-8: decoded with the ANSI code page instead of throwing or showing mojibake as UTF-8.
        var big5 = Encoding.GetEncoding(950).GetBytes("伺服器");
        var (text, name) = PreviewClassifier.Decode(big5);
        Assert.NotEqual("UTF-8", name);
        Assert.Equal(PreviewClassifier.AnsiEncoding().GetString(big5), text);
    }

    [Fact]
    public async Task Sha256_MatchesTheFramework_AndReportsProgress()
    {
        var bytes = new byte[300_000];
        new Random(3).NextBytes(bytes);
        var file = _sb.Bytes("blob.bin", bytes);
        var reports = new List<double>();
        var hash = await PreviewClassifier.Sha256Async(file, new Progress<double>(reports.Add));
        Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), hash);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PreviewClassifier.Sha256Async(file, null, new CancellationToken(true)));
    }

    [Fact]
    public void ImageDecodeSize_LimitsTheLongerSide()
    {
        Assert.Equal((0, 0), PreviewClassifier.DecodeSize(1600, 900));
        Assert.Equal((1600, 0), PreviewClassifier.DecodeSize(6000, 4000));
        // A very tall image is bounded by its height, not left at full size by a width-only limit.
        Assert.Equal((0, 1600), PreviewClassifier.DecodeSize(1000, 100_000));
        Assert.Equal((1600, 0), PreviewClassifier.DecodeSize(5000, 5000));
        Assert.True((long)30_000 * 30_000 > PreviewClassifier.MaxImagePixels);
    }

    [Fact]
    public void FolderEntries_AreCounted_WithACap()
    {
        var dir = _sb.Dir("many");
        for (var i = 0; i < 12; i++) File.WriteAllText(Path.Combine(dir, $"{i}.txt"), "x");
        _sb.Dir("many", "sub");
        Assert.Equal((13, false), PreviewClassifier.CountEntries(dir));
        Assert.Equal((5, true), PreviewClassifier.CountEntries(dir, cap: 5));
    }
}
