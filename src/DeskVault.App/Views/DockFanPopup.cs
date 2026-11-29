using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DeskVault.App.Services;
using DeskVault.Core.Dock;
using DeskVault.Core.Models;
using DeskVault.Win32;

namespace DeskVault.App.Views;

/// <summary>
/// A stack fanning out of its dock icon (bottom dock, macOS style): up to 8 of the newest entries rise along a gentle
/// arc, each a 48 px icon tilted with the arc beside a name capsule, with a round "open the folder" button on top.
/// It unfolds in 200 ms (staggered, CubicEase out, fading in) and folds back into the icon in 120 ms. Click or Enter
/// opens an entry, Up / Down move the selection, Space shows it in the quick preview (the fan stays open meanwhile),
/// Esc or a click anywhere else folds it away. Between the entries the window is fully transparent, so such a click
/// goes to whatever is underneath and the fan loses the focus and folds away.
/// </summary>
public sealed class DockFanPopup : Window
{
    public static readonly TimeSpan OpenDuration = TimeSpan.FromMilliseconds(200);
    public static readonly TimeSpan CloseDuration = TimeSpan.FromMilliseconds(120);
    // Each entry moves for 150 ms; the starts are spread over the remaining 50 ms (the last one ends at 200 ms).
    private static readonly TimeSpan EntryDuration = TimeSpan.FromMilliseconds(150);
    private const double StaggerMs = 50;
    private const double StartScale = 0.35;
    private const double HoverScale = 1.08;
    private const double LabelMaxWidth = 220;
    private const double Room = 6;

    private readonly Canvas _canvas = new();
    private readonly List<Entry> _entries = new();
    private List<string> _paths = new();
    private DockSlotData? _slot;
    private IntPtr _hwnd;
    private int _selected = -1;
    private int _highlighted = -1;
    private bool _closing;
    // Bumped by every show and fold: a fold that finishes after the fan was opened again does nothing.
    private int _generation;
    // Where the fan stands, in DIP of its monitor: kept so a DPI change can place it again.
    private Rect _frame;
    private double _dpi = 1;
    private Brush _labelFill = Brushes.Transparent, _labelText = Brushes.Black, _labelBorder = Brushes.Transparent;
    private Brush _selectedFill = Brushes.Transparent, _selectedText = Brushes.White, _selectedBorder = Brushes.Transparent;

    private sealed class Entry
    {
        public required string? Path;
        public required FrameworkElement Root;
        public required Border Capsule;
        public required TextBlock Name;
        public Border? Button;
        public TextBlock? Glyph;
        public required TranslateTransform Move;
        public required ScaleTransform Grow;
        public required ScaleTransform Hover;
        public required RotateTransform Tilt;
        public Point From;
        public double Angle;
    }

    public DockFanPopup()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.Manual;
        Title = "DeskVault Fan";
        FontFamily = (FontFamily)Application.Current.FindResource("DV.FontFamily");
        Content = _canvas;
        ThemeService.ThemeChanged += OnThemeChanged;
        Deactivated += (_, _) =>
        {
            if (!QuickPreviewWindow.IsOpen) Dismiss();
        };
        PreviewKeyDown += OnKey;
    }

    /// <summary>Open and not folding away.</summary>
    public bool IsOpen => IsVisible && !_closing;

    public string? SlotKey => _slot?.Key;

    /// <summary>Entries shown (sandbox checks).</summary>
    public int EntryCount => _paths.Count;

    public event EventHandler? Dismissed;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        DesktopLayerHelper.ApplyToolWindowStyle(_hwnd);
    }

    private void OnThemeChanged(object? sender, EventArgs e) => ApplyColours();

    private void ApplyColours()
    {
        var dark = DockTheme.IsDarkSurface(AppHost.Current.Settings.DockStyle);
        _labelFill = DockTheme.Brush("Fan.Label.Background", dark);
        _labelText = DockTheme.Brush("Fan.Label.Text", dark);
        _labelBorder = DockTheme.Brush("Fan.Label.Border", dark);
        _selectedFill = DockTheme.Brush("Fan.Label.Selected", dark);
        _selectedText = DockTheme.Brush("Fan.Label.SelectedText", dark);
        _selectedBorder = DockTheme.Brush("Fan.Label.SelectedBorder", dark);
        foreach (var entry in _entries)
        {
            if (entry.Button != null) entry.Button.Background = DockTheme.Brush("Fan.Button.Background", dark);
            if (entry.Glyph != null) entry.Glyph.Foreground = DockTheme.Brush("Fan.Button.Glyph", dark);
        }
        for (var i = 0; i < _entries.Count; i++) Paint(i);
    }

    /// <summary>
    /// Fans the stack out above its icon (<paramref name="anchor"/>, physical pixels). False when it cannot: not a
    /// bottom dock, nothing to show, or a screen too short for the arc. The caller then shows the grid.
    /// </summary>
    public bool TryShowFor(DockSlotData slot, IReadOnlyList<string> entries, Rect anchor, MonitorDescriptor monitor, DockEdge edge)
    {
        if (slot.Item is not { } item || edge != DockEdge.Bottom || entries.Count == 0) return false;
        var dpi = monitor.DpiScale > 0 ? monitor.DpiScale : 1;
        var paths = entries.Take(DockFanLayout.MaxItems).ToList();
        var work = new PixelRect(monitor.WorkArea.X / dpi, monitor.WorkArea.Y / dpi, monitor.WorkArea.Width / dpi, monitor.WorkArea.Height / dpi);
        var iconCentre = new Point((anchor.Left + anchor.Width / 2) / dpi, (anchor.Top + anchor.Height / 2) / dpi);

        // The capsules first: the widest one decides on which side they fit.
        var capsules = paths.Select(p => Capsule(NameOf(p))).ToList();
        capsules.Add(Capsule(Loc.T(item.Kind == DockItemKind.FolderStack ? "S.Dock.OpenFolder" : "S.Dock.OpenShelf")));
        var labelWidth = capsules.Max(c => c.Border.DesiredSize.Width);
        var layout = DockFanLayout.Layout(paths.Count, iconCentre.X, anchor.Top / dpi, edge, work, labelWidth);
        if (!layout.Fits) return false;

        StopAnimations();
        _generation++;
        _closing = false;
        _canvas.Children.Clear();
        _entries.Clear();
        _slot = slot;
        _paths = paths;
        _dpi = dpi;
        var slots = layout.Items.Append(layout.Button).ToList();
        for (var i = 0; i < slots.Count; i++)
            _entries.Add(Build(i < paths.Count ? paths[i] : null, capsules[i], layout.LabelsBefore, slots[i]));

        // The window: every entry at its final tilt (and hover size), and the dock icon the fan grows out of.
        var frame = new Rect(iconCentre.X - 24, iconCentre.Y - 24, 48, 48);
        for (var i = 0; i < _entries.Count; i++) frame.Union(FinalBounds(_entries[i], slots[i]));
        frame.Inflate(Room, Room);
        _frame = frame;
        _canvas.Width = frame.Width;
        _canvas.Height = frame.Height;
        Width = frame.Width;
        Height = frame.Height;
        for (var i = 0; i < _entries.Count; i++) Place(_entries[i], slots[i], iconCentre, frame);

        _selected = 0;
        _highlighted = -1;
        ApplyColours();
        if (!IsVisible) Show();
        PlaceWindow();
        Activate();
        Focus();
        Unfold();
        return true;
    }

    private static string NameOf(string path)
    {
        var name = Path.GetFileName(path.TrimEnd('\\', '/'));
        return string.IsNullOrEmpty(name) ? path : name;
    }

    private (Border Border, TextBlock Text) Capsule(string text)
    {
        // Measured before it joins the window: the window's font is set explicitly so the size stays the same.
        var name = new TextBlock
        {
            Text = text,
            FontFamily = FontFamily,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = LabelMaxWidth,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var border = new Border
        {
            CornerRadius = new CornerRadius(11),
            Padding = new Thickness(10, 3, 10, 4),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Child = name,
        };
        border.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return (border, name);
    }

    private Entry Build(string? path, (Border Border, TextBlock Text) capsule, bool labelsBefore, FanSlot slot)
    {
        FrameworkElement icon;
        Border? button = null;
        TextBlock? glyph = null;
        if (path != null)
        {
            var image = new Image { Width = DockFanLayout.IconSize, Height = DockFanLayout.IconSize };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            AppHost.Current.Icons.Request(path, 64, img => image.Source = img);
            icon = image;
        }
        else
        {
            glyph = new TextBlock
            {
                Text = "\uE8A7",
                FontFamily = new FontFamily("Segoe MDL2 Assets"),
                FontSize = 17,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };
            button = new Border { Width = 40, Height = 40, Margin = new Thickness(4), CornerRadius = new CornerRadius(20), Child = glyph };
            icon = button;
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var gap = new Border { Width = DockFanLayout.LabelGap };
        if (labelsBefore)
        {
            row.Children.Add(capsule.Border);
            row.Children.Add(gap);
            row.Children.Add(icon);
        }
        else
        {
            row.Children.Add(icon);
            row.Children.Add(gap);
            row.Children.Add(capsule.Border);
        }
        row.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = row.DesiredSize;
        // The icon's centre inside the row: everything turns and grows around it.
        var cx = labelsBefore ? size.Width - DockFanLayout.IconSize / 2 : DockFanLayout.IconSize / 2;
        var cy = size.Height / 2;
        var entry = new Entry
        {
            Path = path,
            Root = row,
            Capsule = capsule.Border,
            Name = capsule.Text,
            Button = button,
            Glyph = glyph,
            Hover = new ScaleTransform(1, 1, cx, cy),
            Grow = new ScaleTransform(StartScale, StartScale, cx, cy),
            Tilt = new RotateTransform(0, cx, cy),
            Move = new TranslateTransform(),
            Angle = slot.AngleDeg,
        };
        var group = new TransformGroup();
        group.Children.Add(entry.Hover);
        group.Children.Add(entry.Grow);
        group.Children.Add(entry.Tilt);
        group.Children.Add(entry.Move);
        row.RenderTransform = group;
        row.Opacity = 0;
        row.Cursor = Cursors.Hand;
        row.ToolTip = path;
        var index = _entries.Count;
        row.MouseEnter += (_, _) => Select(index);
        row.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Open(index);
        };
        return entry;
    }

    /// <summary>Where an entry ends up (DIP, screen): its row turned to its angle around the icon, at the hover size.</summary>
    private static Rect FinalBounds(Entry entry, FanSlot slot)
    {
        var size = entry.Root.DesiredSize;
        var centre = new Point(entry.Tilt.CenterX, entry.Tilt.CenterY);
        var m = Matrix.Identity;
        m.ScaleAt(HoverScale, HoverScale, centre.X, centre.Y);
        m.RotateAt(entry.Angle, centre.X, centre.Y);
        var bounds = Rect.Empty;
        foreach (var corner in new[] { new Point(0, 0), new Point(size.Width, 0), new Point(0, size.Height), new Point(size.Width, size.Height) })
            bounds.Union(m.Transform(corner));
        // Placed so the icon centre is at the slot.
        bounds.Offset(slot.X - centre.X, slot.Y - centre.Y);
        return bounds;
    }

    private void Place(Entry entry, FanSlot slot, Point iconCentre, Rect frame)
    {
        var cx = entry.Tilt.CenterX;
        var cy = entry.Tilt.CenterY;
        Canvas.SetLeft(entry.Root, slot.X - frame.X - cx);
        Canvas.SetTop(entry.Root, slot.Y - frame.Y - cy);
        // The unfolding starts at the dock icon's centre.
        entry.From = new Point(iconCentre.X - slot.X, iconCentre.Y - slot.Y);
        entry.Move.X = entry.From.X;
        entry.Move.Y = entry.From.Y;
        _canvas.Children.Add(entry.Root);
    }

    /// <summary>Puts the window over its frame (physical pixels on the dock's monitor).</summary>
    private void PlaceWindow()
    {
        if (_hwnd == IntPtr.Zero) return;
        var px = new PixelRect(Math.Round(_frame.X * _dpi), Math.Round(_frame.Y * _dpi), Math.Ceiling(_frame.Width * _dpi), Math.Ceiling(_frame.Height * _dpi));
        DesktopLayerHelper.SetWindowBounds(_hwnd, px, keepZOrder: false);
    }

    /// <summary>Moved to a monitor with another scale: placed again once Windows' suggested rectangle has been applied.</summary>
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (IsVisible) Dispatcher.BeginInvoke(PlaceWindow, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void Unfold()
    {
        var count = _entries.Count;
        for (var i = 0; i < count; i++)
        {
            var entry = _entries[i];
            var begin = TimeSpan.FromMilliseconds(count > 1 ? StaggerMs * i / (count - 1) : 0);
            DoubleAnimation To(double value) => new(value, EntryDuration)
            {
                BeginTime = begin,
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            };
            entry.Move.BeginAnimation(TranslateTransform.XProperty, To(0));
            entry.Move.BeginAnimation(TranslateTransform.YProperty, To(0));
            entry.Grow.BeginAnimation(ScaleTransform.ScaleXProperty, To(1));
            entry.Grow.BeginAnimation(ScaleTransform.ScaleYProperty, To(1));
            entry.Tilt.BeginAnimation(RotateTransform.AngleProperty, To(entry.Angle));
            entry.Root.BeginAnimation(OpacityProperty, To(1));
        }
        Paint(_selected);
    }

    private void Select(int index)
    {
        if (_closing || index < 0 || index >= _entries.Count) return;
        _selected = index;
        Paint(index);
    }

    /// <summary>Colours of entry <paramref name="index"/>; the selected one is lit and slightly larger.</summary>
    private void Paint(int index)
    {
        if (index < 0 || index >= _entries.Count) return;
        if (index == _selected && _highlighted != index)
        {
            var previous = _highlighted;
            _highlighted = index;
            Paint(previous);
        }
        var entry = _entries[index];
        var on = index == _selected;
        entry.Capsule.Background = on ? _selectedFill : _labelFill;
        entry.Capsule.BorderBrush = on ? _selectedBorder : _labelBorder;
        entry.Name.Foreground = on ? _selectedText : _labelText;
        var scale = new DoubleAnimation(on ? HoverScale : 1, TimeSpan.FromMilliseconds(90));
        entry.Hover.BeginAnimation(ScaleTransform.ScaleXProperty, scale);
        entry.Hover.BeginAnimation(ScaleTransform.ScaleYProperty, scale);
    }

    private void Open(int index)
    {
        if (_closing || index < 0 || index >= _entries.Count) return;
        var slot = _slot;
        var path = _entries[index].Path;
        Dismiss();
        if (path == null)
        {
            if (slot != null) DockService.OpenStackFolder(slot);
            return;
        }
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
            case Key.Space when _selected >= 0 && _selected < _paths.Count:
                QuickPreviewWindow.ShowFor(_paths, _selected, () =>
                {
                    if (IsOpen) Activate();
                });
                break;
            // Up goes away from the dock (towards the button on top), Down back towards it.
            case Key.Up:
                Select(Math.Min(_entries.Count - 1, _selected + 1));
                break;
            case Key.Down:
                Select(Math.Max(0, _selected - 1));
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    /// <summary>Folds the fan back into its icon (120 ms), then hides the window and lets the entries go.</summary>
    public void Dismiss()
    {
        if (!IsVisible || _closing) return;
        _closing = true;
        var generation = ++_generation;
        if (_entries.Count == 0)
        {
            Finish(generation);
            return;
        }
        for (var i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            DoubleAnimation To(double value) => new(value, CloseDuration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
            var fade = To(0);
            if (i == 0) fade.Completed += (_, _) => Finish(generation);
            entry.Move.BeginAnimation(TranslateTransform.XProperty, To(entry.From.X));
            entry.Move.BeginAnimation(TranslateTransform.YProperty, To(entry.From.Y));
            entry.Grow.BeginAnimation(ScaleTransform.ScaleXProperty, To(StartScale));
            entry.Grow.BeginAnimation(ScaleTransform.ScaleYProperty, To(StartScale));
            entry.Tilt.BeginAnimation(RotateTransform.AngleProperty, To(0));
            entry.Root.BeginAnimation(OpacityProperty, fade);
        }
    }

    private void Finish(int generation)
    {
        if (generation != _generation) return;
        Hide();
        StopAnimations();
        _canvas.Children.Clear();
        _entries.Clear();
        _paths = new List<string>();
        _slot = null;
        _closing = false;
        Dismissed?.Invoke(this, EventArgs.Empty);
    }

    private void StopAnimations()
    {
        foreach (var entry in _entries)
        {
            entry.Move.BeginAnimation(TranslateTransform.XProperty, null);
            entry.Move.BeginAnimation(TranslateTransform.YProperty, null);
            entry.Grow.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            entry.Grow.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            entry.Hover.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            entry.Hover.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            entry.Tilt.BeginAnimation(RotateTransform.AngleProperty, null);
            entry.Root.BeginAnimation(OpacityProperty, null);
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        ThemeService.ThemeChanged -= OnThemeChanged;
        StopAnimations();
        _canvas.Children.Clear();
        _entries.Clear();
        base.OnClosed(e);
    }
}
