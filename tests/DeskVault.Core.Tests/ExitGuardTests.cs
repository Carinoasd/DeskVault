using DeskVault.Core.Infrastructure;

namespace DeskVault.Core.Tests;

/// <summary>The tray "Exit" must end DeskVault even when the normal WPF shutdown fails or hangs.</summary>
public class ExitGuardTests
{
    private sealed class Probe
    {
        public int Shutdowns, Cleanups, Emergencies, Terminations;
        public readonly ManualResetEventSlim Terminated = new();

        public ExitGuard Guard(Action? shutdown = null, Action? cleanup = null, TimeSpan? grace = null) => new(
            () => { Shutdowns++; shutdown?.Invoke(); },
            () => { Cleanups++; cleanup?.Invoke(); },
            () => Emergencies++,
            () => { Interlocked.Increment(ref Terminations); Terminated.Set(); },
            grace ?? TimeSpan.FromMinutes(5));
    }

    [Fact]
    public void NormalShutdown_LeavesTheProcessToWpf()
    {
        var p = new Probe();
        var guard = p.Guard();
        Assert.True(guard.Request());
        Assert.Equal(1, p.Shutdowns);
        Assert.Equal(0, p.Cleanups + p.Emergencies + p.Terminations);
        Assert.True(guard.IsRequested);
    }

    [Fact]
    public void ShutdownThatThrows_CleansUpAndEndsTheProcess()
    {
        // The 1.0.0 failure: WPF's exit telemetry could not load System.Diagnostics.Tracing.
        var p = new Probe();
        var guard = p.Guard(shutdown: () => throw new FileNotFoundException("System.Diagnostics.Tracing"));
        Assert.True(guard.Request());
        Assert.Equal(1, p.Cleanups);
        Assert.Equal(0, p.Emergencies);
        Assert.Equal(1, p.Terminations);
    }

    [Fact]
    public void ShutdownThatNeverFinishes_IsEndedByTheWatchdog()
    {
        var p = new Probe();
        var guard = p.Guard(grace: TimeSpan.FromMilliseconds(50));
        Assert.True(guard.Request());
        Assert.True(p.Terminated.Wait(TimeSpan.FromSeconds(5)), "The watchdog did not end the process.");
        Assert.Equal(1, p.Emergencies);
        Assert.Equal(0, p.Cleanups);
        Assert.Equal(1, p.Terminations);
    }

    [Fact]
    public void FailingCleanup_StillEndsTheProcess_AndOnlyOnce()
    {
        var p = new Probe();
        var guard = p.Guard(shutdown: () => throw new InvalidOperationException("shutdown"), cleanup: () => throw new IOException("cleanup"),
            grace: TimeSpan.FromMilliseconds(50));
        Assert.True(guard.Request());
        Thread.Sleep(200); // the watchdog must not terminate a second time
        Assert.Equal(1, p.Terminations);
        Assert.Equal(0, p.Emergencies);
    }

    [Fact]
    public void SecondRequest_AndEarlyFailureReports_AreIgnored()
    {
        var p = new Probe();
        var guard = p.Guard();
        Assert.False(guard.ShutdownFailed(new Exception("before exit")));
        Assert.Equal(0, p.Terminations);

        Assert.True(guard.Request());
        Assert.False(guard.Request());
        Assert.Equal(1, p.Shutdowns);

        // A failure in the asynchronous part of the shutdown, reported by the dispatcher.
        Assert.True(guard.ShutdownFailed(new FileLoadException("late")));
        Assert.Equal(1, p.Cleanups);
        Assert.Equal(1, p.Terminations);
    }
}
