using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DeskVault.App.Services;
using DeskVault.Core.Cleaners;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Preview;
using DeskVault.Win32;

namespace DeskVault.App.Views;

/// <summary>
/// Space-bar quick preview ("mini QuickLook"): images decoded at a bounded width, the first 256 KB of text and code
/// read-only, and for any other file or folder its icon, type, location, size and an on-demand SHA-256.
/// Space or Esc closes it; the arrow keys step through the neighbouring entries.
/// </summary>
public partial class QuickPreviewWindow
{
    private IReadOnlyList<string> _paths = Array.Empty<string>();
    private int _index;
    private int _generation;
    private CancellationTokenSource? _work;
    private TextPreview? _text;
    private Action? _closed;
    private bool _closing;

    public QuickPreviewWindow()
    {
        InitializeComponent();
    }

    public static QuickPreviewWindow? Current { get; private set; }

    public string? CurrentPath => _index >= 0 && _index < _paths.Count ? _paths[_index] : null;

    /// <summary>Shows <paramref name="paths"/>[<paramref name="index"/>] centred on the monitor under the cursor.</summary>
    public static void ShowFor(IReadOnlyList<string> paths, int index, Action? closed = null)
    {
        if (paths.Count == 0) return;
        var w = Current ?? new QuickPreviewWindow();
        Current = w;
        w._paths = paths;
        w._index = Math.Clamp(index, 0, paths.Count - 1);
        w._closed = closed;
        if (!w.IsVisible) w.Show();
        w.CenterOnCursorMonitor();
        w.Activate();
        w.Focus();
        w.Load();
    }

    public static bool IsOpen => Current?.IsVisible == true;

    public static void CloseCurrent() => Current?.ClosePreview();

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DesktopLayerHelper.ApplyToolWindowStyle(new WindowInteropHelper(this).Handle);
    }

    private void CenterOnCursorMonitor()
    {
        var cursor = DesktopLayerHelper.GetCursorPosition();
        var monitor = DesktopLayerHelper.MonitorFromPhysicalPoint(cursor.X, cursor.Y);
        if (monitor == null) return;
        var s = monitor.DpiScale;
        var w = Width * s;
        var h = Height * s;
        var area = monitor.WorkArea;
        var rect = new Core.Models.PixelRect(area.Left + (area.Width - w) / 2, area.Top + (area.Height - h) / 2, w, h);
        DesktopLayerHelper.SetWindowBounds(new WindowInteropHelper(this).Handle, rect, keepZOrder: false);
    }

    // ------------------------------------------------------------------ loading

    private void Load()
    {
        _work?.Cancel();
        _work = new CancellationTokenSource();
        var generation = ++_generation;
        var path = CurrentPath;
        if (path == null) return;
        _text = null;
        Actions.Children.Clear();
        ImageView.Source = null;
        ImageView.Visibility = Visibility.Collapsed;
        TextView.Visibility = Visibility.Collapsed;
        InfoView.Visibility = Visibility.Collapsed;
        TruncatedBanner.Visibility = Visibility.Collapsed;
        TitleText.Text = Core.Models.ShelfItem.DisplayNameFor(path);
        PositionText.Text = _paths.Count > 1 ? $"{_index + 1} / {_paths.Count}" : "";
        DetailText.Text = path;
        HeaderIcon.Source = null;
        AppHost.Current.Icons.Request(path, 32, img =>
        {
            if (generation == _generation) HeaderIcon.Source = img;
        });

        switch (PreviewClassifier.Classify(path))
        {
            case PreviewKind.Image:
                LoadImage(path, generation, _work.Token);
                break;
            case PreviewKind.Text:
                LoadText(path, generation, _work.Token);
                break;
            case PreviewKind.Folder:
            case PreviewKind.Other:
                ShowInfo(path, generation, _work.Token);
                break;
            default:
                ShowInfo(path, generation, _work.Token);
                break;
        }
    }

    private void LoadImage(string path, int generation, CancellationToken cancel)
    {
        Task.Run(() => DecodeImage(path), cancel).ContinueWith(t =>
        {
            if (generation != _generation) return;
            if (!t.IsCompletedSuccessfully || t.Result.Image == null)
            {
                ShowInfo(path, generation, cancel);
                return;
            }
            var (image, width, height) = t.Result;
            ImageView.Source = image;
            ImageView.Visibility = Visibility.Visible;
            DetailText.Text = $"{Loc.F("S.Preview.Resolution", width, height)}  ·  {SizeOf(path)}  ·  {path}";
            AddAction("S.Common.Open", () => ShellActions.Launch(path));
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    /// <summary>Decodes no wider than <see cref="PreviewClassifier.MaxImageDecodeWidth"/> (huge photos never load at full size).</summary>
    private static (ImageSource? Image, int Width, int Height) DecodeImage(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None);
            // Icons hold several sizes: the largest frame.
            var frame = decoder.Frames.OrderByDescending(f => f.PixelWidth).First();
            int width = frame.PixelWidth, height = frame.PixelHeight;
            // Absurd dimensions (decompression bombs) are never decoded: the info view is shown instead.
            if ((long)width * height > PreviewClassifier.MaxImagePixels) return (null, width, height);
            if (decoder is IconBitmapDecoder)
            {
                var icon = BitmapFrame.Create(frame);
                icon.Freeze();
                return (icon, width, height);
            }
            fs.Position = 0;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bmp.StreamSource = fs;
            // The longer side is limited (a very tall image is bounded by its height); the other side follows the aspect ratio.
            var (decodeWidth, decodeHeight) = PreviewClassifier.DecodeSize(width, height);
            if (decodeWidth > 0) bmp.DecodePixelWidth = decodeWidth;
            else if (decodeHeight > 0) bmp.DecodePixelHeight = decodeHeight;
            bmp.EndInit();
            bmp.Freeze();
            return (bmp, width, height);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or FileFormatException
                                       or InvalidOperationException or ArgumentException or OverflowException)
        {
            AppLogger.Warn("Image preview failed: " + path, ex);
            return (null, 0, 0);
        }
    }

    private void LoadText(string path, int generation, CancellationToken cancel)
    {
        Task.Run(() => PreviewClassifier.ReadText(path), cancel).ContinueWith(t =>
        {
            if (generation != _generation) return;
            if (!t.IsCompletedSuccessfully)
            {
                ShowInfo(path, generation, cancel);
                return;
            }
            _text = t.Result;
            TextContent.Text = _text.Text;
            TextContent.ScrollToHome();
            TextView.Visibility = Visibility.Visible;
            TruncatedBanner.Visibility = _text.Truncated ? Visibility.Visible : Visibility.Collapsed;
            DetailText.Text = $"{_text.EncodingName}  ·  {LargeFileScanner.FormatSize(_text.FileSize)}  ·  {path}";
            AddAction("S.Preview.CopyContent", CopyText);
            AddAction("S.Preview.OpenFile", () => ShellActions.Launch(path));
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void CopyText()
    {
        if (_text == null) return;
        try
        {
            Clipboard.SetText(_text.Text);
            ToastService.ShowInfo(Loc.T("S.Preview.Copied"), "");
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            AppLogger.Warn("Clipboard busy", ex);
        }
    }

    private void ShowInfo(string path, int generation, CancellationToken cancel)
    {
        InfoView.Visibility = Visibility.Visible;
        BigIcon.Source = null;
        var isFolder = Directory.Exists(path);
        AppHost.Current.Icons.Request(path, 256, img =>
        {
            if (generation == _generation) BigIcon.Source = img;
        }, thumbnail: !isFolder);
        InfoType.Text = isFolder ? Loc.T("S.Preview.Folder") : ShellIconExtractor.GetTypeName(path) is { Length: > 0 } type ? type : Path.GetExtension(path);
        InfoPath.Text = Path.GetDirectoryName(path.TrimEnd('\\')) ?? path;
        InfoHash.Text = "";
        InfoHashLabel.Visibility = isFolder ? Visibility.Collapsed : Visibility.Visible;
        InfoHash.Visibility = InfoHashLabel.Visibility;
        try
        {
            InfoModified.Text = (isFolder ? Directory.GetLastWriteTime(path) : File.GetLastWriteTime(path)).ToString("g");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            InfoModified.Text = "";
        }
        if (isFolder)
        {
            InfoSizeLabel.Text = Loc.T("S.Preview.Items");
            InfoSize.Text = "…";
            Task.Run(() => PreviewClassifier.CountEntries(path), cancel).ContinueWith(t =>
            {
                if (generation != _generation || !t.IsCompletedSuccessfully) return;
                InfoSize.Text = Loc.F("S.Common.ItemsCount", t.Result.Count + (t.Result.Capped ? "+" : ""));
            }, TaskScheduler.FromCurrentSynchronizationContext());
            AddAction("S.Common.Open", () => ShellActions.OpenFolder(path));
            return;
        }
        InfoSizeLabel.Text = Loc.T("S.Preview.Size");
        InfoSize.Text = SizeOf(path);
        AddAction("S.Preview.ComputeHash", () => ComputeHash(path, generation));
        AddAction("S.Common.Open", () => ShellActions.Launch(path));
    }

    private async void ComputeHash(string path, int generation)
    {
        var cancel = _work?.Token ?? CancellationToken.None;
        var progress = new Progress<double>(p =>
        {
            if (generation == _generation) InfoHash.Text = Loc.F("S.Preview.Hashing", (int)Math.Round(p * 100));
        });
        try
        {
            var hash = await PreviewClassifier.Sha256Async(path, progress, cancel);
            if (generation == _generation) InfoHash.Text = hash;
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (generation == _generation) InfoHash.Text = ex.Message;
        }
    }

    private static string SizeOf(string path)
    {
        try
        {
            return LargeFileScanner.FormatSize(new FileInfo(path).Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }

    private void AddAction(string key, Action action)
    {
        var b = new Wpf.Ui.Controls.Button { Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 5, 12, 6) };
        b.SetResourceReference(ContentProperty, key);
        b.Click += (_, _) => action();
        if (Actions.Children.Count == 0) b.Appearance = Wpf.Ui.Controls.ControlAppearance.Primary;
        Actions.Children.Add(b);
    }

    // ------------------------------------------------------------------ keyboard

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        switch (e.Key)
        {
            case Key.Space:
            case Key.Escape:
                ClosePreview();
                e.Handled = true;
                break;
            case Key.Left:
            case Key.Up:
                Step(-1);
                e.Handled = true;
                break;
            case Key.Right:
            case Key.Down:
                Step(1);
                e.Handled = true;
                break;
        }
    }

    private void Step(int delta)
    {
        if (_paths.Count < 2) return;
        _index = (_index + delta + _paths.Count) % _paths.Count;
        Load();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => ClosePreview();

    private void OnDeactivated(object? sender, EventArgs e)
    {
        if (!_closing) ClosePreview(restoreCaller: false);
    }

    private void ClosePreview(bool restoreCaller = true)
    {
        if (_closing || !IsVisible) return;
        _closing = true;
        _work?.Cancel();
        _generation++;
        Hide();
        ImageView.Source = null;
        TextContent.Text = "";
        _closing = false;
        var closed = _closed;
        _closed = null;
        if (restoreCaller) closed?.Invoke();
    }
}
