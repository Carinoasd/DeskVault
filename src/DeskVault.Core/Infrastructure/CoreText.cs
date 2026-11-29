using System.Globalization;

namespace DeskVault.Core.Infrastructure;

/// <summary>
/// Localized strings produced by the Core layer (default category names, preset rule names,
/// archive sub-folder names and history messages). The WPF layer keeps its own ResourceDictionaries
/// and switches this table together with them.
/// </summary>
public static class CoreText
{
    public const string TraditionalChinese = "zh-TW";
    public const string SimplifiedChinese = "zh-CN";
    public const string English = "en";

    public static readonly IReadOnlyList<string> SupportedLanguages = new[] { TraditionalChinese, SimplifiedChinese, English };

    private static string _language = TraditionalChinese;

    public static string Language
    {
        get => _language;
        set => _language = Normalize(value);
    }

    /// <summary>Maps an OS culture name to one of the three supported UI languages.</summary>
    public static string DetectFromCulture(string cultureName)
    {
        if (string.IsNullOrWhiteSpace(cultureName)) return English;
        var c = cultureName.Trim();
        if (c.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
        {
            if (c.Contains("Hans", StringComparison.OrdinalIgnoreCase)
                || c.EndsWith("CN", StringComparison.OrdinalIgnoreCase)
                || c.EndsWith("SG", StringComparison.OrdinalIgnoreCase))
                return SimplifiedChinese;
            return TraditionalChinese;
        }
        return English;
    }

    public static string DetectFromCurrentCulture() => DetectFromCulture(CultureInfo.CurrentUICulture.Name);

    public static string Normalize(string? language)
    {
        if (string.IsNullOrWhiteSpace(language)) return TraditionalChinese;
        foreach (var l in SupportedLanguages)
            if (string.Equals(l, language, StringComparison.OrdinalIgnoreCase)) return l;
        return DetectFromCulture(language);
    }

    public static string Get(string key) => Get(key, _language);

    public static string Get(string key, string language)
    {
        var lang = Normalize(language);
        if (Table.TryGetValue(key, out var row))
        {
            return lang switch
            {
                SimplifiedChinese => row.Cn,
                English => row.En,
                _ => row.Tw,
            };
        }
        return key;
    }

    public static string Format(string key, params object[] args) => string.Format(CultureInfo.CurrentCulture, Get(key), args);

    /// <summary>All translations of a key; used to recognise default names regardless of the active language.</summary>
    public static IEnumerable<string> AllTranslations(string key)
    {
        if (!Table.TryGetValue(key, out var row)) yield break;
        yield return row.Tw;
        yield return row.Cn;
        yield return row.En;
    }

    private sealed record Row(string Tw, string Cn, string En);

    private static readonly Dictionary<string, Row> Table = new()
    {
        ["Cat.Remote"] = new("遠端 & 網管", "远程 & 网管", "Remote & Network"),
        ["Cat.Hardware"] = new("硬體 & 系統工具", "硬件 & 系统工具", "Hardware & System"),
        ["Cat.Dev"] = new("開發 & 設計", "开发 & 设计", "Dev & Design"),
        ["Cat.Daily"] = new("日常 & 通訊", "日常 & 通讯", "Daily & Chat"),
        ["Cat.Inbox"] = new("暫存收件匣", "暂存收件箱", "Inbox"),
        ["Cat.Common"] = new("常用", "常用", "Favorites"),

        ["Virtual.RecycleBin"] = new("資源回收筒", "回收站", "Recycle Bin"),
        ["Virtual.ThisPc"] = new("此電腦", "此电脑", "This PC"),

        ["Box.Default"] = new("桌面收納盒", "桌面收纳盒", "Desktop Shelf"),
        ["Box.New"] = new("新收納盒", "新收纳盒", "New Shelf"),
        ["Tab.New"] = new("新分頁", "新分页", "New Tab"),
        ["Note.Default"] = new("待辦與續費", "待办与续费", "To-dos & Renewals"),
        ["Note.New"] = new("新便箋", "新便笺", "New Note"),

        ["Rule.Images"] = new("截圖與圖片", "截图与图片", "Screenshots & Images"),
        ["Rule.Docs"] = new("文件與表格", "文档与表格", "Documents & Sheets"),
        ["Rule.Engineering"] = new("工程、韌體與壓縮包", "工程、固件与压缩包", "Engineering, Firmware & Archives"),
        ["Rule.OldFolders"] = new("過期桌面資料夾", "过期桌面文件夹", "Stale Desktop Folders"),
        ["Rule.Installers"] = new("Downloads 過期安裝包", "Downloads 过期安装包", "Old Installers in Downloads"),
        ["Rule.New"] = new("新規則", "新规则", "New Rule"),

        ["Folder.Images"] = new("圖片截圖", "图片截图", "Images"),
        ["Folder.Docs"] = new("文件", "文档", "Documents"),
        ["Folder.Engineering"] = new("工程與壓縮包", "工程与压缩包", "Engineering"),
        ["Folder.OldFolders"] = new("舊資料夾", "旧文件夹", "Old Folders"),
        ["Ext.Other"] = new("其他", "其他", "Other"),
        ["Folder.Large"] = new("大檔案", "大文件", "Large Files"),

        ["Msg.Locked"] = new("檔案使用中，已延後處理", "文件使用中，已延后处理", "File is in use; postponed"),
        ["Msg.NotFound"] = new("來源已不存在", "来源已不存在", "Source no longer exists"),
        ["Msg.AccessDenied"] = new("權限不足", "权限不足", "Access denied"),
        ["Msg.RecycleFailed"] = new("無法送進資源回收桶", "无法送进回收站", "Could not send to the Recycle Bin"),
        ["Msg.RestoreFromBin"] = new("請從資源回收桶手動還原", "请从回收站手动还原", "Restore it manually from the Recycle Bin"),
        ["Msg.DestMissing"] = new("目標檔案已不存在，無法復原", "目标文件已不存在，无法撤销", "The moved file no longer exists"),
        ["Msg.BoxLinkFailed"] = new("無法加入收納盒", "无法加入收纳盒", "Could not add to the shelf"),
        ["Msg.SizeMismatch"] = new("複製後大小校驗失敗", "复制后大小校验失败", "Size verification failed after copy"),
        ["Msg.Error"] = new("處理失敗：{0}", "处理失败：{0}", "Failed: {0}"),
        ["Msg.UnsafeArgs"] = new("檔名含有 % ! ^ 等批次檔特殊字元，為安全起見未傳給此工具", "文件名含有 % ! ^ 等批处理特殊字符，为安全起见未传给此工具",
            "File names containing batch special characters (% ! ^) are not passed to this tool for safety"),
        ["Suffix.Restored"] = new("復原", "撤销", "restored"),

        ["Batch.ManualTidy"] = new("手動大掃除（{0} 個項目）", "手动大扫除（{0} 个项目）", "Manual clean-up ({0} items)"),
        ["Batch.AutoTidy"] = new("自動歸檔（{0} 個項目）", "自动归档（{0} 个项目）", "Auto archive ({0} items)"),
        ["Batch.DragMove"] = new("拖放搬移到 {0}", "拖放移动到 {0}", "Dragged into {0}"),
        ["Batch.DragCopy"] = new("拖放複製到 {0}", "拖放复制到 {0}", "Copied into {0}"),
        ["Batch.Duplicates"] = new("重複檔清理（{0} 個檔案）", "重复文件清理（{0} 个文件）", "Duplicate clean-up ({0} files)"),
        ["Batch.RadarRecycle"] = new("大檔雷達：送進資源回收桶", "大文件雷达：送进回收站", "Large file radar: recycled"),
        ["Batch.RadarArchive"] = new("大檔雷達：移至歸檔", "大文件雷达：移至归档", "Large file radar: archived"),
        ["Batch.ShelfRecycle"] = new("收納盒：送進資源回收桶", "收纳盒：送进回收站", "Shelf: recycled"),

        // Dock weather (WMO weather codes, see WeatherModel.KindOf).
        ["Weather.Clear"] = new("晴", "晴", "Clear"),
        ["Weather.ClearNight"] = new("晴夜", "晴夜", "Clear night"),
        ["Weather.PartlyCloudy"] = new("多雲", "多云", "Partly cloudy"),
        ["Weather.Cloudy"] = new("陰天", "阴天", "Cloudy"),
        ["Weather.Fog"] = new("霧", "雾", "Fog"),
        ["Weather.Drizzle"] = new("毛毛雨", "毛毛雨", "Drizzle"),
        ["Weather.Rain"] = new("雨", "雨", "Rain"),
        ["Weather.Snow"] = new("雪", "雪", "Snow"),
        ["Weather.Thunder"] = new("雷雨", "雷雨", "Thunderstorm"),
    };
}
