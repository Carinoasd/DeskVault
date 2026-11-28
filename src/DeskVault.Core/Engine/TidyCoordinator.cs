using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;

namespace DeskVault.Core.Engine;

public enum TidyCycleKind { Idle, Nothing, Suggestion, AutoExecuted }

public sealed record TidyCycleResult(TidyCycleKind Kind, IReadOnlyList<TidyPlanItem> Plan, HistoryBatch? Batch, bool IsNewSuggestion)
{
    public static readonly TidyCycleResult Idle = new(TidyCycleKind.Idle, Array.Empty<TidyPlanItem>(), null, false);
}

/// <summary>Implements the three run modes (Suggest / Auto / Manual) on top of <see cref="TidyExecutor"/>.</summary>
public sealed class TidyCoordinator
{
    private readonly TidyExecutor _executor;
    private readonly Func<AppSettings> _settings;
    private readonly Func<IReadOnlyList<TidyRule>> _rules;
    private readonly Func<IReadOnlyCollection<string>> _protectedPaths;
    private readonly Func<DateTime> _clock;
    private readonly object _gate = new();
    private HashSet<string> _lastSuggested = new(StringComparer.OrdinalIgnoreCase);

    public TidyCoordinator(TidyExecutor executor, Func<AppSettings> settings, Func<IReadOnlyList<TidyRule>> rules,
        Func<IReadOnlyCollection<string>> protectedPaths, Func<DateTime>? clock = null)
    {
        _executor = executor;
        _settings = settings;
        _rules = rules;
        _protectedPaths = protectedPaths;
        _clock = clock ?? (() => DateTime.Now);
    }

    public TidyExecutor Executor => _executor;

    /// <summary>Watch roots without the public desktop (never modified automatically).</summary>
    public IReadOnlyList<string> GetWatchRoots()
    {
        var s = _settings();
        return s.WatchFolders
            .Where(f => !string.IsNullOrWhiteSpace(f) && Directory.Exists(f) && !DataPaths.IsPublicDesktop(f))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public List<TidyPlanItem> Preview(bool applyCooldown) =>
        _executor.BuildPlan(GetWatchRoots(), _rules(), _settings(), new TidyPlanOptions
        {
            ApplyCooldown = applyCooldown,
            Now = _clock(),
            ProtectedPaths = _protectedPaths(),
        });

    /// <summary>One background cycle (file-watcher burst or periodic tick).</summary>
    public TidyCycleResult RunCycle()
    {
        lock (_gate)
        {
            var s = _settings();
            if (!s.TidyEnabled || s.TidyMode == TidyMode.Manual || s.IsTidyPaused(_clock())) return TidyCycleResult.Idle;
            var plan = Preview(applyCooldown: true);
            if (plan.Count == 0)
            {
                _lastSuggested.Clear();
                return new TidyCycleResult(TidyCycleKind.Nothing, plan, null, false);
            }
            if (s.TidyMode == TidyMode.Suggest)
            {
                var current = new HashSet<string>(plan.Select(p => p.SourcePath), StringComparer.OrdinalIgnoreCase);
                var isNew = current.Any(p => !_lastSuggested.Contains(p));
                _lastSuggested = current;
                return new TidyCycleResult(TidyCycleKind.Suggestion, plan, null, isNew);
            }
            var batch = _executor.Execute(plan, HistorySource.AutoTidy);
            return new TidyCycleResult(TidyCycleKind.AutoExecuted, plan, batch, batch.DoneCount > 0);
        }
    }

    public HistoryBatch ExecuteManual(IEnumerable<TidyPlanItem> plan)
    {
        lock (_gate)
        {
            var batch = _executor.Execute(plan, HistorySource.ManualTidy);
            _lastSuggested.Clear();
            return batch;
        }
    }
}
