using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using DeskVault.App.Services;
using DeskVault.Core.Dock;
using DeskVault.Core.Models;
using DeskVault.Win32;

namespace DeskVault.App.Views;

/// <summary>
/// Live previews of a program's open windows above its dock icon: one card per window with its title, a close button
/// (WM_CLOSE) and a DWM thumbnail the compositor keeps live. DWM draws thumbnails only into ordinary windows, so this
/// one is deliberately NOT layered: AllowsTransparency="False", WindowStyle None and a WindowChrome without glass,
/// with an opaque background and a thin border (rounded by Windows 11, square on Windows 10).
/// </summary>
public sealed class DockPreviewWindow : Window
{
    private readonly StackPanel _cards = new() { Orientation = Orientation.Horizontal };
    private readonly Border _frame;
    private readonly List<Card> _list = new();
    private IntPtr _hwnd;
    // Where the cards were asked to appear: kept so a closed card or a DPI change can place them again.
    private Rect _anchor;
    private MonitorDescriptor? _monitor;
    private DockEdge _edge;

    public DockPreviewWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = false;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = "DeskVault Dock Preview";
        FontFamily = (FontFamily)Application.Current.FindResource("DV.FontFamily");
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            GlassFrameThickness = new Thickness(0),
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false,
        });
        _frame = new Border { BorderThickness = new Thickness(1), Padding = new Thickness(DockPreviewLayout.Padding), Child = _cards };
        Content = _frame;
        ApplyColours();
        ThemeService.ThemeChanged += OnThemeChanged;
        MouseEnter += (_, _) => PointerInsideChanged?.Invoke(true);
        MouseLeave += (_, _) => PointerInsideChanged?.Invoke(false);
    }

    /// <summary>The program the cards belong to (its dock key).</summary>
    public string? SlotKey { get; private set; }

    public event Action<bool>? PointerInsideChanged;

    /// <summary>A card was clicked: its window was brought forward.</summary>
    public event EventHandler? WindowActivated;

    /// <summary>Thumbnails currently registered by this window.</summary>
    public int ThumbnailCount => _list.Count(c => c.Thumbnail?.IsRegistered == true);

    private void OnThemeChanged(object? sender, EventArgs e) => ApplyColours();

    private void ApplyColours()
    {
        Background = DockTheme.Brush("Preview.Background");
        _frame.BorderBrush = DockTheme.Brush("Preview.Border");
        foreach (var c in _list) c.ApplyColours();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        DesktopLayerHelper.ApplyToolWindowStyle(_hwnd, noActivate: true);
        WindowTheme.TryRoundCorners(_hwnd);
    }

    /// <summary>
    /// Shows the windows of <paramref name="slot"/> above <paramref name="anchor"/> (the icon on screen, physical
    /// pixels) on <paramref name="monitor"/>, replacing whatever was shown.
    /// </summary>
    public void ShowFor(DockSlotData slot, Rect anchor, MonitorDescriptor monitor, DockEdge edge)
    {
        if (slot.Entry is not { IsRunning: true } entry) return;
        _anchor = anchor;
        _monitor = monitor;
        _edge = edge;
        SlotKey = slot.Key;
        ReleaseThumbnails();
        _cards.Children.Clear();
        _list.Clear();
        var dpi = monitor.DpiScale > 0 ? monitor.DpiScale : 1;
        var horizontal = DockGeometry.IsHorizontal(edge);
        var available = (horizontal ? monitor.WorkArea.Width : monitor.WorkArea.Width * 0.6) / dpi;
        var cardWidth = DockPreviewLayout.CardWidthFor(entry.Windows.Count, available);
        foreach (var w in entry.Windows)
        {
            var card = new Card(this, w, cardWidth, slot.IconPath);
            _list.Add(card);
            _cards.Children.Add(card.Root);
        }
        ApplyCardGaps();
        if (!IsVisible) Show();
        Relayout();
        RegisterThumbnails();
    }

    /// <summary>A gap after every card but the last, so the row ends on the frame's own padding.</summary>
    private void ApplyCardGaps()
    {
        for (var i = 0; i < _list.Count; i++)
            _list[i].Root.Margin = new Thickness(0, 0, i < _list.Count - 1 ? DockPreviewLayout.Gap : 0, 0);
    }

    /// <summary>
    /// Sizes the window to its current cards and puts it over the anchor again. The window is reused (hidden and shown)
    /// and placed with SetWindowPos, which leaves WPF's SizeToContent at Manual, so the content is measured afresh
    /// every time: more cards than last time are never cut off, fewer leave no empty space.
    /// </summary>
    private void Relayout()
    {
        if (_monitor is not { } monitor) return;
        SizeToContent = SizeToContent.WidthAndHeight;
        _frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Position(_frame.DesiredSize, monitor);
        UpdateLayout();
        foreach (var c in _list) c.UpdateThumbnail(CurrentDpi());
    }

    /// <summary>The window's DPI right now (it can sit on a monitor other than the one it was placed for).</summary>
    private double CurrentDpi()
    {
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        return dpi > 0 ? dpi : 1;
    }

    private void Position(Size content, MonitorDescriptor monitor)
    {
        var dpi = monitor.DpiScale > 0 ? monitor.DpiScale : 1;
        var w = Math.Ceiling(content.Width * dpi);
        var h = Math.Ceiling(content.Height * dpi);
        var anchor = _anchor;
        var work = monitor.WorkArea;
        const double gapPx = 14;
        double x, y;
        switch (_edge)
        {
            case DockEdge.Left:
                x = anchor.Right + gapPx * dpi;
                y = DockPreviewLayout.CentredOver(anchor.Top + anchor.Height / 2, h, work.Top, work.Bottom);
                break;
            case DockEdge.Right:
                x = anchor.Left - gapPx * dpi - w;
                y = DockPreviewLayout.CentredOver(anchor.Top + anchor.Height / 2, h, work.Top, work.Bottom);
                break;
            default:
                x = DockPreviewLayout.CentredOver(anchor.Left + anchor.Width / 2, w, work.Left, work.Right);
                y = anchor.Top - gapPx * dpi - h;
                break;
        }
        if (_hwnd != IntPtr.Zero)
        {
            DesktopLayerHelper.SetWindowBounds(_hwnd, new PixelRect(Math.Round(x), Math.Round(y), w, h), keepZOrder: false);
            DesktopLayerHelper.BringToTopmost(_hwnd);
        }
    }

    /// <summary>
    /// Moved to a monitor with another scale: Windows' suggested rectangle is applied first, then the cards are measured
    /// and placed again and every thumbnail is drawn at the new DPI.
    /// </summary>
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (IsVisible) Dispatcher.BeginInvoke(Relayout, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void RegisterThumbnails()
    {
        if (_hwnd == IntPtr.Zero) return;
        var dpi = CurrentDpi();
        foreach (var card in _list)
        {
            if (card.Window.IsMinimized) continue;
            card.Thumbnail = DwmThumbnail.Register(_hwnd, card.Window.Handle);
            card.UpdateThumbnail(dpi);
        }
    }

    /// <summary>Unregisters every DWM thumbnail at once (closing, switching programs, DeskVault exiting).</summary>
    public void ReleaseThumbnails()
    {
        foreach (var c in _list)
        {
            c.Thumbnail?.Dispose();
            c.Thumbnail = null;
        }
    }

    /// <summary>Releases the thumbnails and hides (the window is reused for the next preview).</summary>
    public void Dismiss()
    {
        ReleaseThumbnails();
        SlotKey = null;
        if (IsVisible) Hide();
    }

    private void RemoveCard(Card card)
    {
        card.Thumbnail?.Dispose();
        card.Thumbnail = null;
        _list.Remove(card);
        _cards.Children.Remove(card.Root);
        if (_list.Count == 0)
        {
            Dismiss();
            return;
        }
        // Narrower now: centred over the icon again, and the remaining thumbnails move with their cards.
        ApplyCardGaps();
        Relayout();
    }

    protected override void OnClosed(EventArgs e)
    {
        ReleaseThumbnails();
        ThemeService.ThemeChanged -= OnThemeChanged;
        base.OnClosed(e);
    }

    /// <summary>One window: title, close button and the area the live thumbnail is drawn into.</summary>
    private sealed class Card
    {
        private readonly DockPreviewWindow _owner;
        private readonly TextBlock _title;
        private readonly Button _close;
        private readonly Border _thumbArea;

        public Card(DockPreviewWindow owner, DockRunningWindow window, double width, string? iconPath)
        {
            _owner = owner;
            Window = window;
            _title = new TextBlock { Text = window.Title, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            _close = new Button
            {
                Content = "\uE8BB",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 10,
                Width = 26,
                Height = 24,
                Padding = new Thickness(0),
                BorderThickness = new Thickness(0),
                Cursor = Cursors.Hand,
                ToolTip = Loc.T("S.Common.Close"),
                Focusable = false,
            };
            _close.Click += (_, e) =>
            {
                e.Handled = true;
                DockHitTestHelper.GentleClose(Window.Handle);
                owner.RemoveCard(this);
            };
            var header = new DockPanel { Height = DockPreviewLayout.TitleHeight, LastChildFill = true };
            DockPanel.SetDock(_close, Dock.Right);
            header.Children.Add(_close);
            header.Children.Add(_title);
            _thumbArea = new Border { Height = DockPreviewLayout.ThumbnailHeight, CornerRadius = new CornerRadius(4) };
            if (window.IsMinimized && iconPath != null)
            {
                // A minimised window has no live content: its program icon stands in.
                var image = new Image { Width = 48, Height = 48 };
                AppHost.Current.Icons.Request(iconPath, 64, img => image.Source = img);
                _thumbArea.Child = image;
            }
            var stack = new StackPanel();
            stack.Children.Add(header);
            stack.Children.Add(_thumbArea);
            Root = new Border
            {
                Width = width,
                Padding = new Thickness(8, 2, 4, 8),
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                Child = stack,
                Cursor = Cursors.Hand,
            };
            Root.MouseEnter += (_, _) => Root.Background = DockTheme.Brush("Preview.CardHover");
            Root.MouseLeave += (_, _) => Root.Background = DockTheme.Brush("Preview.Card");
            Root.MouseLeftButtonUp += (_, e) =>
            {
                if (e.OriginalSource is DependencyObject d && IsInside(d, _close)) return;
                DockHitTestHelper.Activate(Window.Handle);
                owner.WindowActivated?.Invoke(owner, EventArgs.Empty);
            };
            ApplyColours();
        }

        public DockRunningWindow Window { get; }
        public Border Root { get; }
        public DwmThumbnail? Thumbnail { get; set; }

        private static bool IsInside(DependencyObject d, DependencyObject container)
        {
            for (var x = d; x != null; x = VisualTreeHelper.GetParent(x))
                if (ReferenceEquals(x, container)) return true;
            return false;
        }

        public void ApplyColours()
        {
            Root.Background = DockTheme.Brush("Preview.Card");
            Root.BorderBrush = DockTheme.Brush("Preview.Border");
            _title.Foreground = DockTheme.Brush("Preview.Text");
            _close.Foreground = DockTheme.Brush("Preview.Close");
            _close.Background = Brushes.Transparent;
            _thumbArea.Background = DockTheme.Brush("Preview.Background");
        }

        /// <summary>Draws the thumbnail into the card's picture area (client pixels of the preview window).</summary>
        public void UpdateThumbnail(double dpi)
        {
            if (Thumbnail == null) return;
            var origin = _thumbArea.TransformToAncestor(_owner).Transform(new Point(0, 0));
            Thumbnail.Update(new PixelRect(origin.X * dpi, origin.Y * dpi, _thumbArea.ActualWidth * dpi, _thumbArea.ActualHeight * dpi));
        }
    }
}
