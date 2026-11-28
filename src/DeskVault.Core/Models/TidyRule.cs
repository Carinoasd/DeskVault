namespace DeskVault.Core.Models;

public sealed class TidyRule
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
    public int Priority { get; set; }
    public MatchMode Match { get; set; } = MatchMode.Any;
    public RuleTargetKind TargetKind { get; set; } = RuleTargetKind.Files;
    public List<RuleCondition> Conditions { get; set; } = new();
    public RuleAction Action { get; set; } = new();
    public int CooldownDays { get; set; } = 3;
    public bool StopProcessing { get; set; } = true;
    /// <summary>Optional folder template; when set the rule only applies to entries directly inside it.</summary>
    public string? ScopeFolder { get; set; }
    /// <summary>Lets the rule act on whitelisted extensions (e.g. installers in Downloads). Whitelisted names and pinned items stay protected.</summary>
    public bool OverrideExtensionWhitelist { get; set; }
    public string? PresetKey { get; set; }

    public TidyRule Clone()
    {
        var copy = (TidyRule)MemberwiseClone();
        copy.Conditions = Conditions.Select(c => new RuleCondition(c.Field, c.Value)).ToList();
        copy.Action = new RuleAction { Type = Action.Type, Target = Action.Target, RenameTo = Action.RenameTo };
        return copy;
    }
}

public sealed class RuleCondition
{
    public ConditionField Field { get; set; }
    public string Value { get; set; } = "";

    public RuleCondition() { }
    public RuleCondition(ConditionField field, string value) { Field = field; Value = value; }
}

public sealed class RuleAction
{
    public RuleActionType Type { get; set; } = RuleActionType.MoveTo;
    /// <summary>MoveTo: destination folder template. AddToBox: box id.</summary>
    public string Target { get; set; } = "";
    /// <summary>Optional file-name template used by MoveTo and Rename.</summary>
    public string? RenameTo { get; set; }
}
