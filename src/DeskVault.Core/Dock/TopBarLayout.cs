using DeskVault.Core.Models;

namespace DeskVault.Core.Dock;

/// <summary>
/// The optional top bar (off by default): its height, when it is on screen in each visibility mode, the strip along the
/// top edge that calls it back, and the program name it shows. Pure decisions; no Windows calls.
/// </summary>
public static class TopBarLayout
{
    /// <summary>Height in DIP.</summary>
    public const double Height = 28;

    /// <summary>The reveal strip leaves the corners free: a maximised window's close button sits there.</summary>
    public const double CornerGap = 72;

    public const double StripThickness = 2;

    public const int MaxNameLength = 48;

    /// <summary>Only "always show" takes room from maximised windows (they then start below the bar).</summary>
    public static bool ReservesSpace(TopBarVisibility mode) => mode == TopBarVisibility.AlwaysShow;

    /// <summary>
    /// Whether the bar is on screen: never while a full-screen game, video or presentation is in front
    /// (<paramref name="quiet"/>, see <see cref="StepsAsideForQuiet"/>); always in "always show"; when called back (the
    /// pointer at the top edge, or on the bar or its menu) in "auto-hide"; and in "hide when maximised" unless the
    /// active window on that monitor is maximised and it was not called back.
    /// </summary>
    public static bool IsShown(TopBarVisibility mode, bool quiet, bool maximizedOnMonitor, bool revealed)
    {
        if (quiet) return false;
        return mode switch
        {
            TopBarVisibility.AutoHide => revealed,
            TopBarVisibility.HideWhenMaximized => revealed || !maximizedOnMonitor,
            _ => true,
        };
    }

    /// <summary>
    /// The quiet that sends the bar away (the <c>quiet</c> of <see cref="IsShown"/>): a full-screen game, video or
    /// presentation, seen by automatic quiet or reported by Windows. Quiet mode turned on by hand keeps the bar on
    /// screen, its moon lit, so the same click turns it off again.
    /// </summary>
    public static bool StepsAsideForQuiet(QuietReason automaticReason, bool fullScreenApp) =>
        fullScreenApp || automaticReason is QuietReason.FullScreen or QuietReason.Presentation;

    /// <summary>Whether the reveal strip is out: the bar is away, it can be called back, and nothing is full screen.</summary>
    public static bool ArmsStrip(TopBarVisibility mode, bool quiet, bool shown) => !quiet && !shown && mode != TopBarVisibility.AlwaysShow;

    /// <summary>The bar's rectangle (physical pixels) along the top of a monitor.</summary>
    public static PixelRect BarRect(PixelRect monitor, double dpi) => new(monitor.X, monitor.Y, monitor.Width, Math.Round(Height * Scale(dpi)));

    /// <summary>The 2 DIP strip along the top edge that reveals the bar, without the corners.</summary>
    public static PixelRect RevealStrip(PixelRect monitor, double dpi)
    {
        var gap = Math.Round(CornerGap * Scale(dpi));
        var width = Math.Max(0, monitor.Width - 2 * gap);
        return new PixelRect(monitor.X + gap, monitor.Y, width, Math.Max(1, Math.Round(StripThickness * Scale(dpi))));
    }

    /// <summary>
    /// A program's name as people know it: the description in its version information ("Google Chrome", "記事本"),
    /// else its product name, else its file name; at most <see cref="MaxNameLength"/> characters.
    /// </summary>
    public static string AppName(string? description, string? product, string? exePath)
    {
        static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        var name = Clean(description) ?? Clean(product);
        if (name == null && !string.IsNullOrWhiteSpace(exePath)) name = Path.GetFileNameWithoutExtension(exePath.TrimEnd('\\', '/'));
        if (string.IsNullOrEmpty(name)) return "";
        return name.Length > MaxNameLength ? name[..MaxNameLength].TrimEnd() + "…" : name;
    }

    private static double Scale(double dpi) => dpi > 0 && double.IsFinite(dpi) ? dpi : 1;
}
