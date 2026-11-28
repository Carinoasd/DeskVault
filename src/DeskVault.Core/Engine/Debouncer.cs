namespace DeskVault.Core.Engine;

/// <summary>Collapses bursts of triggers into one call after a quiet period.</summary>
public sealed class Debouncer : IDisposable
{
    private readonly object _gate = new();
    private readonly Action _action;
    private readonly Timer _timer;
    private bool _pending;
    private bool _disposed;

    public Debouncer(TimeSpan delay, Action action)
    {
        Delay = delay;
        _action = action;
        _timer = new Timer(_ => Fire(), null, Timeout.Infinite, Timeout.Infinite);
    }

    public TimeSpan Delay { get; }

    public bool IsPending
    {
        get { lock (_gate) return _pending; }
    }

    public void Trigger()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _pending = true;
            _timer.Change(Delay, Timeout.InfiniteTimeSpan);
        }
    }

    public void Cancel()
    {
        lock (_gate)
        {
            _pending = false;
            if (!_disposed) _timer.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    /// <summary>Runs the pending action immediately (if any).</summary>
    public void Flush()
    {
        bool run;
        lock (_gate)
        {
            run = _pending && !_disposed;
            _pending = false;
            if (!_disposed) _timer.Change(Timeout.Infinite, Timeout.Infinite);
        }
        if (run) _action();
    }

    private void Fire()
    {
        lock (_gate)
        {
            if (!_pending || _disposed) return;
            _pending = false;
        }
        _action();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _pending = false;
        }
        _timer.Dispose();
    }
}
