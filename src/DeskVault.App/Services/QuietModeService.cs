using System.Windows.Threading;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Win32;

namespace DeskVault.App.Services;

/// <summary>
/// Quiet mode: while a full-screen game, video or presentation is in front (automatic, on by default) or after the
/// user turned it on for an hour or until turned off, the screen-edge strips step aside, a double click on the
/// wallpaper does nothing and no notification pops up. Checked every two seconds with read-only Windows queries.
/// </summary>
public sealed class QuietModeService : IDisposable
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(2) };

    public QuietModeService() => _timer.Tick += (_, _) => Evaluate();

    public QuietReason Reason { get; private set; }

    /// <summary>What automatic quiet sees right now (a full-screen program or presentation), even while turned on by hand.</summary>
    public QuietReason AutomaticReason { get; private set; }

    public bool IsQuiet => Reason != QuietReason.None;

    /// <summary>Turned on by hand and still running.</summary>
    public bool IsManual => AppHost.Current.Settings.QuietUntil is { } until && until > DateTime.Now;

    public event EventHandler? Changed;

    public void Start()
    {
        Evaluate();
        _timer.Start();
    }

    public void Evaluate()
    {
        var s = AppHost.Current.Settings;
        var now = DateTime.Now;
        if (s.QuietUntil is { } until && until <= now)
        {
            s.QuietUntil = null;
            AppHost.Current.SaveSettings();
        }
        // DeskVault's own full-screen launchpad makes Windows report "busy": that is not a game or a video.
        var state = s.QuietOnFullScreen && !Views.LaunchpadWindow.IsOpen && !FullScreenDetector.ForegroundIsOwnProcess()
            ? FullScreenDetector.NotificationState()
            : QuietMode.AcceptsNotifications;
        var covers = s.QuietOnFullScreen && FullScreenDetector.ForegroundCoversMonitor();
        var reason = QuietMode.Decide(now, s.QuietUntil, s.QuietOnFullScreen, state, covers);
        var automatic = QuietMode.Decide(now, null, s.QuietOnFullScreen, state, covers);
        if (reason == Reason && automatic == AutomaticReason) return;
        if (reason != Reason) AppLogger.Info("Quiet mode: " + reason);
        Reason = reason;
        AutomaticReason = automatic;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Quiet for <paramref name="duration"/>, or until turned off when null.</summary>
    public void QuietFor(TimeSpan? duration)
    {
        AppHost.Current.Settings.QuietUntil = duration is { } d ? DateTime.Now + d : QuietMode.Indefinitely;
        AppHost.Current.SaveSettings();
        Evaluate();
    }

    public void EndManual()
    {
        AppHost.Current.Settings.QuietUntil = null;
        AppHost.Current.SaveSettings();
        Evaluate();
    }

    public void ToggleManual()
    {
        if (IsManual) EndManual();
        else QuietFor(null);
    }

    public void Dispose() => _timer.Stop();
}
