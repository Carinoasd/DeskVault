using DeskVault.Core.Models;
using DeskVault.Core.Rules;

namespace DeskVault.Core.Tests;

public class RuleEvaluatorTests
{
    private static readonly AppSettings Settings = new() { ArchiveRoot = @"C:\Archive" };

    private static FileCandidate Cand(string name, int ageDays = 10, long size = 100, bool dir = false, string folder = @"C:\Desk")
    {
        var t = DateTime.Now.AddDays(-ageDays);
        return new FileCandidate(Path.Combine(folder, name), name, dir ? "" : Path.GetExtension(name).ToLowerInvariant(), dir, size, t, t, FileAttributes.Normal);
    }

    private static RuleEvaluationContext Ctx(bool cooldown = true, AppSettings? s = null) => new() { ApplyCooldown = cooldown, Settings = s ?? Settings };

    private static TidyRule Images => DefaultRulePresets.Create("zh-TW").First(r => r.PresetKey == DefaultRulePresets.ImagesKey);

    [Fact]
    public void Cooldown_ProtectsRecentFiles()
    {
        var rule = Images;
        Assert.False(RuleEvaluator.Matches(rule, Cand("shot.png", ageDays: 1), Ctx()));
        Assert.True(RuleEvaluator.Matches(rule, Cand("shot.png", ageDays: 4), Ctx()));
    }

    [Fact]
    public void Cooldown_CanBeIgnoredForManualCleanup()
    {
        Assert.True(RuleEvaluator.Matches(Images, Cand("shot.png", ageDays: 0), Ctx(cooldown: false)));
    }

    [Fact]
    public void Cooldown_RequiresBothCreatedAndModifiedOld()
    {
        var old = DateTime.Now.AddDays(-30);
        var c = new FileCandidate(@"C:\Desk\a.png", "a.png", ".png", false, 1, old, DateTime.Now, FileAttributes.Normal);
        Assert.False(RuleEvaluator.Matches(Images, c, Ctx()));
    }

    [Theory]
    [InlineData("Putty.lnk")]
    [InlineData("site.url")]
    [InlineData("tool.exe")]
    [InlineData("server.rdp")]
    [InlineData("config.ini")]
    [InlineData("hosts")]
    [InlineData("desktop.ini")]
    public void Whitelist_IsNeverMatched(string name)
    {
        var rule = new TidyRule
        {
            Name = "all", Match = MatchMode.Any, TargetKind = RuleTargetKind.Both,
            Conditions = { new RuleCondition(ConditionField.NameWildcard, "*") },
            Action = new RuleAction { Type = RuleActionType.Recycle }, CooldownDays = 0,
        };
        Assert.False(RuleEvaluator.Matches(rule, Cand(name, 100), Ctx()));
    }

    [Fact]
    public void PinnedItems_AreProtected()
    {
        var s = new AppSettings { ArchiveRoot = @"C:\Archive", PinnedPaths = { @"C:\Desk\keep.png" } };
        Assert.False(RuleEvaluator.Matches(Images, Cand("keep.png", 30), Ctx(s: s)));
        Assert.True(RuleEvaluator.Matches(Images, Cand("other.png", 30), Ctx(s: s)));
    }

    [Theory]
    [InlineData("video.mp4.crdownload")]
    [InlineData("big.iso.part")]
    [InlineData("x.tmp")]
    [InlineData("file.download")]
    [InlineData("file.partial")]
    [InlineData("~$report.docx")]
    public void TemporaryFiles_AreIgnored(string name)
    {
        Assert.True(FileGuards.IsTemporary(name));
        var docs = DefaultRulePresets.Create("zh-TW").First(r => r.PresetKey == DefaultRulePresets.DocsKey);
        Assert.Empty(RuleEvaluator.Evaluate(Cand(name, 30), new[] { docs, Images }, Ctx()));
    }

    [Fact]
    public void WildcardNamePatterns_Match()
    {
        Assert.True(RuleEvaluator.Matches(Images, Cand("Snipaste_2024-01-01_10-00-00.dat", 10), Ctx()));
        Assert.True(RuleEvaluator.Matches(Images, Cand("QQ圖片20240101.xyz", 10), Ctx()));
        Assert.False(RuleEvaluator.Matches(Images, Cand("notes.dat", 10), Ctx()));
    }

    [Fact]
    public void AndConditions_RequireAll_OrConditions_RequireAny()
    {
        var and = new TidyRule
        {
            Match = MatchMode.All, CooldownDays = 0,
            Conditions = { new RuleCondition(ConditionField.ExtensionIn, "pdf"), new RuleCondition(ConditionField.NameStartsWith, "invoice") },
        };
        Assert.True(RuleEvaluator.Matches(and, Cand("Invoice_2024.pdf"), Ctx()));
        Assert.False(RuleEvaluator.Matches(and, Cand("report.pdf"), Ctx()));
        and.Match = MatchMode.Any;
        Assert.True(RuleEvaluator.Matches(and, Cand("report.pdf"), Ctx()));
    }

    [Fact]
    public void RegexSizeAndAgeConditions()
    {
        var c = Cand("build_2024.bin", ageDays: 20, size: 5 * 1024 * 1024);
        Assert.True(RuleEvaluator.EvaluateCondition(new RuleCondition(ConditionField.NameRegex, @"^build_\d{4}\.bin$"), c, DateTime.Now));
        Assert.False(RuleEvaluator.EvaluateCondition(new RuleCondition(ConditionField.NameRegex, "(invalid"), c, DateTime.Now));
        Assert.True(RuleEvaluator.EvaluateCondition(new RuleCondition(ConditionField.SizeGreaterThanMB, "4"), c, DateTime.Now));
        Assert.False(RuleEvaluator.EvaluateCondition(new RuleCondition(ConditionField.SizeLessThanMB, "4"), c, DateTime.Now));
        Assert.True(RuleEvaluator.EvaluateCondition(new RuleCondition(ConditionField.OlderThanDays, "14"), c, DateTime.Now));
        Assert.True(RuleEvaluator.EvaluateCondition(new RuleCondition(ConditionField.NameEndsWith, "2024"), c, DateTime.Now));
        Assert.True(RuleEvaluator.EvaluateCondition(new RuleCondition(ConditionField.NameContains, "ild_"), c, DateTime.Now));
    }

    [Fact]
    public void FolderRules_OnlyMatchFolders()
    {
        var rules = DefaultRulePresets.Create("zh-TW");
        var folderRule = rules.First(r => r.PresetKey == DefaultRulePresets.OldFoldersKey);
        folderRule.Enabled = true;
        Assert.True(RuleEvaluator.Matches(folderRule, Cand("Old project", 30, dir: true), Ctx()));
        Assert.False(RuleEvaluator.Matches(folderRule, Cand("old.txt", 30), Ctx()));
        Assert.False(RuleEvaluator.Matches(folderRule, Cand("Recent project", 3, dir: true), Ctx()));
    }

    [Fact]
    public void InstallerRule_IsScopedToDownloads_AndOverridesExtensionWhitelistOnly()
    {
        var downloads = Environment.GetEnvironmentVariable("DESKVAULT_DOWNLOADS")!;
        var rule = DefaultRulePresets.Create("zh-TW").First(r => r.PresetKey == DefaultRulePresets.InstallersKey);
        rule.Enabled = true;
        Assert.True(RuleEvaluator.Matches(rule, Cand("setup.exe", 30, folder: downloads), Ctx()));
        Assert.True(RuleEvaluator.Matches(rule, Cand("setup.msi", 30, folder: downloads), Ctx()));
        Assert.False(RuleEvaluator.Matches(rule, Cand("setup.exe", 30, folder: @"C:\Desk"), Ctx()));
        Assert.False(RuleEvaluator.Matches(rule, Cand("setup.exe", 3, folder: downloads), Ctx()));
        var pinned = new AppSettings { PinnedPaths = { Path.Combine(downloads, "keep.exe") } };
        Assert.False(RuleEvaluator.Matches(rule, Cand("keep.exe", 30, folder: downloads), Ctx(s: pinned)));
    }

    [Fact]
    public void Evaluate_StopsAfterFirstFileChangingRule_ButKeepsAddToBox()
    {
        var addToBox = new TidyRule
        {
            Name = "box", Priority = 0, StopProcessing = false, CooldownDays = 0,
            Conditions = { new RuleCondition(ConditionField.ExtensionIn, ".png") },
            Action = new RuleAction { Type = RuleActionType.AddToBox, Target = "7" },
        };
        var images = Images; images.Priority = 1; images.StopProcessing = false;
        var docs = new TidyRule
        {
            Name = "second move", Priority = 2, CooldownDays = 0,
            Conditions = { new RuleCondition(ConditionField.ExtensionIn, ".png") },
            Action = new RuleAction { Type = RuleActionType.MoveTo, Target = @"C:\Other" },
        };
        var matches = RuleEvaluator.Evaluate(Cand("a.png", 10), new[] { docs, images, addToBox }, Ctx());
        Assert.Equal(2, matches.Count);
        Assert.Equal(RuleActionType.AddToBox, matches[0].Action.Type);
        Assert.Same(images.Action, matches[1].Action);
    }

    [Fact]
    public void DisabledRules_AreSkipped()
    {
        var r = Images; r.Enabled = false;
        Assert.Empty(RuleEvaluator.Evaluate(Cand("a.png", 10), new[] { r }, Ctx()));
    }
}
