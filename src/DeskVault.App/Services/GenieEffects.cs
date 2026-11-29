using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskVault.Core.Dock;
using DeskVault.Core.Infrastructure;
using DeskVault.Win32;

namespace DeskVault.App.Services;

/// <summary>
/// Pictures for the genie animation and the dock's minimised area, all in memory: a captured window as a frozen
/// bitmap, the glass card with the program's icon when there is no picture, and the small thumbnail kept while the
/// window stays minimised. Nothing here touches the disk.
/// </summary>
public static class GenieEffects
{
    /// <summary>Longest side of a captured window for the animation (a transient picture, gone after 280 ms).</summary>
    public const int AnimationSize = 1280;

    /// <summary>Longest side of the thumbnail kept for a minimised window (its tile and its restore animation).</summary>
    public const int ThumbnailSize = 400;

    /// <summary>A capture as a frozen bitmap (the alpha byte is ignored: PrintWindow leaves it undefined).</summary>
    public static BitmapSource ToBitmap(GenieFrame frame)
    {
        var bitmap = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgr32, null, frame.Pixels, frame.Width * 4);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>A copy of <paramref name="picture"/> no larger than <see cref="ThumbnailSize"/> (its own pixels: the big picture can go).</summary>
    public static BitmapSource Thumbnail(BitmapSource picture)
    {
        var (w, h) = GenieFrameCheck.FitWithin(picture.PixelWidth, picture.PixelHeight, ThumbnailSize);
        BitmapSource source = picture;
        if (w != picture.PixelWidth || h != picture.PixelHeight)
            source = new TransformedBitmap(picture, new ScaleTransform((double)w / picture.PixelWidth, (double)h / picture.PixelHeight));
        var copy = new WriteableBitmap(source);
        copy.Freeze();
        return copy;
    }

    /// <summary>
    /// The stand-in when a window cannot be pictured (a hung program, protected video): a frosted card in the window's
    /// proportions with the program's icon in the middle.
    /// </summary>
    public static BitmapSource GlassCard(ImageSource? icon, double width, double height, bool dark)
    {
        var aspect = width > 0 && height > 0 ? width / height : 1.6;
        var w = 360.0;
        var h = Math.Clamp(w / aspect, 120, 720);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRoundedRectangle(DockTheme.Brush("Genie.Card", dark), new Pen(DockTheme.Brush("Genie.CardBorder", dark), 2), new Rect(1, 1, w - 2, h - 2), 18, 18);
            dc.DrawRectangle(DockTheme.Brush("Genie.CardBar", dark), null, new Rect(1, 1, w - 2, 30));
            if (icon != null)
            {
                var size = Math.Min(96, h * 0.45);
                dc.DrawImage(icon, new Rect((w - size) / 2, (h - size) / 2 + 12, size, size));
            }
        }
        var bitmap = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}

/// <summary>
/// Thumbnails of windows minimised from the dock, in memory only, for the tiles of the dock's minimised area and their
/// restore animation. A thumbnail goes as soon as its window is restored or closed (or after a short grace period if
/// its program never minimised it), when the dock stops, and on exit (registered with <see cref="ExitResources"/>
/// while any is kept).
/// </summary>
public static class MinimizedThumbnails
{
    private static readonly TimeSpan Grace = TimeSpan.FromSeconds(2);
    private static readonly Dictionary<IntPtr, (BitmapSource Picture, DateTime Added)> Items = new();
    private static IDisposable? _exitToken;

    public static int Count => Items.Count;

    public static void Set(IntPtr hwnd, BitmapSource thumbnail)
    {
        Items[hwnd] = (thumbnail, DateTime.UtcNow);
        _exitToken ??= ExitResources.Shared.Register("Dock minimised-window thumbnails", ReleaseOnExit);
    }

    public static BitmapSource? TryGet(IntPtr hwnd) => Items.TryGetValue(hwnd, out var item) ? item.Picture : null;

    public static void Remove(IntPtr hwnd)
    {
        Items.Remove(hwnd);
        if (Items.Count == 0) ReleaseToken();
    }

    /// <summary>Keeps only the windows minimised now (and ones minimised from the dock a moment ago).</summary>
    public static void Prune(IEnumerable<IntPtr> minimized)
    {
        if (Items.Count == 0) return;
        var keep = minimized.ToHashSet();
        var now = DateTime.UtcNow;
        foreach (var hwnd in Items.Where(kv => !keep.Contains(kv.Key) && now - kv.Value.Added > Grace).Select(kv => kv.Key).ToList())
            Items.Remove(hwnd);
        if (Items.Count == 0) ReleaseToken();
    }

    public static void Clear()
    {
        Items.Clear();
        ReleaseToken();
    }

    private static void ReleaseToken()
    {
        var token = _exitToken;
        _exitToken = null;
        token?.Dispose();
    }

    private static void ReleaseOnExit()
    {
        _exitToken = null;
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess()) Items.Clear();
        else dispatcher.BeginInvoke(Items.Clear);
    }
}
