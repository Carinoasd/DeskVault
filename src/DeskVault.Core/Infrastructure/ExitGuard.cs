namespace DeskVault.Core.Infrastructure;

/// <summary>
/// Makes "Exit" always end the process. The normal shutdown runs first. If it throws (for example WPF cannot load
/// an assembly it needs on exit because the exe was moved or replaced while running), the full cleanup runs and the
/// process ends at once. If the shutdown never finishes, a watchdog runs the thread-safe emergency cleanup after
/// the grace period and ends the process.
/// </summary>
public sealed class ExitGuard
{
    private readonly Action _shutdown;
    private readonly Action _cleanup;
    private readonly Action _emergencyCleanup;
    private readonly Action _terminate;
    private readonly TimeSpan _grace;
    private int _requested;
    private int _forced;
    private Timer? _watchdog;

    /// <param name="shutdown">The normal shutdown (may finish asynchronously).</param>
    /// <param name="cleanup">Full cleanup, run on the calling (UI) thread when the shutdown fails.</param>
    /// <param name="emergencyCleanup">Cleanup that is safe on any thread, run by the watchdog.</param>
    /// <param name="terminate">Ends the process.</param>
    /// <param name="grace">How long the normal shutdown may take before the watchdog ends the process.</param>
    public ExitGuard(Action shutdown, Action cleanup, Action emergencyCleanup, Action terminate, TimeSpan grace)
    {
        _shutdown = shutdown;
        _cleanup = cleanup;
        _emergencyCleanup = emergencyCleanup;
        _terminate = terminate;
        _grace = grace;
    }

    public bool IsRequested => Volatile.Read(ref _requested) == 1;

    /// <returns>False when an exit is already under way.</returns>
    public bool Request()
    {
        if (Interlocked.Exchange(ref _requested, 1) == 1) return false;
        _watchdog = new Timer(_ => Force(_emergencyCleanup, "Shutdown did not finish in time; ending the process."), null, _grace, Timeout.InfiniteTimeSpan);
        try
        {
            _shutdown();
        }
        catch (Exception ex)
        {
            AppLogger.Error("Shutdown failed; exiting directly", ex);
            Force(_cleanup, null);
        }
        return true;
    }

    /// <summary>A failure reported later, from the asynchronous part of the shutdown.</summary>
    /// <returns>False (and nothing happens) when no exit was requested.</returns>
    public bool ShutdownFailed(Exception ex)
    {
        if (!IsRequested) return false;
        AppLogger.Error("Shutdown failed; exiting directly", ex);
        Force(_cleanup, null);
        return true;
    }

    private void Force(Action cleanup, string? reason)
    {
        if (Interlocked.Exchange(ref _forced, 1) == 1) return;
        if (reason != null) AppLogger.Warn(reason);
        try
        {
            cleanup();
        }
        catch (Exception ex)
        {
            AppLogger.Error("Cleanup during a forced exit failed", ex);
        }
        finally
        {
            _watchdog?.Dispose();
            _terminate();
        }
    }
}
