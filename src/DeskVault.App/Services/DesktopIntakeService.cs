using System.IO;
using System.Windows;
using DeskVault.Core.Engine;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Shelves;

namespace DeskVault.App.Services;

/// <summary>
/// Desktop auto-intake: watches the personal and the public desktop (top level only) so files and shortcuts saved
/// there appear in a box even while the Windows desktop icons are hidden. Renames re-link existing references; a file
/// deleted from the local personal desktop also loses its reference (when the setting is on). Bursts are collapsed
/// with the same debounce used by the background tidy.
/// </summary>
public sealed class DesktopIntakeService : IDisposable
{
    private readonly object _gate = new();
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly Debouncer _debouncer;
    private readonly HashSet<string> _created = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _deleted = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<(string Old, string New)> _renamed = new();
    private string _watchKey = "";

    public DesktopIntakeService()
    {
        _debouncer = new Debouncer(TimeSpan.FromMilliseconds(1500), () => Application.Current?.Dispatcher.BeginInvoke(Flush));
        AppHost.Current.SettingsChanged += OnSettingsChanged;
    }

    public void Start() => Rewatch();

    private void OnSettingsChanged(object? sender, EventArgs e) => Rewatch();

    private static IReadOnlyList<string> Folders() =>
        new[] { DataPaths.UserDesktop, DataPaths.PublicDesktop }
            .Where(f => !string.IsNullOrWhiteSpace(f) && Directory.Exists(f))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private void Rewatch()
    {
        var s = AppHost.Current.Settings;
        var enabled = s.AutoIntakeEnabled || s.AutoIntakeRemoveDeleted;
        var folders = enabled ? Folders() : Array.Empty<string>();
        var key = string.Join("|", folders);
        lock (_gate)
        {
            if (key == _watchKey) return;
            _watchKey = key;
            StopWatchers();
            foreach (var folder in folders)
            {
                try
                {
                    var w = new FileSystemWatcher(folder)
                    {
                        IncludeSubdirectories = false,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                        InternalBufferSize = 32 * 1024,
                    };
                    w.Created += (_, e) => Queue(_created, e.FullPath);
                    w.Deleted += (_, e) => Queue(_deleted, e.FullPath);
                    w.Renamed += (_, e) =>
                    {
                        lock (_gate) _renamed.Add((e.OldFullPath, e.FullPath));
                        Queue(_created, e.FullPath);
                    };
                    w.Error += (_, e) => AppLogger.Warn("Desktop intake watcher error on " + folder, e.GetException());
                    w.EnableRaisingEvents = true;
                    _watchers.Add(w);
                }
                catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
                {
                    AppLogger.Warn("Desktop intake cannot watch " + folder, ex);
                }
            }
        }
    }

    private void Queue(HashSet<string> set, string path)
    {
        lock (_gate) set.Add(path);
        _debouncer.Trigger();
    }

    /// <summary>Runs on the UI thread after a quiet period.</summary>
    public void Flush()
    {
        List<string> created, deleted;
        List<(string Old, string New)> renamed;
        lock (_gate)
        {
            created = _created.ToList();
            deleted = _deleted.ToList();
            renamed = _renamed.ToList();
            _created.Clear();
            _deleted.Clear();
            _renamed.Clear();
        }
        try
        {
            Process(created, deleted, renamed);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException)
        {
            AppLogger.Warn("Desktop intake failed", ex);
        }
    }

    /// <summary>One burst of desktop changes (renames, new entries, deletions) is one transaction and one reload.</summary>
    private static void Process(List<string> created, List<string> deleted, List<(string Old, string New)> renamed) =>
        AppHost.Current.Repository.RunInTransaction(() => ProcessCore(created, deleted, renamed));

    private static void ProcessCore(List<string> created, List<string> deleted, List<(string Old, string New)> renamed)
    {
        var s = AppHost.Current.Settings;
        var repo = AppHost.Current.Repository;

        // A renamed desktop entry keeps its place in the box; an editor's safe-save rename chain changes nothing.
        if (renamed.Count > 0)
        {
            foreach (var (oldPath, newPath) in DesktopIntake.ResolveRenames(renamed, repo.GetAllItemPaths(), p => File.Exists(p) || Directory.Exists(p)))
                repo.Relink(oldPath, newPath);
        }

        if (s.AutoIntakeEnabled && created.Count > 0)
        {
            var fresh = created.Where(p => (File.Exists(p) || Directory.Exists(p)) && !DesktopIntake.IsHiddenOrSystem(p)).ToList();
            var plan = DesktopIntake.Plan(fresh, s.AutoIntakeStrategy, repo.GetAllItemPaths());
            if (plan.Count > 0)
            {
                var added = repo.IntakeIntoShelves(plan);
                if (added.Count > 0) AppLogger.Info($"Desktop intake: {added.Values.Sum()} new item(s)");
            }
        }

        if (s.AutoIntakeRemoveDeleted && deleted.Count > 0)
        {
            var known = repo.GetAllItemPaths();
            var candidates = deleted.Where(known.Contains);
            foreach (var path in DesktopIntake.VanishedToRemove(candidates, DataPaths.UserDesktop, p => File.Exists(p) || Directory.Exists(p)))
            {
                repo.RemoveReferencesEverywhere(path);
                AppLogger.Info("Desktop intake: reference to a deleted desktop file removed");
            }
        }
    }

    private void StopWatchers()
    {
        foreach (var w in _watchers)
        {
            w.EnableRaisingEvents = false;
            w.Dispose();
        }
        _watchers.Clear();
    }

    public void Dispose()
    {
        AppHost.Current.SettingsChanged -= OnSettingsChanged;
        lock (_gate) StopWatchers();
        _debouncer.Dispose();
    }
}
