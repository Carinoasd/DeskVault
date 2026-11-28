using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DeskVault.Core.Backup;
using DeskVault.Core.Clipboard;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Win32;

namespace DeskVault.App.Services;

/// <summary>
/// Clipboard history for the drop shelf ("mini Ditto"). The listener is attached only while the feature is on;
/// pausing stops all reading. Private content (password managers, "not in history") is skipped before any data is
/// read. Text and pinned snippets live in SQLite; images are kept as compressed PNGs in the clip cache, which is
/// trimmed together with the history. Sandboxed runs never listen to the real clipboard.
/// </summary>
public sealed class ClipboardHistoryService : IDisposable
{
    private const int MaxImageEdge = 1920;
    private readonly MessageWindow _window;
    private readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private ClipboardMonitor? _monitor;
    private int _retries;
    private uint _ownSequence;

    public ClipboardHistoryService(MessageWindow window)
    {
        _window = window;
        window.AddHandler((msg, _, _) => _monitor?.ProcessMessage(msg) ?? false);
        _settle.Tick += (_, _) => ReadNow();
        AppHost.Current.SettingsChanged += OnSettingsChanged;
    }

    /// <summary>Real clipboard access: off in sandboxed runs (tests and screenshots) unless explicitly allowed.</summary>
    private static bool MayListen =>
        !DataPaths.IsSandboxed || Environment.GetEnvironmentVariable("DESKVAULT_SANDBOX_CLIPBOARD") == "1";

    public bool IsListening => _monitor?.IsActive == true;

    public void Start()
    {
        CleanCache();
        Apply();
    }

    private void OnSettingsChanged(object? sender, EventArgs e) => Apply();

    private void Apply()
    {
        var s = AppHost.Current.Settings;
        var want = s.ClipboardHistoryEnabled && MayListen;
        if (want && _monitor == null)
        {
            _monitor = new ClipboardMonitor(_window.Handle);
            _monitor.Changed += OnClipboardChanged;
        }
        else if (!want && _monitor != null)
        {
            _monitor.Dispose();
            _monitor = null;
            _settle.Stop();
        }
    }

    private void OnClipboardChanged(object? sender, EventArgs e)
    {
        // Paused: the clipboard is not even opened.
        if (AppHost.Current.Settings.ClipboardPaused) return;
        _retries = 0;
        _settle.Stop();
        _settle.Start();
    }

    /// <summary>Reads once the owner has finished writing every format (short settle delay, a few retries when busy).</summary>
    private void ReadNow()
    {
        _settle.Stop();
        var s = AppHost.Current.Settings;
        if (_monitor == null || s.ClipboardPaused || !s.ClipboardHistoryEnabled) return;
        if (ClipboardMonitor.SequenceNumber == _ownSequence) return;
        var snapshot = _monitor.TryRead(s.ClipboardCaptureImages);
        if (snapshot == null)
        {
            if (++_retries < 5) _settle.Start();
            return;
        }
        if (snapshot.Sequence == _ownSequence) return;
        try
        {
            Record(snapshot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or Microsoft.Data.Sqlite.SqliteException)
        {
            AppLogger.Warn("Clipboard history could not record an entry", ex);
        }
    }

    private void Record(ClipboardSnapshot snapshot)
    {
        if (snapshot.Skipped == ClipSkipReason.PrivateFormat || snapshot.Skipped == ClipSkipReason.ExcludedFromHistory)
        {
            // Only the fact is logged, never the content.
            AppLogger.Info("Clipboard history: private content skipped");
            return;
        }
        if (snapshot.Skipped != ClipSkipReason.None) return;
        if (snapshot.Text != null) AddText(snapshot.Text);
        else if (snapshot.Dib != null) AddImage(snapshot.Dib);
    }

    private static int MaxItems => ClipboardPolicy.ClampMaxItems(AppHost.Current.Settings.ClipboardMaxItems);

    public void AddText(string text)
    {
        var entry = new ClipEntry { Kind = ClipKind.Text, Text = text, Hash = ClipboardPolicy.HashText(text) };
        var (_, removed) = AppHost.Current.Repository.AddClip(entry, MaxItems);
        DeleteImages(removed);
    }

    private void AddImage(byte[] dib)
    {
        var bitmap = DecodeDib(dib);
        if (bitmap == null) return;
        AddImage(bitmap);
    }

    /// <summary>Stores an image (scaled to at most 1920 px, PNG) and records it.</summary>
    public void AddImage(BitmapSource bitmap)
    {
        var source = Downscale(bitmap);
        var stride = source.PixelWidth * 4;
        var pixels = new byte[stride * source.PixelHeight];
        source.CopyPixels(pixels, stride, 0);
        var hash = ClipboardPolicy.HashImage(pixels, source.PixelWidth, source.PixelHeight);
        var file = ClipboardPolicy.ImageFileName(hash);
        var target = Path.Combine(DataPaths.ClipCacheDir, file);
        if (!File.Exists(target))
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var fs = File.Create(target);
            encoder.Save(fs);
        }
        var entry = new ClipEntry { Kind = ClipKind.Image, ImageFile = file, ImageWidth = source.PixelWidth, ImageHeight = source.PixelHeight, Hash = hash };
        var (_, removed) = AppHost.Current.Repository.AddClip(entry, MaxItems);
        DeleteImages(removed);
    }

    /// <summary>CF_DIB / CF_DIBV5 → bitmap (a BITMAPFILEHEADER is prepended for the BMP decoder).</summary>
    private static BitmapSource? DecodeDib(byte[] dib)
    {
        try
        {
            if (dib.Length < 40) return null;
            var headerSize = BitConverter.ToInt32(dib, 0);
            var bitCount = BitConverter.ToInt16(dib, 14);
            var compression = BitConverter.ToInt32(dib, 16);
            var colorsUsed = BitConverter.ToInt32(dib, 32);
            var colors = colorsUsed != 0 ? colorsUsed : bitCount <= 8 ? 1 << bitCount : 0;
            var masks = compression == 3 && headerSize == 40 ? 12 : 0;
            var offset = 14 + headerSize + masks + colors * 4;
            var file = new byte[14 + dib.Length];
            file[0] = (byte)'B';
            file[1] = (byte)'M';
            BitConverter.GetBytes(file.Length).CopyTo(file, 2);
            BitConverter.GetBytes(offset).CopyTo(file, 10);
            dib.CopyTo(file, 14);
            var decoder = new BmpBitmapDecoder(new MemoryStream(file), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            BitmapSource frame = decoder.Frames[0];
            frame = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            // Screenshots often carry an all-zero alpha channel: keep them opaque.
            var stride = frame.PixelWidth * 4;
            var pixels = new byte[stride * frame.PixelHeight];
            frame.CopyPixels(pixels, stride, 0);
            var anyAlpha = false;
            for (var i = 3; i < pixels.Length; i += 4)
                if (pixels[i] != 0) { anyAlpha = true; break; }
            if (!anyAlpha)
                for (var i = 3; i < pixels.Length; i += 4) pixels[i] = 255;
            var result = BitmapSource.Create(frame.PixelWidth, frame.PixelHeight, 96, 96, PixelFormats.Bgra32, null, pixels, stride);
            result.Freeze();
            return result;
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException or ArgumentException or InvalidOperationException or OverflowException)
        {
            AppLogger.Warn("Clipboard image could not be decoded", ex);
            return null;
        }
    }

    private static BitmapSource Downscale(BitmapSource source)
    {
        BitmapSource bgra = source.Format == PixelFormats.Bgra32 ? source : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var edge = Math.Max(bgra.PixelWidth, bgra.PixelHeight);
        if (edge <= MaxImageEdge) return bgra;
        var scale = (double)MaxImageEdge / edge;
        var scaled = new TransformedBitmap(bgra, new ScaleTransform(scale, scale));
        scaled.Freeze();
        return scaled;
    }

    /// <summary>Writes an entry back to the clipboard: text as plain Unicode text, images as a bitmap.</summary>
    public bool CopyBack(ClipEntry entry)
    {
        try
        {
            if (entry.Kind == ClipKind.Text && entry.Text != null)
            {
                var seq = _monitor?.WriteText(entry.Text) ?? 0;
                if (seq == 0)
                {
                    Clipboard.SetText(entry.Text, TextDataFormat.UnicodeText);
                    seq = ClipboardMonitor.SequenceNumber;
                }
                _ownSequence = seq;
            }
            else if (entry.ImageFile != null && FullBackup.IsSafeClipName(entry.ImageFile))
            {
                var file = Path.Combine(DataPaths.ClipCacheDir, entry.ImageFile);
                if (!File.Exists(file)) return false;
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(file);
                bmp.EndInit();
                bmp.Freeze();
                Clipboard.SetImage(bmp);
                _ownSequence = ClipboardMonitor.SequenceNumber;
            }
            else
            {
                return false;
            }
            AppHost.Current.Repository.TouchClip(entry.Id);
            return true;
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or IOException or NotSupportedException)
        {
            AppLogger.Warn("Clipboard busy", ex);
            return false;
        }
    }

    public void SetPaused(bool paused)
    {
        AppHost.Current.Settings.ClipboardPaused = paused;
        AppHost.Current.SaveSettings();
    }

    public void ClearUnpinned() => DeleteImages(AppHost.Current.Repository.ClearUnpinnedClips());

    /// <summary>Applies a lower limit at once (and deletes the images of the entries that went).</summary>
    public void Prune() => DeleteImages(AppHost.Current.Repository.PruneClips(MaxItems));

    public void Delete(ClipEntry entry)
    {
        if (AppHost.Current.Repository.DeleteClip(entry.Id) is { } image) DeleteImages(new[] { image });
    }

    /// <summary>Removes image files no entry refers to any more (only plain names inside the clip cache).</summary>
    private static void DeleteImages(IEnumerable<string> files)
    {
        var list = files.ToList();
        if (list.Count == 0) return;
        var stillUsed = AppHost.Current.Repository.GetClipImageFiles();
        foreach (var f in list.Where(f => FullBackup.IsSafeClipName(f) && !stillUsed.Contains(f)))
        {
            try
            {
                File.Delete(Path.Combine(DataPaths.ClipCacheDir, f));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppLogger.Warn("Clip cache cleanup failed: " + f, ex);
            }
        }
    }

    /// <summary>Start-up: deletes cached images that no history entry refers to.</summary>
    private static void CleanCache()
    {
        try
        {
            var used = AppHost.Current.Repository.GetClipImageFiles();
            foreach (var f in Directory.EnumerateFiles(DataPaths.ClipCacheDir, "*.png"))
                if (!used.Contains(Path.GetFileName(f))) File.Delete(f);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLogger.Warn("Clip cache cleanup failed", ex);
        }
    }

    public void Dispose()
    {
        AppHost.Current.SettingsChanged -= OnSettingsChanged;
        _settle.Stop();
        _monitor?.Dispose();
        _monitor = null;
    }
}
