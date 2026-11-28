using DeskVault.Core.Infrastructure;

namespace DeskVault.Core.Rules;

public sealed record CategorizedEntry(string Path, string CategoryKey, bool IsTool, bool IsDirectory);

/// <summary>Keyword-based "one-click smart categorisation" for desktop entries.</summary>
public static class AutoCategorizer
{
    public const string Remote = "Cat.Remote";
    public const string Hardware = "Cat.Hardware";
    public const string Dev = "Cat.Dev";
    public const string Daily = "Cat.Daily";
    public const string Inbox = "Cat.Inbox";
    public const string Common = "Cat.Common";

    /// <summary>Category display order.</summary>
    public static readonly IReadOnlyList<string> CategoryOrder = new[] { Common, Remote, Hardware, Dev, Daily, Inbox };

    public static readonly IReadOnlyDictionary<string, string[]> Keywords = new Dictionary<string, string[]>
    {
        [Remote] = new[]
        {
            "putty", "vnc", "winscp", "rdp", "mstsc", "winbox", "proxifier", "v2ray", "clash", "todesk", "hosts", "zabbix",
            "tftpd", "best trace", "besttrace", "wireguard", "wireshark", "navicat", "sqlyog", "workbench", "xshell", "xftp",
            "mobaxterm", "securecrt", "anydesk", "teamviewer", "sunlogin", "向日葵", "远程", "遠端", "遠程", "openvpn", "filezilla",
        },
        [Hardware] = new[]
        {
            "ch341", "xgpro", "neoprogrammer", "rufus", "ultraiso", "etcher", "diskgenius", "chipgenius", "crystaldisk", "aida64",
            "dism", "flashtool", "winhex", "mcp2221", "niimbot", "as ssd", "asssd", "hfs", "cpu-z", "cpuz", "gpu-z", "gpuz",
            "hwinfo", "memtest", "ventoy", "hdtune", "everything",
        },
        [Dev] = new[]
        {
            "photoshop", "after effects", "premiere", "illustrator", "audition", "lightroom", "coreldraw", "idea", "webstorm",
            "pycharm", "android studio", "vscode", "visual studio code", "code", "arduino", "altium", "mastercam", "bambu", "vmware",
            "screentogif", "gifcam", "waifu2x", "figma", "blender", "unity", "godot", "git", "postman", "notepad++", "sublime", "keil",
            "stm32", "solidworks", "autocad", "fusion",
        },
        [Daily] = new[]
        {
            "qq", "wechat", "微信", "64gram", "telegram", "potplayer", "vlc", "steam", "網盤", "网盘", "chrome", "edge", "firefox",
            "line", "discord", "spotify", "網易雲", "网易云", "baidunetdisk", "百度", "迅雷", "thunder", "foobar", "obs", "zoom",
            "teams", "dingtalk", "釘釘", "钉钉", "飛書", "飞书",
        },
    };

    private static readonly HashSet<string> ToolExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".lnk", ".url", ".exe", ".rdp", ".appref-ms", ".bat", ".cmd", ".msc",
    };

    public static bool IsToolPath(string path)
    {
        var name = System.IO.Path.GetFileName(path);
        if (string.Equals(name, "hosts", StringComparison.OrdinalIgnoreCase)) return true;
        return ToolExtensions.Contains(System.IO.Path.GetExtension(path));
    }

    /// <summary>Returns the keyword category for a tool name, or null when nothing matches.</summary>
    public static string? MatchCategory(string fileName)
    {
        var ext = System.IO.Path.GetExtension(fileName);
        if (string.Equals(ext, ".rdp", StringComparison.OrdinalIgnoreCase)) return Remote;
        var spaced = Spaced(System.IO.Path.GetFileNameWithoutExtension(fileName));
        var stem = spaced.Replace(" ", "");
        if (string.Equals(fileName, "hosts", StringComparison.OrdinalIgnoreCase)) return Remote;
        foreach (var category in new[] { Remote, Hardware, Dev, Daily })
        {
            foreach (var keyword in Keywords[category])
            {
                var k = Spaced(keyword).Replace(" ", "");
                var shortAscii = k.Length <= 4 && k.All(char.IsAscii);
                if (shortAscii ? MatchesAtWordStart(spaced, k) : stem.Contains(k, StringComparison.Ordinal)) return category;
            }
        }
        return null;
    }

    /// <summary>Short ASCII keywords (qq, vlc, edge, code...) must start at a word boundary to avoid hits such as "knowledge".</summary>
    private static bool MatchesAtWordStart(string stem, string keyword)
    {
        var index = stem.IndexOf(keyword, StringComparison.Ordinal);
        while (index >= 0)
        {
            if (index == 0 || !char.IsAsciiLetter(stem[index - 1])) return true;
            index = stem.IndexOf(keyword, index + 1, StringComparison.Ordinal);
        }
        return false;
    }

    /// <summary>Lower-cases and turns separators into spaces so word starts stay detectable.</summary>
    private static string Spaced(string s) =>
        new string(s.ToLowerInvariant().Select(c => c is '_' or '-' or '.' ? ' ' : c).ToArray());

    public static IReadOnlyList<CategorizedEntry> Categorize(IEnumerable<string> paths)
    {
        var list = new List<CategorizedEntry>();
        foreach (var path in paths)
        {
            var name = System.IO.Path.GetFileName(path.TrimEnd('\\', '/'));
            if (string.IsNullOrEmpty(name) || FileGuards.IsTemporary(name)) continue;
            if (string.Equals(name, "desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
            var isDir = Directory.Exists(path);
            var isTool = !isDir && IsToolPath(path);
            string category;
            if (isTool) category = MatchCategory(name) ?? Common;
            else if (isDir) category = MatchCategory(name) ?? Common;
            else category = Inbox;
            list.Add(new CategorizedEntry(path, category, isTool, isDir));
        }
        return list;
    }

    public static IReadOnlyList<string> ScanDesktopEntries(IEnumerable<string> roots)
    {
        var result = new List<string>();
        foreach (var root in roots.Where(r => !string.IsNullOrWhiteSpace(r) && Directory.Exists(r)))
        {
            try
            {
                foreach (var entry in Directory.EnumerateFileSystemEntries(root))
                {
                    try
                    {
                        var attrs = File.GetAttributes(entry);
                        if (FileGuards.IsHiddenOrSystem(attrs)) continue;
                    }
                    catch (IOException) { continue; }
                    catch (UnauthorizedAccessException) { continue; }
                    result.Add(entry);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return result;
    }

    public static string DisplayName(string categoryKey) => CoreText.Get(categoryKey);
}
