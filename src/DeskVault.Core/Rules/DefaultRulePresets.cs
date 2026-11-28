using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;

namespace DeskVault.Core.Rules;

/// <summary>The out-of-the-box engineer rule pack.</summary>
public static class DefaultRulePresets
{
    public const string ImagesKey = "images";
    public const string DocsKey = "docs";
    public const string EngineeringKey = "engineering";
    public const string OldFoldersKey = "old-folders";
    public const string InstallersKey = "installers";

    public static List<TidyRule> Create(string? language = null)
    {
        var lang = language ?? CoreText.Language;
        string T(string key) => CoreText.Get(key, lang);
        string Dest(string folderKey) => Path.Combine("{ArchiveRoot}", T(folderKey), "{YYYY}-{MM}");

        return new List<TidyRule>
        {
            new()
            {
                PresetKey = ImagesKey,
                Name = T("Rule.Images"),
                Priority = 0,
                Match = MatchMode.Any,
                TargetKind = RuleTargetKind.Files,
                Conditions =
                {
                    new RuleCondition(ConditionField.NameWildcard, "Snipaste_*;QQ圖片*;QQ图片*;IMG*;photo_*"),
                    new RuleCondition(ConditionField.ExtensionIn, ".png,.jpg,.jpeg,.webp,.gif,.bmp"),
                },
                Action = new RuleAction { Type = RuleActionType.MoveTo, Target = Dest("Folder.Images") },
                CooldownDays = 3,
            },
            new()
            {
                PresetKey = DocsKey,
                Name = T("Rule.Docs"),
                Priority = 1,
                Match = MatchMode.Any,
                Conditions = { new RuleCondition(ConditionField.ExtensionIn, ".pdf,.doc,.docx,.xls,.xlsx,.ppt,.pptx,.txt,.md,.csv") },
                Action = new RuleAction { Type = RuleActionType.MoveTo, Target = Dest("Folder.Docs") },
                CooldownDays = 5,
            },
            new()
            {
                PresetKey = EngineeringKey,
                Name = T("Rule.Engineering"),
                Priority = 2,
                Match = MatchMode.Any,
                Conditions = { new RuleCondition(ConditionField.ExtensionIn, ".bin,.hex,.img,.iso,.step,.stp,.cfg,.conf,.bat,.sh,.zip,.7z,.rar,.tar,.gz") },
                Action = new RuleAction { Type = RuleActionType.MoveTo, Target = Dest("Folder.Engineering") },
                CooldownDays = 5,
            },
            new()
            {
                PresetKey = OldFoldersKey,
                Name = T("Rule.OldFolders"),
                Priority = 3,
                Enabled = false,
                Match = MatchMode.All,
                TargetKind = RuleTargetKind.Folders,
                Conditions = { new RuleCondition(ConditionField.OlderThanDays, "14") },
                Action = new RuleAction { Type = RuleActionType.MoveTo, Target = Dest("Folder.OldFolders") },
                CooldownDays = 14,
            },
            new()
            {
                PresetKey = InstallersKey,
                Name = T("Rule.Installers"),
                Priority = 4,
                Enabled = false,
                Match = MatchMode.All,
                ScopeFolder = "{Downloads}",
                OverrideExtensionWhitelist = true,
                Conditions =
                {
                    new RuleCondition(ConditionField.ExtensionIn, ".msi,.exe"),
                    new RuleCondition(ConditionField.OlderThanDays, "14"),
                },
                Action = new RuleAction { Type = RuleActionType.Recycle },
                CooldownDays = 14,
            },
        };
    }
}
