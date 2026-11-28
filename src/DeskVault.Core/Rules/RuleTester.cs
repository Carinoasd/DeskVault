using DeskVault.Core.Engine;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;

namespace DeskVault.Core.Rules;

/// <summary>The outcome of a rule test: which rule wins, what it does and where the file would end up.</summary>
public sealed record RuleTestResult(RuleTestOutcome Outcome, string? RuleName = null, RuleActionType? Action = null, string? Destination = null);

public enum RuleTestOutcome
{
    /// <summary>No name typed yet.</summary>
    Empty,
    /// <summary>The name, extension or a pin keeps the file away from every rule.</summary>
    Protected,
    /// <summary>Temporary download or lock file: never touched.</summary>
    Temporary,
    /// <summary>No rule matches (or the matching rules are still in their cool-down).</summary>
    NoMatch,
    Match,
}

/// <summary>
/// The rule test box: a file name, size and age typed by the user, evaluated exactly like the tidy engine would on
/// the desktop (priority order, stop-processing, protections, cool-down) without touching anything.
/// </summary>
public static class RuleTester
{
    public static RuleTestResult Test(IReadOnlyList<TidyRule> rules, AppSettings settings, string? fileName, long sizeBytes, double ageDays,
        DateTime now, string? folder = null)
    {
        var name = fileName?.Trim() ?? "";
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return new RuleTestResult(RuleTestOutcome.Empty);
        if (FileGuards.IsTemporary(name)) return new RuleTestResult(RuleTestOutcome.Temporary);
        var parent = string.IsNullOrWhiteSpace(folder) ? DataPaths.UserDesktop : folder!;
        var modified = now.AddDays(-Math.Max(0, ageDays));
        var candidate = new FileCandidate(Path.Combine(parent, name), name, Path.GetExtension(name).ToLowerInvariant(), false, Math.Max(0, sizeBytes),
            modified, modified, FileAttributes.Normal);
        var plan = TidyExecutor.Plan(candidate, rules, settings, now);
        if (plan != null) return new RuleTestResult(RuleTestOutcome.Match, plan.RuleName, plan.ActionType, plan.DestinationPath);
        return new RuleTestResult(FileGuards.IsProtected(candidate, settings) ? RuleTestOutcome.Protected : RuleTestOutcome.NoMatch);
    }
}
