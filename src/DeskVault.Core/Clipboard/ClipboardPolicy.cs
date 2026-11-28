using System.Security.Cryptography;
using System.Text;
using DeskVault.Core.Models;
using DeskVault.Core.Search;

namespace DeskVault.Core.Clipboard;

/// <summary>Why a clipboard change was not recorded.</summary>
public enum ClipSkipReason { None = 0, PrivateFormat = 1, ExcludedFromHistory = 2, Empty = 3, TooLarge = 4, Paused = 5 }

/// <summary>
/// Clipboard history rules. Privacy first: content that password managers and other apps mark as private is never
/// read or stored (the check runs on the list of format names before any data is touched).
/// </summary>
public static class ClipboardPolicy
{
    /// <summary>Set by password managers (KeePass, KeePassXC, 1Password, Bitwarden…) for secrets.</summary>
    public const string ExcludeFormat = "ExcludeClipboardContentFromMonitorProcessing";
    /// <summary>Windows clipboard history opt-out: a DWORD 0 means "never keep this in a history".</summary>
    public const string CanIncludeInHistoryFormat = "CanIncludeInClipboardHistory";
    /// <summary>Windows cloud clipboard opt-out: a DWORD 0 means the content is private to this moment.</summary>
    public const string CanUploadFormat = "CanUploadToCloudClipboard";
    /// <summary>Older convention used by password managers and clipboard tools ("do not record this").</summary>
    public const string ViewerIgnoreFormat = "Clipboard Viewer Ignore";

    /// <summary>Names of the DWORD formats whose value must be read to decide.</summary>
    public static readonly IReadOnlyList<string> FlagFormats = new[] { CanIncludeInHistoryFormat, CanUploadFormat };

    public const int MaxTextLength = 200_000;
    public const int MinMaxItems = 5;
    public const int MaxMaxItems = 500;

    /// <param name="formatNames">Registered names of every format on the clipboard.</param>
    /// <param name="readFlag">Reads a DWORD format; null when it cannot be read (treated as private).</param>
    public static ClipSkipReason Check(IEnumerable<string> formatNames, Func<string, uint?> readFlag)
    {
        var names = new HashSet<string>(formatNames.Where(n => !string.IsNullOrEmpty(n)), StringComparer.OrdinalIgnoreCase);
        if (names.Contains(ExcludeFormat) || names.Contains(ViewerIgnoreFormat)) return ClipSkipReason.PrivateFormat;
        foreach (var flag in FlagFormats)
        {
            if (!names.Contains(flag)) continue;
            var value = readFlag(flag);
            if (value is null or 0) return ClipSkipReason.ExcludedFromHistory;
        }
        return ClipSkipReason.None;
    }

    /// <summary>Text worth recording: not blank and not huge.</summary>
    public static ClipSkipReason CheckText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return ClipSkipReason.Empty;
        return text.Length > MaxTextLength ? ClipSkipReason.TooLarge : ClipSkipReason.None;
    }

    public static int ClampMaxItems(int value) => Math.Clamp(value, MinMaxItems, MaxMaxItems);

    public static string HashText(string text) => "t:" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public static string HashImage(ReadOnlySpan<byte> pixels, int width, int height)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData(BitConverter.GetBytes(width));
        sha.AppendData(BitConverter.GetBytes(height));
        sha.AppendData(pixels);
        return "i:" + Convert.ToHexString(sha.GetHashAndReset());
    }

    /// <summary>The PNG file name for an image hash ("i:ABCD…" → "ABCD….png").</summary>
    public static string ImageFileName(string hash)
    {
        var hex = new string((hash.StartsWith("i:", StringComparison.Ordinal) ? hash[2..] : hash).Where(char.IsAsciiHexDigit).ToArray());
        return (hex.Length > 40 ? hex[..40] : hex) + ".png";
    }

    /// <summary>One line for the history list: whitespace collapsed, shortened with an ellipsis.</summary>
    public static string Preview(string? text, int max = 160)
    {
        if (string.IsNullOrEmpty(text)) return "";
        var sb = new StringBuilder(Math.Min(text.Length, max + 1));
        var space = false;
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c))
            {
                space = sb.Length > 0;
                continue;
            }
            if (space) sb.Append(' ');
            space = false;
            sb.Append(c);
            if (sb.Length > max) break;
        }
        return sb.Length > max ? sb.ToString(0, max).TrimEnd() + "…" : sb.ToString();
    }

    /// <summary>Search filter: case-insensitive substring, or pinyin initials / spelling of the beginning of the text.</summary>
    public static bool Matches(ClipEntry entry, string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        if (entry.Kind != ClipKind.Text || string.IsNullOrEmpty(entry.Text)) return false;
        var q = query.Trim();
        if (entry.Text.Contains(q, StringComparison.CurrentCultureIgnoreCase)) return true;
        var head = entry.Text.Length > 200 ? entry.Text[..200] : entry.Text;
        return PinyinHelper.ContainsChinese(head) && (PinyinHelper.MatchesInitials(head, q.Replace(" ", "")) || PinyinHelper.MatchesFull(head, q));
    }
}
