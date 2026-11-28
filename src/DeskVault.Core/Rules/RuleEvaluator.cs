using System.Globalization;
using System.Text.RegularExpressions;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;

namespace DeskVault.Core.Rules;

public sealed class RuleEvaluationContext
{
    public DateTime Now { get; init; } = DateTime.Now;
    public bool ApplyCooldown { get; init; } = true;
    public AppSettings Settings { get; init; } = new();
}

/// <summary>A rule that matched an entry together with the action it requests.</summary>
public sealed record RuleMatch(TidyRule Rule, RuleAction Action);

public static class RuleEvaluator
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// Evaluates rules in priority order. Returns at most one file-changing action (MoveTo / Rename / Recycle)
    /// plus any AddToBox actions that matched before processing stopped.
    /// </summary>
    public static IReadOnlyList<RuleMatch> Evaluate(FileCandidate candidate, IEnumerable<TidyRule> rules, RuleEvaluationContext ctx)
    {
        var result = new List<RuleMatch>();
        if (FileGuards.IsTemporary(candidate.Name) || FileGuards.IsHiddenOrSystem(candidate.Attributes)) return result;
        var fileChanged = false;
        foreach (var rule in rules.Where(r => r.Enabled).OrderBy(r => r.Priority))
        {
            if (!Matches(rule, candidate, ctx)) continue;
            var changing = rule.Action.Type != RuleActionType.AddToBox;
            if (changing && fileChanged) continue;
            result.Add(new RuleMatch(rule, rule.Action));
            if (changing) fileChanged = true;
            if (rule.StopProcessing) break;
        }
        return result;
    }

    public static bool Matches(TidyRule rule, FileCandidate candidate, RuleEvaluationContext ctx)
    {
        if (!rule.Enabled) return false;
        if (rule.TargetKind == RuleTargetKind.Files && candidate.IsDirectory) return false;
        if (rule.TargetKind == RuleTargetKind.Folders && !candidate.IsDirectory) return false;
        if (FileGuards.IsProtected(candidate, ctx.Settings, rule.OverrideExtensionWhitelist)) return false;

        if (!string.IsNullOrWhiteSpace(rule.ScopeFolder))
        {
            var scope = FilenameTemplateResolver.ResolveFolder(rule.ScopeFolder!, FilenameTemplateResolver.ContextFor(candidate, ctx.Settings.ArchiveRoot));
            if (!DataPaths.PathEquals(scope, candidate.ParentFolder)) return false;
        }

        if (rule.Conditions.Count == 0) return false;
        var matched = rule.Match == MatchMode.All
            ? rule.Conditions.All(c => EvaluateCondition(c, candidate, ctx.Now))
            : rule.Conditions.Any(c => EvaluateCondition(c, candidate, ctx.Now));
        if (!matched) return false;

        if (ctx.ApplyCooldown && !FileGuards.IsPastCooldown(candidate, rule.CooldownDays, ctx.Now)) return false;
        return true;
    }

    public static bool EvaluateCondition(RuleCondition condition, FileCandidate candidate, DateTime now)
    {
        var value = condition.Value ?? "";
        switch (condition.Field)
        {
            case ConditionField.ExtensionIn:
                if (candidate.IsDirectory || string.IsNullOrEmpty(candidate.Extension)) return false;
                return SplitList(value).Select(FileGuards.NormalizeExtension).Contains(candidate.Extension.ToLowerInvariant());
            case ConditionField.NameContains:
                return SplitAlternatives(value).Any(v => candidate.Name.Contains(v, StringComparison.OrdinalIgnoreCase));
            case ConditionField.NameStartsWith:
                return SplitAlternatives(value).Any(v => candidate.Name.StartsWith(v, StringComparison.OrdinalIgnoreCase));
            case ConditionField.NameEndsWith:
                return SplitAlternatives(value).Any(v =>
                    candidate.Name.EndsWith(v, StringComparison.OrdinalIgnoreCase)
                    || candidate.NameWithoutExtension.EndsWith(v, StringComparison.OrdinalIgnoreCase));
            case ConditionField.NameRegex:
                if (string.IsNullOrWhiteSpace(value)) return false;
                try { return Regex.IsMatch(candidate.Name, value, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout); }
                catch (ArgumentException) { return false; }
                catch (RegexMatchTimeoutException) { return false; }
            case ConditionField.NameWildcard:
                return SplitAlternatives(value).Any(p => WildcardMatch(candidate.Name, p));
            case ConditionField.OlderThanDays:
                return TryParseNumber(value, out var days) && candidate.Modified <= now.AddDays(-days);
            case ConditionField.SizeGreaterThanMB:
                return !candidate.IsDirectory && TryParseNumber(value, out var gt) && candidate.Size > gt * 1024 * 1024;
            case ConditionField.SizeLessThanMB:
                return !candidate.IsDirectory && TryParseNumber(value, out var lt) && candidate.Size < lt * 1024 * 1024;
            default:
                return false;
        }
    }

    public static bool WildcardMatch(string input, string pattern)
    {
        if (string.IsNullOrEmpty(pattern)) return false;
        var regex = "^" + Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$";
        return Regex.IsMatch(input, regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
    }

    public static IEnumerable<string> SplitList(string value) =>
        value.Split(new[] { ',', ';', ' ', '|', '，', '；' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static IEnumerable<string> SplitAlternatives(string value) =>
        value.Split(new[] { ';', '|', '；' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool TryParseNumber(string value, out double number) =>
        double.TryParse(value.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out number);
}
