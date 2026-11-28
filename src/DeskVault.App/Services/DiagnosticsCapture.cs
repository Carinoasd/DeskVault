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

    public static bool TryParse(IReadOnlyList<string> args)
    {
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
        var queue = new Queue<(string Name, Action Step)>(Steps);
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
                var bg = w.Background is SolidColorBrush { Color.A: > 0 } ? w.Background : Brushes.White;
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
    }
}
