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

    /// <summary>
    /// Sandbox walkthrough: a monitor-sized picture of DeskVault's own desktop windows (boxes, notes, launchpad, dock and
    /// its pop-ups; the dashboard too when asked) at their places on screen, over a wallpaper gradient. Rendered from
    /// DeskVault's visuals, not captured from the screen, so nothing else on the computer can appear in it.
    /// </summary>
    /// <remarks>
    /// The dock's wave lives in render transforms that a VisualBrush snapshot can miss, so the dock is taken as Windows
    /// composes it (PrintWindow of that one window): for a moment its transparent background becomes the matching crop
    /// of the same wallpaper, so it fits in seamlessly. Everything else is rendered from its visuals.
    /// </remarks>
    public static void CaptureComposite(string name, bool includeDashboard = false)
    {
        if (TargetFolder == null) return;
        var monitor = AppHost.Current.Dock?.Window?.Monitor ?? Win32.DesktopLayerHelper.PrimaryMonitor();
        if (monitor == null) return;
        var scale = monitor.DpiScale > 0 ? monitor.DpiScale : 1;
        var size = new Size(monitor.Bounds.Width / scale, monitor.Bounds.Height / scale);
        var wallVisual = new DrawingVisual();
        using (var dc = wallVisual.RenderOpen())
        {
            var wallpaper = new RadialGradientBrush(Color.FromRgb(0x2B, 0x6C, 0xF0), Color.FromRgb(0x06, 0x12, 0x33))
            {
                Center = new Point(0.62, 0.38),
                GradientOrigin = new Point(0.62, 0.38),
                RadiusX = 0.85,
                RadiusY = 0.95,
            };
            dc.DrawRectangle(wallpaper, null, new Rect(size));
        }
        var wall = new RenderTargetBitmap((int)Math.Round(monitor.Bounds.Width), (int)Math.Round(monitor.Bounds.Height), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        wall.Render(wallVisual);
        wall.Freeze();

        static int Rank(Window w) => w switch
        {
            Views.LaunchpadWindow or Views.DashboardWindow => 1,
            Views.DockWindow => 2,
            Views.DockStackPopup or Views.DockPreviewWindow or Views.DockFanPopup or Views.DockWeatherPopup or Views.TopBarWindow => 3,
            Views.GenieOverlayWindow => 4,
            _ => 0,
        };
        var windows = Application.Current.Windows.OfType<Window>()
            .Where(w => w.IsVisible && w.ActualWidth >= 4 && w.ActualHeight >= 4)
            .Where(w => w is Views.ShelfBoxWindow or Views.StickyNoteWindow or Views.LaunchpadWindow or Views.DockWindow or Views.DockStackPopup or Views.DockPreviewWindow or Views.DockFanPopup or Views.GenieOverlayWindow or Views.DockWeatherPopup or Views.TopBarWindow
                        || includeDashboard && w is Views.DashboardWindow)
            .OrderBy(Rank)
            .ToList();
        Rect Place(Window w)
        {
            var b = Win32.DesktopLayerHelper.GetWindowBounds(new System.Windows.Interop.WindowInteropHelper(w).Handle);
            return new Rect((b.X - monitor.Bounds.X) / scale, (b.Y - monitor.Bounds.Y) / scale, b.Width / scale, b.Height / scale);
        }
        BitmapSource Layer(BitmapSource baseImage, IEnumerable<Window> layer, BitmapSource? dockImage, Rect dockAt)
        {
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawImage(baseImage, new Rect(size));
                if (dockImage != null) dc.DrawImage(dockImage, dockAt);
                foreach (var w in layer)
                {
                    var at = Place(w);
                    if (at.Right <= 0 || at.Bottom <= 0 || at.Left >= size.Width || at.Top >= size.Height) continue;
                    dc.DrawRectangle(new VisualBrush(w) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null,
                        new Rect(at.X, at.Y, w.ActualWidth, w.ActualHeight));
                }
            }
            var rtb = new RenderTargetBitmap((int)Math.Round(monitor.Bounds.Width), (int)Math.Round(monitor.Bounds.Height), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        // Everything below the dock (wallpaper, boxes, notes, launchpad), then the dock, then its pop-ups.
        var under = Layer(wall, windows.Where(w => Rank(w) < 2), null, default);
        var above = windows.Where(w => Rank(w) > 2).ToList();
        var dock = windows.OfType<Views.DockWindow>().FirstOrDefault();
        if (dock == null)
        {
            Save(Layer(under, above, null, default), Path.Combine(TargetFolder, name + ".png"));
            return;
        }
        var original = dock.Background;
        var dockAt = Place(dock);
        dock.Background = new ImageBrush(under) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = dockAt, Stretch = Stretch.Fill };
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            var shot = Win32.WindowSnapshot.Capture(new System.Windows.Interop.WindowInteropHelper(dock).Handle);
            dock.Background = original;
            BitmapSource? image = shot is { } s ? BitmapSource.Create(s.Width, s.Height, 96 * scale, 96 * scale, PixelFormats.Bgr32, null, s.Pixels, s.Width * 4) : null;
            Save(Layer(under, above, image, dockAt), Path.Combine(TargetFolder!, name + ".png"));
        };
        timer.Start();
    }

    /// <summary>Sandbox walkthrough: one window, saved under <paramref name="name"/>.</summary>
    public static void CaptureWindow(Window w, string name)
    {
        if (TargetFolder == null || !w.IsVisible) return;
        var dpi = VisualTreeHelper.GetDpi(w);
        var rtb = new RenderTargetBitmap((int)Math.Ceiling(w.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(w.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        var dv = new DrawingVisual();
        using (var ctx = dv.RenderOpen())
        {
            var bg = w.Background is SolidColorBrush { Color.A: > 0 } ? w.Background : Brushes.White;
            ctx.DrawRectangle(bg, null, new Rect(0, 0, w.ActualWidth, w.ActualHeight));
            ctx.DrawRectangle(new VisualBrush(w) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top },
                null, new Rect(0, 0, w.ActualWidth, w.ActualHeight));
        }
        rtb.Render(dv);
        Save(rtb, Path.Combine(TargetFolder, name + ".png"));
    }

    private static void Save(BitmapSource bitmap, string file)
    {
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bitmap));
        using var fs = File.Create(file);
        enc.Save(fs);
    }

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
