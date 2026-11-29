using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DeskVault.App.Services;
using DeskVault.Core.Dock;
using DeskVault.Core.Layout;
using DeskVault.Core.Models;
using DeskVault.Win32;

namespace DeskVault.App.Views;

/// <summary>
/// A folder stack popping up above its dock icon: a nearly opaque card with the newest 24 entries in a grid. Click
/// opens an entry, Space shows it in the quick preview, arrows / Enter / Esc work from the keyboard, and the corner
/// button opens the folder. Closes when it loses focus (except to its own quick preview).
/// </summary>
public sealed class DockStackPopup : Window
{
    private const int Columns = 4;
    private const double TileWidth = 92;

    private readonly UniformGrid _grid = new() { Columns = Columns };
    private readonly TextBlock _title = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _empty = new() { FontSize = 12.5, Margin = new Thickness(4, 18, 4, 18), HorizontalAlignment = HorizontalAlignment.Center };
    private readonly Button _openFolder = new()
    {
        Content = "\uE838",
        FontFamily = new FontFamily("Segoe MDL2 Assets"),
        FontSize = 14,
        Width = 32,
        Height = 28,
        Padding = new Thickness(0),
        BorderThickness = new Thickness(0),
        Cursor = Cursors.Hand,
        Background = Brushes.Transparent,
    };
    private readonly Border _card = new() { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(12, 8, 12, 12) };
    private readonly TranslateTransform _rise = new();
    private readonly List<(string Path, Border Tile)> _tiles = new();
    private DockSlotData? _slot;
    private IntPtr _hwnd;
    private int _selected = -1;
    // Where the stack was asked to pop up: kept so a DPI change can place it again.
    private Rect _anchor;
    private MonitorDescriptor? _monitor;
    private DockEdge _edge;

    public DockStackPopup()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = "DeskVault Stack";
        FontFamily = (FontFamily)Application.Current.FindResource("DV.FontFamily");
        var header = new DockPanel { Margin = new Thickness(4, 0, 0, 6) };
        DockPanel.SetDock(_openFolder, Dock.Right);
        header.Children.Add(_openFolder);
        header.Children.Add(_title);
        var body = new StackPanel();
        body.Children.Add(header);
        body.Children.Add(_grid);
        body.Children.Add(_empty);
        _card.Child = body;
        _card.RenderTransform = _rise;
        Content = _card;
        _openFolder.Click += (_, _) =>
        {
            if (_slot != null) DockService.OpenStackFolder(_slot);
            Dismiss();
        };
        ApplyColours();
        ThemeService.ThemeChanged += OnThemeChanged;
        Deactivated += (_, _) =>
        {
            if (!QuickPreviewWindow.IsOpen) Dismiss();
        };
        PreviewKeyDown += OnKey;
    }

    public bool IsOpen => IsVisible;

    public string? SlotKey => _slot?.Key;

    public event EventHandler? Dismissed;

    private void OnThemeChanged(object? sender, EventArgs e) => ApplyColours();

    private void ApplyColours()
    {
        var app = Application.Current.Resources;
        _card.Background = app["Popup.Background"] as Brush;
        _card.BorderBrush = app["Popup.Border"] as Brush;
        _title.Foreground = app["Popup.Text"] as Brush;
        _empty.Foreground = app["Popup.SubText"] as Brush;
        _openFolder.Foreground = app["Popup.Text"] as Brush;
        Highlight();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        DesktopLayerHelper.ApplyToolWindowStyle(_hwnd);
    }

    /// <summary>Entries of a stack: the newest of a folder, or a shelf tab's items in their order.</summary>
    public static List<string> EntriesOf(DockItem item)
    {
        if (item.Kind == DockItemKind.FolderStack) return DockStack.ReadFolder(item.Path);
        return AppHost.Current.Repository.GetItems(item.TabId)
            .Where(i => !i.IsVirtual)
            .Select(i => i.Path)
            .Take(DockStack.MaxEntries)
            .ToList();
    }

    /// <summary>Pops the grid up over the stack icon; <paramref name="entries"/> when the caller has read them already.</summary>
    public void ShowFor(DockSlotData slot, Rect anchor, MonitorDescriptor monitor, DockEdge edge, IReadOnlyList<string>? entries = null)
    {
        if (slot.Item is not { } item) return;
        _slot = slot;
        _title.Text = slot.Label;
        _openFolder.ToolTip = item.Kind == DockItemKind.FolderStack ? Loc.T("S.Dock.OpenFolder") : Loc.T("S.Dock.OpenShelves");
        _tiles.Clear();
        _grid.Children.Clear();
        var paths = entries ?? EntriesOf(item);
        foreach (var path in paths) AddTile(path);
        _grid.Columns = Math.Clamp(paths.Count, 1, Columns);
        _grid.Visibility = paths.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        _empty.Visibility = paths.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _empty.Text = Loc.T("S.Dock.StackEmpty");
        _selected = paths.Count > 0 ? 0 : -1;
        Highlight();
        _anchor = anchor;
        _monitor = monitor;
        _edge = edge;
        if (!IsVisible) Show();
        Relayout();
        Activate();
        Focus();
        var horizontal = DockGeometry.IsHorizontal(edge);
        var from = edge switch { DockEdge.Left => -14.0, DockEdge.Right => 14.0, _ => 14.0 };
        var rise = new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        _rise.BeginAnimation(horizontal ? TranslateTransform.YProperty : TranslateTransform.XProperty, rise);
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
    }

    private void AddTile(string path)
    {
        var image = new Image { Width = 48, Height = 48, HorizontalAlignment = HorizontalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        AppHost.Current.Icons.Request(path, 64, img => image.Source = img);
        var name = Path.GetFileName(path.TrimEnd('\\', '/'));
        var label = new TextBlock
        {
            Text = string.IsNullOrEmpty(name) ? path : name,
            FontSize = 11.5,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxHeight = 32,
            Margin = new Thickness(0, 4, 0, 0),
            Foreground = Application.Current.Resources["Popup.Text"] as Brush,
        };
        var stack = new StackPanel();
        stack.Children.Add(image);
        stack.Children.Add(label);
        var tile = new Border
        {
            Width = TileWidth,
            Padding = new Thickness(6, 8, 6, 6),
            Margin = new Thickness(2),
            CornerRadius = new CornerRadius(8),
            Child = stack,
            Cursor = Cursors.Hand,
            ToolTip = path,
            Background = Brushes.Transparent,
        };
        var index = _tiles.Count;
        tile.MouseEnter += (_, _) =>
        {
            _selected = index;
            Highlight();
        };
        tile.MouseLeftButtonUp += (_, _) => Open(index);
        _tiles.Add((path, tile));
        _grid.Children.Add(tile);
    }

    private void Highlight()
    {
        var selected = Application.Current.Resources["Popup.Selected"] as Brush;
        for (var i = 0; i < _tiles.Count; i++) _tiles[i].Tile.Background = i == _selected ? selected : Brushes.Transparent;
    }

    private void Open(int index)
    {
        if (index < 0 || index >= _tiles.Count) return;
        var path = _tiles[index].Path;
        Dismiss();
        ShellActions.Launch(path);
        AppHost.Current.RecordUsage(path);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                Dismiss();
                break;
            case Key.Enter:
                Open(_selected);
                break;
            case Key.Space when _selected >= 0:
                QuickPreviewWindow.ShowFor(_tiles.Select(t => t.Path).ToList(), _selected, () =>
                {
                    if (IsVisible) Activate();
                });
                break;
            case Key.Left or Key.Right or Key.Up or Key.Down when _tiles.Count > 0:
                var direction = e.Key switch { Key.Left => NavDirection.Left, Key.Right => NavDirection.Right, Key.Up => NavDirection.Up, _ => NavDirection.Down };
                _selected = DockStack.MoveInGrid(_selected, _tiles.Count, _grid.Columns, direction);
                Highlight();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    /// <summary>
    /// Sizes the pop-up to the entries it shows now and puts it over the stack icon. The window is reused (hidden and
    /// shown) and placed with SetWindowPos, which leaves WPF's SizeToContent at Manual, so the content is measured
    /// afresh every time: a fuller stack than last time is never cut off.
    /// </summary>
    private void Relayout()
    {
        if (_monitor is not { } monitor) return;
        SizeToContent = SizeToContent.WidthAndHeight;
        _card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        Position(_card.DesiredSize, _anchor, monitor, _edge);
        UpdateLayout();
    }

    /// <summary>Moved to a monitor with another scale: placed again once Windows' suggested rectangle has been applied.</summary>
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (IsVisible) Dispatcher.BeginInvoke(Relayout, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void Position(Size content, Rect anchor, MonitorDescriptor monitor, DockEdge edge)
    {
        var dpi = monitor.DpiScale > 0 ? monitor.DpiScale : 1;
        var w = Math.Ceiling(content.Width * dpi);
        var h = Math.Ceiling(content.Height * dpi);
        var work = monitor.WorkArea;
        var gap = 16 * dpi;
        double x, y;
        switch (edge)
        {
            case DockEdge.Left:
                x = anchor.Right + gap;
                y = DockPreviewLayout.CentredOver(anchor.Top + anchor.Height / 2, h, work.Top, work.Bottom);
                break;
            case DockEdge.Right:
                x = anchor.Left - gap - w;
                y = DockPreviewLayout.CentredOver(anchor.Top + anchor.Height / 2, h, work.Top, work.Bottom);
                break;
            default:
                x = DockPreviewLayout.CentredOver(anchor.Left + anchor.Width / 2, w, work.Left, work.Right);
                y = anchor.Top - gap - h;
                break;
        }
        if (_hwnd != IntPtr.Zero)
            DesktopLayerHelper.SetWindowBounds(_hwnd, new PixelRect(Math.Round(x), Math.Round(y), w, h), keepZOrder: false);
    }

    public void Dismiss()
    {
        if (!IsVisible) return;
        Hide();
        _slot = null;
        Dismissed?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnClosed(EventArgs e)
    {
        ThemeService.ThemeChanged -= OnThemeChanged;
        base.OnClosed(e);
    }
}
