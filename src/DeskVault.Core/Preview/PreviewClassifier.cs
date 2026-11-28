using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DeskVault.Core.Models;

namespace DeskVault.Core.Preview;

public enum PreviewKind { Image = 0, Text = 1, Folder = 2, Other = 3, Missing = 4 }

/// <summary>The first part of a text file, decoded.</summary>
public sealed record TextPreview(string Text, bool Truncated, long FileSize, string EncodingName);

/// <summary>Space-bar quick preview: what kind of preview a path gets, and the light-weight readers behind it.</summary>
public static class PreviewClassifier
{
    /// <summary>Text files are read up to this many bytes (the rest is never loaded).</summary>
    public const int MaxTextBytes = 256 * 1024;

    /// <summary>Images are decoded with their longer side at most this long (keeps huge photos from exhausting memory).</summary>
    public const int MaxImageDecodeWidth = 1600;

    /// <summary>Images claiming more pixels than this are not decoded at all (decompression bombs).</summary>
    public const long MaxImagePixels = 400_000_000;

    /// <summary>
    /// Decode size for an image of <paramref name="width"/> × <paramref name="height"/>: (0, 0) keeps the original size;
    /// otherwise exactly one side is set (the longer one, capped), and the decoder keeps the aspect ratio.
    /// </summary>
    public static (int Width, int Height) DecodeSize(int width, int height)
    {
        if (width <= MaxImageDecodeWidth && height <= MaxImageDecodeWidth) return (0, 0);
        return width >= height ? (MaxImageDecodeWidth, 0) : (0, MaxImageDecodeWidth);
    }

    public static readonly IReadOnlySet<string> ImageExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".webp", ".gif", ".bmp", ".ico",
    };

    public static readonly IReadOnlySet<string> TextExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".json", ".xml", ".yaml", ".yml", ".ini", ".cfg", ".conf", ".log", ".bat", ".cmd", ".ps1", ".sh",
        ".cs", ".py", ".js", ".ts", ".sql", ".csv",
    };

    /// <summary>Extension-less text files that are worth previewing.</summary>
    public static readonly IReadOnlySet<string> TextFileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "hosts" };

    static PreviewClassifier()
    {
        // ANSI code pages (Big5, GBK, Shift-JIS…) for text files without a BOM that are not UTF-8.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    public static PreviewKind Classify(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || VirtualItems.IsVirtual(path)) return PreviewKind.Missing;
        if (Directory.Exists(path)) return PreviewKind.Folder;
        if (!File.Exists(path)) return PreviewKind.Missing;
        var ext = Path.GetExtension(path);
        if (ImageExtensions.Contains(ext)) return PreviewKind.Image;
        if (TextExtensions.Contains(ext) || TextFileNames.Contains(Path.GetFileName(path))) return PreviewKind.Text;
        return PreviewKind.Other;
    }

    /// <summary>Reads at most <paramref name="maxBytes"/> and decodes them (BOM, then strict UTF-8, then the system ANSI code page).</summary>
    public static TextPreview ReadText(string path, int maxBytes = MaxTextBytes)
    {
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var size = fs.Length;
        var buffer = new byte[(int)Math.Min(size, maxBytes)];
        var read = fs.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
        var truncated = size > maxBytes;
        var (text, encoding) = Decode(buffer.AsSpan(0, read), truncated);
        return new TextPreview(text, truncated, size, encoding);
    }

    /// <param name="cutOff">The bytes end in the middle of the file (a last, incomplete character is dropped).</param>
    public static (string Text, string EncodingName) Decode(ReadOnlySpan<byte> bytes, bool cutOff = false)
    {
        if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            return (Encoding.UTF8.GetString(bytes[3..]), "UTF-8");
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return (Encoding.Unicode.GetString(EvenLength(bytes[2..])), "UTF-16 LE");
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return (Encoding.BigEndianUnicode.GetString(EvenLength(bytes[2..])), "UTF-16 BE");
        var strict = new UTF8Encoding(false, throwOnInvalidBytes: true);
        var utf8 = cutOff ? TrimIncompleteUtf8(bytes) : bytes;
        try
        {
            return (strict.GetString(utf8), "UTF-8");
        }
        catch (DecoderFallbackException)
        {
            var ansi = AnsiEncoding();
            return (ansi.GetString(bytes), ansi.WebName.ToUpperInvariant());
        }
    }

    private static ReadOnlySpan<byte> EvenLength(ReadOnlySpan<byte> b) => b.Length % 2 == 0 ? b : b[..^1];

    /// <summary>Drops a multi-byte UTF-8 sequence cut off by the read limit.</summary>
    private static ReadOnlySpan<byte> TrimIncompleteUtf8(ReadOnlySpan<byte> b)
    {
        for (var back = 1; back <= Math.Min(3, b.Length); back++)
        {
            var c = b[^back];
            if ((c & 0xC0) == 0x80) continue; // continuation byte
            var needed = (c & 0xE0) == 0xC0 ? 2 : (c & 0xF0) == 0xE0 ? 3 : (c & 0xF8) == 0xF0 ? 4 : 1;
            return needed > back ? b[..^back] : b;
        }
        return b;
    }

    public static Encoding AnsiEncoding()
    {
        try
        {
            return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.ANSICodePage);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            return Encoding.Latin1;
        }
    }

    /// <summary>Number of entries directly in a folder (stops counting at <paramref name="cap"/>).</summary>
    public static (int Count, bool Capped) CountEntries(string folder, int cap = 100_000)
    {
        var n = 0;
        try
        {
            foreach (var _ in Directory.EnumerateFileSystemEntries(folder, "*", new EnumerationOptions { IgnoreInaccessible = true }))
                if (++n >= cap) return (n, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (n, false);
        }
        return (n, false);
    }

    /// <summary>Streams the file through SHA-256 (progress 0..1; cancellable).</summary>
    public static async Task<string> Sha256Async(string path, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        await using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, useAsync: true);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[1 << 16];
        long done = 0;
        var length = Math.Max(1, fs.Length);
        int read;
        while ((read = await fs.ReadAsync(buffer, cancel).ConfigureAwait(false)) > 0)
        {
            sha.AppendData(buffer, 0, read);
            done += read;
            progress?.Report((double)done / length);
        }
        return Convert.ToHexString(sha.GetHashAndReset());
    }
}
