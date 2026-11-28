using System.Collections.Concurrent;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Win32;

namespace DeskVault.App.Services;

/// <summary>
/// Shell icons extracted on a dedicated STA worker, cached in memory and as PNG files under
/// %LocalAppData%\DeskVault\iconcache (keyed by path, size and last-write time).
/// </summary>
public sealed class IconService : IDisposable
{
    private readonly BlockingCollection<(string Key, string Path, int Size, bool Thumb, Action<ImageSource?> Done)> _queue = new();
    private readonly ConcurrentDictionary<string, ImageSource> _memory = new(StringComparer.OrdinalIgnoreCase);
    private readonly Thread _worker;

    /// <summary>Last known Recycle Bin state (empty / full icon); updated by the shelf window manager.</summary>
    public static bool RecycleBinFull { get; set; }

    public IconService()
    {
        _worker = new Thread(Run) { IsBackground = true, Name = "DeskVault icon worker" };
        _worker.SetApartmentState(ApartmentState.STA);
        _worker.Start();
    }

    /// <summary>Requests an icon; <paramref name="done"/> runs on the UI thread.</summary>
    public void Request(string path, int sizePx, Action<ImageSource?> done, bool thumbnail = false)
    {
        var key = MemoryKey(path, sizePx, thumbnail);
        if (_memory.TryGetValue(key, out var cached))
        {
            done(cached);
            return;
        }
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null) return;
        if (_queue.IsAddingCompleted) return;
        _queue.Add((key, path, sizePx, thumbnail, img => dispatcher.BeginInvoke(() => done(img))));
    }

    /// <summary>Forgets every cached icon (the "refresh all icons" command).</summary>
    public void InvalidateAll() => _memory.Clear();

    public void Invalidate(string path)
    {
        foreach (var k in _memory.Keys.Where(k => k.StartsWith(path + "|", StringComparison.OrdinalIgnoreCase)).ToList())
            _memory.TryRemove(k, out _);
    }

    private static string MemoryKey(string path, int size, bool thumb) =>
        VirtualItems.KindOf(path) == ShelfItemKind.RecycleBin
            ? $"{path}|{size}|{(RecycleBinFull ? "full" : "empty")}"
            : $"{path}|{size}|{(thumb ? 1 : 0)}";

    private void Run()
    {
        foreach (var job in _queue.GetConsumingEnumerable())
        {
            ImageSource? img = null;
            try
            {
                if (_memory.TryGetValue(job.Key, out var cached)) img = cached;
                else
                {
                    img = VirtualItems.IsVirtual(job.Path)
                        ? ExtractVirtual(job.Path, job.Size, job.Key.EndsWith("|full", StringComparison.Ordinal))
                        : LoadFromDisk(job.Path, job.Size, job.Thumb) ?? Extract(job.Path, job.Size, job.Thumb);
                    if (img != null) _memory[job.Key] = img;
                }
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Icon extraction failed: " + job.Path, ex);
            }
            job.Done(img);
        }
    }

    private static string? DiskKey(string path, int size, bool thumb)
    {
        try
        {
            DateTime stamp;
            if (File.Exists(path)) stamp = File.GetLastWriteTimeUtc(path);
            else if (Directory.Exists(path)) stamp = Directory.GetCreationTimeUtc(path);
            else return null;
            var raw = $"{path.ToLowerInvariant()}|{size}|{thumb}|{stamp.Ticks}";
            return Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(raw)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static ImageSource? LoadFromDisk(string path, int size, bool thumb)
    {
        var key = DiskKey(path, size, thumb);
        if (key == null) return null;
        var file = Path.Combine(DataPaths.IconCacheDir, key + ".png");
        if (!File.Exists(file)) return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(file);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException)
        {
            return null;
        }
    }

    /// <summary>Recycle Bin (empty / full) and This PC: the shell's own icons, never cached on disk.</summary>
    private static ImageSource? ExtractVirtual(string path, int size, bool full)
    {
        var px = VirtualShellItems.GetIcon(VirtualItems.KindOf(path), full, size);
        if (px == null) return null;
        var src = BitmapSource.Create(px.Width, px.Height, 96, 96, PixelFormats.Pbgra32, null, px.Pixels, px.Stride);
        src.Freeze();
        return src;
    }

    private static ImageSource? Extract(string path, int size, bool thumb)
    {
        var px = ShellIconExtractor.GetIcon(path, size, thumb);
        if (px == null) return null;
        var src = BitmapSource.Create(px.Width, px.Height, 96, 96, PixelFormats.Pbgra32, null, px.Pixels, px.Stride);
        src.Freeze();
        var key = DiskKey(path, size, thumb);
        if (key != null)
        {
            try
            {
                var file = Path.Combine(DataPaths.IconCacheDir, key + ".png");
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(src));
                using var fs = File.Create(file);
                enc.Save(fs);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLogger.Warn("Icon cache write failed", ex);
            }
        }
        return src;
    }

    public void Dispose() => _queue.CompleteAdding();
}
