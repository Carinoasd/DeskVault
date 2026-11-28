using DeskVault.Core.Infrastructure;

namespace DeskVault.Core.Engine;

/// <summary>Watches folders (top level only) and raises one debounced <see cref="Changed"/> event per burst.</summary>
public sealed class FileWatcherService : IDisposable
{
    private readonly List<FileSystemWatcher> _watchers = new();
    private readonly Debouncer _debouncer;
    private readonly object _gate = new();

    public FileWatcherService(TimeSpan? debounce = null)
    {
        _debouncer = new Debouncer(debounce ?? TimeSpan.FromSeconds(2), () => Changed?.Invoke(this, EventArgs.Empty));
    }

    public event EventHandler? Changed;

    public IReadOnlyList<string> WatchedFolders
    {
        get { lock (_gate) return _watchers.Select(w => w.Path).ToList(); }
    }

    public void Watch(IEnumerable<string> folders)
    {
        lock (_gate)
        {
            StopInternal();
            foreach (var folder in folders.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) continue;
                try
                {
                    var w = new FileSystemWatcher(folder)
                    {
                        IncludeSubdirectories = false,
                        NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
                        InternalBufferSize = 64 * 1024,
                    };
                    w.Created += OnEvent;
                    w.Changed += OnEvent;
                    w.Renamed += OnEvent;
                    w.Deleted += OnEvent;
                    w.Error += (_, e) =>
                    {
                        AppLogger.Warn("FileSystemWatcher error on " + folder, e.GetException());
                        _debouncer.Trigger();
                    };
                    w.EnableRaisingEvents = true;
                    _watchers.Add(w);
                }
                catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
                {
                    AppLogger.Warn("Cannot watch " + folder, ex);
                }
            }
        }
    }

    private void OnEvent(object sender, FileSystemEventArgs e)
    {
        if (Rules.FileGuards.IsTemporary(e.Name ?? "") && e.ChangeType != WatcherChangeTypes.Renamed) return;
        _debouncer.Trigger();
    }

    public void Stop()
    {
        lock (_gate) StopInternal();
    }

    private void StopInternal()
    {
        foreach (var w in _watchers)
        {
            w.EnableRaisingEvents = false;
            w.Dispose();
        }
        _watchers.Clear();
        _debouncer.Cancel();
    }

    public void Dispose()
    {
        Stop();
        _debouncer.Dispose();
    }
}

/// <summary>Periodic scan timer (default every 10 minutes) for entries leaving their cooldown period.</summary>
public sealed class CooldownScheduler : IDisposable
{
    private readonly Timer _timer;
    private TimeSpan _interval;

    public CooldownScheduler(TimeSpan interval)
    {
        _interval = interval <= TimeSpan.Zero ? TimeSpan.FromMinutes(10) : interval;
        _timer = new Timer(_ => Tick?.Invoke(this, EventArgs.Empty), null, Timeout.Infinite, Timeout.Infinite);
    }

    public event EventHandler? Tick;

    public TimeSpan Interval => _interval;

    public void Start(TimeSpan? firstDelay = null) => _timer.Change(firstDelay ?? _interval, _interval);

    public void Stop() => _timer.Change(Timeout.Infinite, Timeout.Infinite);

    public void ChangeInterval(TimeSpan interval)
    {
        _interval = interval <= TimeSpan.Zero ? TimeSpan.FromMinutes(10) : interval;
        _timer.Change(_interval, _interval);
    }

    public void Dispose() => _timer.Dispose();
}
