using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DeskVault.Core.Infrastructure;

namespace DeskVault.App.Services;

/// <summary>
/// Diagnostics switch <c>--capture &lt;folder&gt;</c>: renders every visible DeskVault window to PNG
/// (optionally after running scripted steps) and exits. Used for visual QA without screen capture.
/// </summary>
public static class DiagnosticsCapture
{
    public static string? TargetFolder { get; private set; }

    /// <summary>Extra steps (e.g. open the dashboard on each page) executed before the final capture.</summary>
    public static readonly List<(string Name, Action Step)> Steps = new();

    /// <summary><c>--only a,b</c>: runs just the named steps (a quick check of one area instead of the whole walkthrough).</summary>
    public static HashSet<string>? OnlySteps { get; private set; }

    public static bool TryParse(IReadOnlyList<string> args)
    {
        for (var i = 0; i < args.Count - 1; i++)
            if (string.Equals(args[i], "--only", StringComparison.OrdinalIgnoreCase))
                OnlySteps = args[i + 1].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
        for (var i = 0; i < args.Count - 1; i++)
        {
            if (string.Equals(args[i], "--capture", StringComparison.OrdinalIgnoreCase))
            {
                TargetFolder = args[i + 1];
                Directory.CreateDirectory(TargetFolder);
                return true;
            }
        }
        return false;
    }

    public static void Schedule(Dispatcher dispatcher)
    {
        if (TargetFolder == null) return;
        var queue = new Queue<(string Name, Action Step)>(Steps.Where(s => OnlySteps == null || OnlySteps.Contains(s.Name)));
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2.5) };
        timer.Tick += (_, _) =>
        {
            try
            {
                if (queue.Count > 0)
                {
                    var (name, step) = queue.Dequeue();
                    CaptureAll("before_" + name);
                    step();
                    return;
                }
                CaptureAll("final");
            }
            catch (Exception ex)
            {
                AppLogger.Error("Capture failed", ex);
            }
            if (queue.Count == 0)
            {
                timer.Stop();
                App.ExitApplication();
            }
        };
        timer.Start();
    }

    private static Brush DockBackdrop()
    {
        var b = new LinearGradientBrush(Color.FromRgb(0x0B, 0x1E, 0x4D), Color.FromRgb(0x1B, 0x5F, 0xD6), 70);
        b.Freeze();
        return b;
    }

    public static void CaptureAll(string prefix)
    {
        if (TargetFolder == null) return;
        var i = 0;
        foreach (Window w in Application.Current.Windows)
        {
            if (!w.IsVisible || w.ActualWidth < 2 || w.ActualHeight < 2) continue;
            var visual = w.Content as Visual ?? w;
            var dpi = VisualTreeHelper.GetDpi(w);
            var width = (int)Math.Ceiling(w.ActualWidth * dpi.DpiScaleX);
            var height = (int)Math.Ceiling(w.ActualHeight * dpi.DpiScaleY);
            var rtb = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            var dv = new DrawingVisual();
            using (var ctx = dv.RenderOpen())
            {
                // The dock is transparent around its capsule: shown over a wallpaper-like gradient instead of white.
                Brush bg = w is Views.DockWindow or Views.DockStackPopup ? DockBackdrop() : w.Background is SolidColorBrush { Color.A: > 0 } ? w.Background : Brushes.White;
                ctx.DrawRectangle(bg, null, new Rect(0, 0, w.ActualWidth, w.ActualHeight));
                ctx.DrawRectangle(new VisualBrush(w) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
                    null, new Rect(0, 0, w.ActualWidth, w.ActualHeight));
            }
            rtb.Render(dv);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            var file = Path.Combine(TargetFolder, $"{prefix}_{i++:00}_{w.GetType().Name}.png");
            using var fs = File.Create(file);
            enc.Save(fs);
        }
        // Open context menus live in their own popup windows.
        foreach (PresentationSource source in PresentationSource.CurrentSources)
        {
            if (source.RootVisual is not FrameworkElement root || root is Window || !root.IsVisible || root.ActualWidth < 2 || root.ActualHeight < 2) continue;
            var dpi = VisualTreeHelper.GetDpi(root);
            var rtb = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(root.ActualHeight * dpi.DpiScaleY),
                dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            rtb.Render(root);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(Path.Combine(TargetFolder, $"{prefix}_{i++:00}_Popup.png"));
            enc.Save(fs);
        }
    }
}
