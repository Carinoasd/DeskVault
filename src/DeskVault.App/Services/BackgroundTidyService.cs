using System.Windows;
using DeskVault.App.Views;
using DeskVault.Core.Engine;
using DeskVault.Core.Infrastructure;

namespace DeskVault.App.Services;

/// <summary>
/// Background daemon: FileSystemWatcher (2 s debounce) + periodic cooldown scan (default 10 min),
/// running the Suggest / Auto / Manual modes through <see cref="TidyCoordinator"/>.
/// </summary>
public sealed class BackgroundTidyService : IDisposable
{
    private readonly FileWatcherService _watcher = new(TimeSpan.FromSeconds(2));
    private readonly CooldownScheduler _scheduler;
    private int _running;
    private (string Folders, int Interval) _lastConfig;

    public BackgroundTidyService()
    {
        _scheduler = new CooldownScheduler(TimeSpan.FromMinutes(Math.Max(1, AppHost.Current.Settings.ScanIntervalMinutes)));
        _watcher.Changed += (_, _) => TriggerCycle();
        _scheduler.Tick += (_, _) => TriggerCycle();
        AppHost.Current.SettingsChanged += (_, _) => Reconfigure();
    }

    public DateTime? LastRun { get; private set; }

    public void Start()
    {
        Reconfigure(force: true);
        _scheduler.Start(TimeSpan.FromSeconds(30));
    }

    private void Reconfigure(bool force = false)
    {
        var roots = AppHost.Current.Coordinator.GetWatchRoots();
        var config = (string.Join("|", roots), AppHost.Current.Settings.ScanIntervalMinutes);
        if (!force && config == _lastConfig) return;
        var intervalChanged = config.Item2 != _lastConfig.Item2;
        _lastConfig = config;
        _watcher.Watch(roots);
        if (intervalChanged && !force) _scheduler.ChangeInterval(TimeSpan.FromMinutes(Math.Max(1, config.Item2)));
    }

    /// <summary>Runs one cycle on a worker thread; overlapping triggers are coalesced.</summary>
    public void TriggerCycle()
    {
        // Nothing runs in the background until the welcome wizard has been completed.
        if (!AppHost.Current.Settings.OnboardingCompleted) return;
        if (Interlocked.Exchange(ref _running, 1) == 1) return;
        Task.Run(() =>
        {
            try
            {
                var s = AppHost.Current.Settings;
                // Auto mode moves files: never into an archive root that fails the safety check.
                if (s.TidyMode == Core.Models.TidyMode.Auto && !AppHost.Current.EnsureArchiveRoot()) return;
                var result = AppHost.Current.Coordinator.RunCycle();
                LastRun = DateTime.Now;
                Application.Current?.Dispatcher.BeginInvoke(() => Present(result));
            }
            catch (Exception ex)
            {
                AppLogger.Error("Background tidy cycle failed", ex);
            }
            finally
            {
                Interlocked.Exchange(ref _running, 0);
            }
        });
    }

    /// <summary>Files the last suggestion offered to tidy (the number on the dock's dashboard icon).</summary>
    public int PendingCount { get; private set; }

    public event EventHandler? PendingChanged;

    private void Present(TidyCycleResult result)
    {
        var pending = result.Kind == TidyCycleKind.Suggestion ? result.Plan.Count : 0;
        if (pending != PendingCount)
        {
            PendingCount = pending;
            PendingChanged?.Invoke(this, EventArgs.Empty);
        }
        switch (result.Kind)
        {
            case TidyCycleKind.Suggestion when result.IsNewSuggestion:
                ToastService.Show(Loc.T("S.Tidy.SuggestTitle"), Loc.F("S.Tidy.SuggestMessage", result.Plan.Count),
                    new[]
                    {
                        new ToastAction(Loc.T("S.Tidy.SuggestPreview"), DryRunPreviewDialog.ShowSuggested, true),
                        new ToastAction(Loc.T("S.Tidy.PauseToday"), () =>
                        {
                            AppHost.Current.Settings.TidyPausedUntil = DateTime.Today.AddDays(1);
                            AppHost.Current.SaveSettings();
                        }),
                    }, TimeSpan.FromSeconds(10));
                break;
            case TidyCycleKind.AutoExecuted when result.Batch is { DoneCount: > 0 } batch:
                UndoToasts.ShowBatch(batch, Loc.T("S.Tidy.AutoDone"));
                break;
        }
    }

    public void Dispose()
    {
        _watcher.Dispose();
        _scheduler.Dispose();
    }
}
