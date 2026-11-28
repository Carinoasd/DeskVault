using DeskVault.Core.Models;

namespace DeskVault.Core.Infrastructure;

/// <summary>
/// When DeskVault keeps quiet: the user turned it on (for an hour or until turned off), or — when automatic quiet is
/// on — Windows reports a full-screen application or presentation mode, or the foreground window covers its whole
/// monitor (a game, a video or a slide show in full screen).
/// </summary>
public static class QuietMode
{
    // SHQueryUserNotificationState (QUERY_USER_NOTIFICATION_STATE).
    public const int NotPresent = 1;
    public const int Busy = 2;
    public const int Direct3DFullScreen = 3;
    public const int PresentationMode = 4;
    public const int AcceptsNotifications = 5;
    public const int QuietTime = 6;
    public const int App = 7;

    /// <summary>Value stored in the settings for "until turned off".</summary>
    public static readonly DateTime Indefinitely = DateTime.MaxValue;

    /// <remarks>
    /// <see cref="App"/> ("a Windows Store app is running") is not treated as full screen: it does not say that the app
    /// covers the screen, and a packaged app in a normal window must not silence DeskVault.
    /// </remarks>
    public static QuietReason Decide(DateTime now, DateTime? manualUntil, bool automatic, int notificationState, bool foregroundCoversMonitor)
    {
        if (manualUntil is { } until && until > now) return QuietReason.Manual;
        if (!automatic) return QuietReason.None;
        if (notificationState == PresentationMode) return QuietReason.Presentation;
        if (notificationState is Busy or Direct3DFullScreen || foregroundCoversMonitor) return QuietReason.FullScreen;
        return QuietReason.None;
    }

    /// <summary>
    /// A full-screen window: not maximised, without a title bar, and covering its whole monitor (games, videos, slide
    /// shows and browsers in full screen). A maximised window can reach every edge too — an auto-hide taskbar leaves
    /// it the whole monitor and its invisible resize borders reach past the edges — so it never counts, and neither
    /// does a window with a title bar.
    /// </summary>
    public static bool IsFullScreenWindow(PixelRect window, PixelRect monitor, bool maximised, bool hasTitleBar) =>
        !maximised && !hasTitleBar && monitor.Width > 0 && monitor.Height > 0
        && window.Left <= monitor.Left && window.Top <= monitor.Top && window.Right >= monitor.Right && window.Bottom >= monitor.Bottom;
}
