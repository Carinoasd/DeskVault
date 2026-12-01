using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Core.Rules;

namespace DeskVault.Core.Tests;

public class TemplateAndTextTests
{
    [Fact]
    public void FolderTemplate_ExpandsDateTokens()
    {
        var ctx = new FilenameTemplateResolver.Context(@"D:\Arc", new DateTime(2024, 3, 9), "shot", ".png");
        Assert.Equal(@"D:\Arc\圖片截圖\2024-03", FilenameTemplateResolver.ResolveFolder(@"{ArchiveRoot}\圖片截圖\{YYYY}-{MM}", ctx));
        Assert.Equal(@"D:\Arc\PNG\2024\09", FilenameTemplateResolver.ResolveFolder(@"{ArchiveRoot}\{EXT}\{YYYY}\{DD}", ctx));
        Assert.Equal(@"D:\Arc\2024-03", FilenameTemplateResolver.ResolveFolder(@"{ArchiveRoot}\{YYYY-MM}", ctx));
    }

    [Fact]
    public void FileNameTemplate_KeepsExtension_AndSanitizes()
    {
        var ctx = new FilenameTemplateResolver.Context(@"D:\Arc", new DateTime(2024, 3, 9), "a:b", ".pdf");
        Assert.Equal("20240309_a_b.pdf", FilenameTemplateResolver.ResolveFileName("{YYYYMMDD}_{NAME}", ctx));
        Assert.Equal("report_PDF.pdf", FilenameTemplateResolver.ResolveFileName("report_{EXT}", ctx));
        Assert.Equal("keep.pdf", FilenameTemplateResolver.ResolveFileName("keep.pdf", ctx));
    }

    [Theory]
    [InlineData("zh-CN", "zh-CN")]
    [InlineData("zh-Hans-CN", "zh-CN")]
    [InlineData("zh-SG", "zh-CN")]
    [InlineData("zh-TW", "zh-TW")]
    [InlineData("zh-HK", "zh-TW")]
    [InlineData("zh-Hant", "zh-TW")]
    [InlineData("en-US", "en")]
    [InlineData("ja-JP", "ja")]
    [InlineData("it-IT", "en")]
    public void LanguageDetection(string culture, string expected) => Assert.Equal(expected, CoreText.DetectFromCulture(culture));

    [Fact]
    public void CoreText_HasThreeLanguages_ForDefaultCategories()
    {
        Assert.Equal("遠端 & 網管", CoreText.Get("Cat.Remote", "zh-TW"));
        Assert.Equal("远程 & 网管", CoreText.Get("Cat.Remote", "zh-CN"));
        Assert.Equal("Remote & Network", CoreText.Get("Cat.Remote", "en"));
        var cn = DefaultRulePresets.Create("zh-CN");
        Assert.Contains(cn, r => r.Name == "截图与图片" && r.Action.Target.Contains("图片截图"));
    }

    [Theory]
    [InlineData("alt+q", "Alt+Q")]
    [InlineData("Ctrl + Shift + F1", "Ctrl+Shift+F1")]
    [InlineData("Alt+1", "Alt+1")]
    [InlineData("win+alt+h", "Alt+Win+H")]
    public void Hotkeys_ParseAndNormalize(string input, string expected)
    {
        Assert.True(HotkeyGesture.TryParse(input, out var g));
        Assert.Equal(expected, g.ToString());
    }

    [Theory]
    [InlineData("Q")]
    [InlineData("Alt+")]
    [InlineData("Alt+Q+W")]
    [InlineData("")]
    public void Hotkeys_RejectInvalid(string input) => Assert.False(HotkeyGesture.TryParse(input, out _));

    [Fact]
    public void SettingsBackup_RoundTrips()
    {
        var s = new AppSettings { ArchiveRoot = @"D:\Arc", TidyMode = TidyMode.Auto, Language = "en", NativeIconsHiddenByApp = true };
        var json = SettingsPorter.Export(s, DefaultRulePresets.Create("zh-TW"));
        var back = SettingsPorter.Import(json);
        Assert.Equal(@"D:\Arc", back.Settings.ArchiveRoot);
        Assert.Equal(TidyMode.Auto, back.Settings.TidyMode);
        Assert.Equal("en", back.Settings.Language);
        Assert.False(back.Settings.NativeIconsHiddenByApp);
        Assert.Equal(5, back.Rules.Count);
        Assert.Throws<InvalidDataException>(() => SettingsPorter.Import("{ not json"));
    }
}
