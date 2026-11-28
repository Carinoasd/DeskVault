using System.Collections.Concurrent;
using System.Text;

namespace DeskVault.Core.Search;

/// <summary>Pinyin keys (full spelling and initials) for Chinese names, built on the managed TinyPinyin library.</summary>
public static class PinyinHelper
{
    public sealed record PinyinKey(string Full, string Initials);

    private static readonly ConcurrentDictionary<string, PinyinKey> Cache = new();

    public static bool ContainsChinese(string text) => text.Any(TinyPinyin.PinyinHelper.IsChinese);

    public static PinyinKey GetKey(string text)
    {
        if (string.IsNullOrEmpty(text)) return new PinyinKey("", "");
        return Cache.GetOrAdd(text, Build);
    }

    private static PinyinKey Build(string text)
    {
        var full = new StringBuilder(text.Length * 3);
        var initials = new StringBuilder(text.Length);
        var wordStart = true;
        foreach (var ch in text)
        {
            if (TinyPinyin.PinyinHelper.IsChinese(ch))
            {
                var py = TinyPinyin.PinyinHelper.GetPinyin(ch).ToLowerInvariant();
                full.Append(py);
                if (py.Length > 0) initials.Append(py[0]);
                wordStart = true;
            }
            else if (char.IsLetterOrDigit(ch))
            {
                var lower = char.ToLowerInvariant(ch);
                full.Append(lower);
                if (wordStart || char.IsUpper(ch)) initials.Append(lower);
                wordStart = false;
            }
            else
            {
                wordStart = true;
            }
        }
        return new PinyinKey(full.ToString(), initials.ToString());
    }

    /// <summary>True when the query hits the pinyin initials (e.g. "yc" → 远程桌面连接).</summary>
    public static bool MatchesInitials(string text, string query) =>
        !string.IsNullOrEmpty(query) && GetKey(text).Initials.Contains(query.ToLowerInvariant(), StringComparison.Ordinal);

    public static bool MatchesFull(string text, string query) =>
        !string.IsNullOrEmpty(query) && GetKey(text).Full.Contains(query.ToLowerInvariant().Replace(" ", ""), StringComparison.Ordinal);
}
