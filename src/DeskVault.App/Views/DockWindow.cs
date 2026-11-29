using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using DeskVault.App.Services;
using DeskVault.Core.Dock;
using DeskVault.Core.Models;
using DeskVault.Win32;

namespace DeskVault.App.Views;

public enum DockSlotKind { BuiltIn, App, Stack, RecycleBin, Separator, MinimizedWindow }

public enum DockBuiltIn { None, ThisPc, Launchpad, Calendar, Dashboard, Search, Weather }

/// <summary>One icon of the dock as the window draws it.</summary>
public sealed class DockSlotData
{
    public required string Key { get; init; }
    public required DockSlotKind Kind { get; init; }
    public DockBuiltIn BuiltIn { get; init; }
    public string Label { get; init; } = "";
    /// <summary>Path whose shell icon is shown (a program, folder or virtual item); null for a vector tile.</summary>
    public string? IconPath { get; init; }
    public DockEntry? Entry { get; init; }
    public DockItem? Item { get; init; }
    public string? Badge { get; init; }
    /// <summary>A minimised window's tile: the window, and its in-memory thumbnail when it was minimised from the dock.</summary>
    public IntPtr WindowHandle { get; init; }
    public ImageSource? Thumbnail { get; init; }

    public bool IsRunning => Entry?.IsRunning == true;
    public bool IsActive => Entry?.IsActive == true;

    /// <summary>A pinned program / folder or a stack: can be dragged to another place or out of the dock.</summary>
    public bool IsMovable => Item != null;
}

/// <summary>
/// The floating glass dock: a transparent, topmost, never-activated tool window. The capsule sits at the bottom of the
/// window; the transparent room above it (DockGeometry.Headroom) holds the magnified icons and the name bubble, and
/// WM_NCHITTEST answers HTTRANSPARENT there so clicks reach the programs underneath. The wave runs on
/// CompositionTarget.Rendering only while something moves, and each frame only writes transform values computed into
/// preallocated arrays: no allocation, no Win32 query, no effect re-render.
/// </summary>
public sealed class DockWindow : Window
{
    public const string DragFormat = "DeskVault.DockSlot";
    private const double Gap = 6;
    private const double RowPadding = 10;
    private const double SeparatorSize = 13;
    private const double IconInset = 9;
    private const double SmoothingSeconds = 0.045;
    private const double DragThreshold = 6;

    private readonly Grid _root = new();
    private readonly Canvas _canvas = new() { ClipToBounds = true };
    private readonly TranslateTransform _slide = new();
    private readonly Border _capsule = new() { CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(1), SnapsToDevicePixels = true };
    // Collapsed until the pointer is on the dock: while visible (alpha 1) it is solid, so clicks above the capsule
    // would not reach the window underneath.
    private readonly Rectangle _hoverBand = new() { IsHitTestVisible = true, Visibility = Visibility.Collapsed };
    private readonly Border _label = new() { CornerRadius = new CornerRadius(9), Padding = new Thickness(10, 4, 10, 5), BorderThickness = new Thickness(1), IsHitTestVisible = false };
    private readonly TextBlock _labelText = new() { FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 320 };
    private readonly TranslateTransform _labelMove = new();
    private readonly Rectangle _insertMarker = new() { Visibility = Visibility.Collapsed, RadiusX = 2, RadiusY = 2, IsHitTestVisible = false };
    private readonly List<SlotVisual> _slots = new();
    private readonly Dictionary<string, ImageSource> _icons = new(StringComparer.OrdinalIgnoreCase);
    private readonly DockIcons.Calendar _calendar = new();
    private readonly DockIcons.Weather _weather = new();

    private double[] _base = Array.Empty<double>();
    private bool[] _grows = Array.Empty<bool>();
    private double[] _targetScale = Array.Empty<double>();
    private double[] _targetOffset = Array.Empty<double>();
    private double[] _scale = Array.Empty<double>();
    private double[] _offset = Array.Empty<double>();
    private double _targetStart, _targetLength, _start, _length;

    private DockEdge _edge = DockEdge.Bottom;
    private DockStyle _style = DockStyle.Glass;
    private double _iconSize = 48;
    private double _preferredIconSize = 48;
    private double _magnification = 1.45;
    private double _opacity = 0.86;
    private double _dpi = 1;
    private DockPlacement _placement;
    private MonitorDescriptor? _monitor;
    private IntPtr _hwnd;
    private double _width, _height;

    private double _pointer = double.NaN;
    private bool _rendering;
    private TimeSpan _lastFrame;
    private int _hovered = -1;
    private bool _shown = true;
    private bool _animatingSlide;

    private int _pressed = -1;
    private Point _pressPoint;
    private bool _dragging;
    private bool _demoHold;

    public DockWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        AllowDrop = true;
        Title = "DeskVault Dock";
        FontFamily = (FontFamily)Application.Current.FindResource("DV.FontFamily");
        UseLayoutRounding = true;

        _label.Child = _labelText;
        _label.RenderTransform = _labelMove;
        _label.Visibility = Visibility.Collapsed;
        _canvas.RenderTransform = _slide;
        _canvas.Children.Add(_hoverBand);
        _canvas.Children.Add(_capsule);
        _canvas.Children.Add(_insertMarker);
        _canvas.Children.Add(_label);
        _root.Children.Add(_canvas);
        Content = _root;

        MouseMove += (s, e) =>
        {
            if (!StagedOnly) OnMouseMove(s, e);
        };
        MouseLeave += (_, _) =>
        {
            if (!StagedOnly) SetPointer(double.NaN, inside: false);
        };
        PreviewMouseLeftButtonDown += OnLeftDown;
        PreviewMouseLeftButtonUp += OnLeftUp;
        PreviewMouseDown += OnOtherButtonDown;
        MouseRightButtonUp += OnRightUp;
        DragEnter += OnDragOver;
        DragOver += OnDragOver;
        DragLeave += (_, _) => EndDragFeedback();
        Drop += OnDrop;
        ApplyColours();
    }

    // ------------------------------------------------------------------ events for the service

    /// <summary>Left or middle click on an icon (not after a drag).</summary>
    public event Action<DockSlotData, MouseButton>? SlotInvoked;

    /// <summary>Right click on an icon, or on the capsule itself (null).</summary>
    public event Action<DockSlotData?>? ContextMenuRequested;

    /// <summary>The icon under the pointer changed; the rectangle is the icon on screen in physical pixels.</summary>
    public event Action<DockSlotData?, Rect>? HoverChanged;

    /// <summary>The pointer entered (true) or left (false) the dock.</summary>
    public event Action<bool>? PointerInsideChanged;

    /// <summary>Files dropped on an icon (or on the dock: null), with the pinned index the drop points at.</summary>
    public event Action<DockSlotData?, int, bool, IReadOnlyList<string>>? FilesDropped;

    /// <summary>A pinned entry or stack dragged to a new index within its section.</summary>
    public event Action<DockSlotData, int>? Reordered;

    /// <summary>A pinned entry dragged more than 60 DIP away from the dock and dropped there.</summary>
    public event Action<DockSlotData>? DraggedOut;

    /// <summary>An internal drag (reorder) started or ended: the dock stays put meanwhile.</summary>
    public event Action<bool>? DraggingChanged;

    /// <summary>
    /// Sandbox screenshots (--capture --demo only): the dock shows the staged hover and ignores the real pointer, which
    /// may happen to rest where the dock is.
    /// </summary>
    internal static bool StagedOnly { get; set; }

    public bool IsPointerInside { get; private set; }

    public bool IsShownOnScreen => _shown;

    public DockPlacement Placement => _placement;

    public MonitorDescriptor? Monitor => _monitor;

    public IReadOnlyList<DockSlotData> Slots => _slots.Select(s => s.Data).ToList();

    // ------------------------------------------------------------------ setup

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        DesktopLayerHelper.ApplyToolWindowStyle(_hwnd, noActivate: true);
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        ApplyBounds();
    }

    private const int WM_SETTINGCHANGE = 0x001A;
    private const int WM_DPICHANGED = 0x02E0;
    private const int SPI_SETWORKAREA = 0x002F;

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_SETTINGCHANGE when wParam.ToInt64() == SPI_SETWORKAREA:
                // The taskbar was moved, resized or set to hide automatically.
                Dispatcher.BeginInvoke(() => WorkAreaChanged?.Invoke());
                break;
            case WM_DPICHANGED:
                // WPF applies Windows' suggested rectangle first; the dock's own placement for that monitor wins.
                Dispatcher.BeginInvoke(ApplyBounds, System.Windows.Threading.DispatcherPriority.Loaded);
                break;
        }
        return DockHitTestHelper.HandleNcHitTest(msg, lParam, IsSolidAt, ref handled);
    }

    /// <summary>The work area of the monitors changed (taskbar moved, resized, auto-hide switched).</summary>
    public event Action? WorkAreaChanged;

    /// <summary>
    /// Solid parts (physical screen pixels): the capsule, the hover band while the pointer is on the dock (so moving
    /// from one magnified icon to the next never "falls through" the gap), nothing while tucked away.
    /// </summary>
    private bool IsSolidAt(int x, int y)
    {
        if (!_shown || _animatingSlide || _placement.Window.Width <= 0) return false;
        var px = (x - _placement.Window.X) / _dpi - _slide.X;
        var py = (y - _placement.Window.Y) / _dpi - _slide.Y;
        if (Contains(_capsule, px, py)) return true;
        return _hoverBand.Visibility == Visibility.Visible && Contains(_hoverBand, px, py);
    }

    private static bool Contains(FrameworkElement e, double x, double y)
    {
        var left = Canvas.GetLeft(e);
        var top = Canvas.GetTop(e);
        return x >= left && y >= top && x < left + e.Width && y < top + e.Height;
    }

    /// <summary>Applies the dock settings (rebuilds every icon when the size or style changes).</summary>
    public void ApplySettings(AppSettings s)
    {
        _edge = s.DockEdge;
        _style = s.DockStyle;
        _preferredIconSize = s.DockIconSize;
        _magnification = s.DockMagnification;
        _opacity = s.DockOpacity;
        ApplyColours();
        Rebuild(_slots.Select(v => v.Data).ToList());
    }

    /// <summary>Re-reads the theme colours (theme switch, style change).</summary>
    public void ApplyColours()
    {
        _capsule.Background = DockTheme.CapsuleBackground(_style, _opacity);
        _capsule.BorderBrush = DockTheme.CapsuleHighlight(_style);
        _hoverBand.Fill = DockTheme.Brush("Dock.HoverBand", false);
        _label.Background = DockTheme.Brush("Dock.Label.Background");
        _label.BorderBrush = DockTheme.Brush("Dock.Label.Border");
        _labelText.Foreground = DockTheme.Brush("Dock.Label.Text");
        _insertMarker.Fill = DockTheme.Brush("Launchpad.PillSelected");
        var separator = DockTheme.Separator(_style);
        var dot = DockTheme.Dot(_style);
        foreach (var s in _slots)
        {
            if (s.Separator != null) s.Separator.Fill = separator;
            if (s.Dot != null) s.Dot.Background = dot;
            s.RefreshWindowPicture();
        }
    }

    /// <summary>Puts the dock on <paramref name="monitor"/> (recomputes the icon size so the magnified row fits).</summary>
    public void PlaceOn(MonitorDescriptor monitor)
    {
        _monitor = monitor;
        _dpi = monitor.DpiScale > 0 ? monitor.DpiScale : 1;
        Relayout();
    }

    /// <summary>Shows a new set of icons: states only when the icons are the same, a rebuild otherwise.</summary>
    public void SetSlots(IReadOnlyList<DockSlotData> slots)
    {
        if (slots.Count == _slots.Count && slots.Select(s => s.Key).SequenceEqual(_slots.Select(s => s.Data.Key)))
        {
            for (var i = 0; i < slots.Count; i++) _slots[i].Update(slots[i]);
            if (_hovered >= 0 && _hovered < _slots.Count) ShowLabel(_hovered);
            return;
        }
        Rebuild(slots);
    }

    /// <summary>The calendar tile turned to a new day (or the language changed).</summary>
    public void RefreshCalendar() => _calendar.Update(DateTime.Now);

    /// <summary>The weather tile shows <paramref name="kind"/> (null: no report) with its word.</summary>
    public void RefreshWeather(WeatherKind? kind, bool isDay, string word) => _weather.Update(kind, isDay, word);

    /// <summary>A shell icon changed (the Recycle Bin filled up or was emptied).</summary>
    public void RefreshIcon(string path)
    {
        _icons.Remove(path);
        foreach (var s in _slots.Where(s => string.Equals(s.Data.IconPath, path, StringComparison.OrdinalIgnoreCase))) LoadIcon(s);
    }

    private void Rebuild(IReadOnlyList<DockSlotData> slots)
    {
        foreach (var s in _slots) s.Detach(_canvas);
        _slots.Clear();
        // The name bubble belonged to an icon that no longer exists.
        _hovered = -1;
        _pressed = -1;
        _label.Visibility = Visibility.Collapsed;
        foreach (var data in slots) _slots.Add(new SlotVisual(this, data));
        var n = _slots.Count;
        _base = new double[n];
        _grows = new bool[n];
        _targetScale = new double[n];
        _targetOffset = new double[n];
        _scale = new double[n];
        _offset = new double[n];
        Relayout();
    }

    /// <summary>Icon size, window size and position for the current monitor, settings and icons.</summary>
    private void Relayout()
    {
        if (_monitor == null) return;
        var horizontal = DockGeometry.IsHorizontal(_edge);
        var work = _monitor.WorkArea;
        var available = (horizontal ? work.Width : work.Height) / _dpi;
        var icons = _slots.Count(s => s.Data.Kind != DockSlotKind.Separator);
        var separators = _slots.Count - icons;
        var fixedLength = 2 * RowPadding + separators * (SeparatorSize + Gap) + 24;
        _iconSize = Math.Round(DockMagnification.FitIconSize(Math.Max(1, icons), _preferredIconSize, Gap, fixedLength, available, _magnification));
        for (var i = 0; i < _slots.Count; i++)
        {
            var separator = _slots[i].Data.Kind == DockSlotKind.Separator;
            _base[i] = separator ? SeparatorSize : _iconSize;
            _grows[i] = !separator;
        }
        var rest = RestLength();
        var maxRow = DockMagnification.MaxLength(Math.Max(1, icons), _iconSize, Gap, _magnification, Radius) + separators * (SeparatorSize + Gap);
        var thickness = DockGeometry.CapsuleThickness(_iconSize);
        var headroom = Math.Max(DockGeometry.Headroom, _iconSize * (_magnification - 1) + 56);
        _placement = DockGeometry.Place(_edge, work, _dpi, rest + 2 * RowPadding, Math.Max(rest, maxRow) + 2 * RowPadding + 160, thickness, headroom);
        _width = _placement.Window.Width / _dpi;
        _height = _placement.Window.Height / _dpi;
        _root.Width = _canvas.Width = _width;
        _root.Height = _canvas.Height = _height;
        foreach (var s in _slots) s.Resize(_iconSize);
        var pointer = _pointer;
        ResetToRest();
        ApplyBounds();
        _slide.X = _slide.Y = 0;
        if (!_shown) SetSlideOffset(1);
        // Icons, size or place changed while the pointer is on the dock: the wave stays where it was (no snap back)
        // and the name bubble follows to whatever icon is under the pointer now; otherwise the bubble goes.
        if (IsPointerInside && !double.IsNaN(pointer))
        {
            _pointer = pointer;
            ComputeTarget();
            Array.Copy(_targetScale, _scale, _scale.Length);
            Array.Copy(_targetOffset, _offset, _offset.Length);
            _start = _targetStart;
            _length = _targetLength;
            Render();
            _hovered = -1;
            UpdateHover(SlotAt(RestRowStart + _pointer));
            return;
        }
        Render();
        UpdateHover(-1);
    }

    private double Radius => _iconSize * DockMagnification.DefaultSpread;

    private double RestLength()
    {
        var length = 0.0;
        for (var i = 0; i < _base.Length; i++) length += _base[i] + (i > 0 ? Gap : 0);
        return length;
    }

    private void ApplyBounds()
    {
        if (_hwnd == IntPtr.Zero || _placement.Window.Width <= 0) return;
        DesktopLayerHelper.SetWindowBounds(_hwnd, _placement.Window, keepZOrder: false);
        DesktopLayerHelper.BringToTopmost(_hwnd);
    }

    /// <summary>Keeps the dock above other topmost windows (called when it slides in).</summary>
    public void BringToFront()
    {
        if (_hwnd != IntPtr.Zero) DesktopLayerHelper.BringToTopmost(_hwnd);
    }

    // ------------------------------------------------------------------ the wave

    private double MainOf(Point p) => DockGeometry.IsHorizontal(_edge) ? p.X : p.Y;

    private double CapsuleMainStart => DockGeometry.IsHorizontal(_edge) ? _placement.Capsule.X : _placement.Capsule.Y;

    private double RestRowStart => CapsuleMainStart + RowPadding;

    private double MainLength => DockGeometry.IsHorizontal(_edge) ? _width : _height;

    private void SetPointer(double pointerMain, bool inside)
    {
        // Sandbox walkthrough: a staged hover stays until the real pointer comes to the dock.
        if (_demoHold && !inside) return;
        if (inside != IsPointerInside)
        {
            IsPointerInside = inside;
            _hoverBand.Visibility = inside ? Visibility.Visible : Visibility.Collapsed;
            PointerInsideChanged?.Invoke(inside);
        }
        var rest = double.IsNaN(pointerMain) ? double.NaN : pointerMain - RestRowStart;
        if (!rest.Equals(_pointer))
        {
            _pointer = rest;
            ComputeTarget();
            StartRendering();
        }
        // Even when the wave was already at rest, leaving always takes the name bubble away.
        if (!inside) UpdateHover(-1);
    }

    private void ComputeTarget()
    {
        if (_base.Length == 0) return;
        var pointer = _magnification > 1.001 ? _pointer : double.NaN;
        var (start, length) = DockMagnification.Layout(_base, _grows, Gap, pointer, _magnification, Radius, _targetScale, _targetOffset);
        // Keep the whole capsule inside the window.
        var rowStart = RestRowStart + start;
        var clamped = DockMagnification.ClampStart(rowStart - RowPadding, length + 2 * RowPadding, 0, MainLength) + RowPadding;
        var shift = clamped - rowStart;
        for (var i = 0; i < _targetOffset.Length; i++) _targetOffset[i] += shift;
        _targetStart = start + shift;
        _targetLength = length;
    }

    private void ResetToRest()
    {
        _pointer = double.NaN;
        ComputeTarget();
        Array.Copy(_targetScale, _scale, _scale.Length);
        Array.Copy(_targetOffset, _offset, _offset.Length);
        _start = _targetStart;
        _length = _targetLength;
        // At rest only the capsule is solid: the band above it lets clicks through again.
        if (!IsPointerInside) _hoverBand.Visibility = Visibility.Collapsed;
    }

    private void StartRendering()
    {
        if (_rendering) return;
        _rendering = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnRendering;
    }

    private void StopRendering()
    {
        if (!_rendering) return;
        _rendering = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var now = e is RenderingEventArgs r ? r.RenderingTime : TimeSpan.Zero;
        var dt = _lastFrame == TimeSpan.Zero ? 1 / 60.0 : Math.Clamp((now - _lastFrame).TotalSeconds, 0, 0.1);
        if (dt <= 0) return;
        _lastFrame = now;
        var moving = false;
        for (var i = 0; i < _scale.Length; i++)
        {
            _scale[i] = DockMagnification.Approach(_scale[i], _targetScale[i], dt, SmoothingSeconds);
            _offset[i] = DockMagnification.Approach(_offset[i], _targetOffset[i], dt, SmoothingSeconds);
            moving |= _scale[i] != _targetScale[i] || Math.Abs(_offset[i] - _targetOffset[i]) > 0.01;
        }
        _start = DockMagnification.Approach(_start, _targetStart, dt, SmoothingSeconds);
        _length = DockMagnification.Approach(_length, _targetLength, dt, SmoothingSeconds);
        moving |= Math.Abs(_start - _targetStart) > 0.01 || Math.Abs(_length - _targetLength) > 0.01;
        Render();
        if (!moving) StopRendering();
    }

    /// <summary>Writes the current layout into the transforms (and the capsule's size): the only per-frame work.</summary>
    private void Render()
    {
        if (_monitor == null) return;
        var thickness = DockGeometry.CapsuleThickness(_iconSize);
        var margin = DockGeometry.EdgeMargin;
        var capStart = RestRowStart + _start - RowPadding;
        var capLength = _length + 2 * RowPadding;
        Place(_capsule, capStart, capLength, margin, thickness);
        var band = margin + IconInset + _iconSize * Math.Max(1, _magnification) + 14;
        Place(_hoverBand, capStart, capLength, margin, band);
        for (var i = 0; i < _slots.Count; i++)
        {
            var s = _slots[i];
            var size = _base[i] * _scale[i];
            var main = RestRowStart + _offset[i];
            if (s.Separator != null)
            {
                var inset = 12.0;
                PlaceRect(s.Separator, main + (SeparatorSize - 1) / 2, 1, margin + inset, thickness - 2 * inset);
                continue;
            }
            var (x, y) = Corner(main, size, margin + IconInset, size);
            s.Scale.ScaleX = s.Scale.ScaleY = _scale[i];
            s.Move.X = x;
            s.Move.Y = y;
            if (s.Dot != null)
            {
                var dotMain = s.Dot.Tag is true ? 14.0 : 5.0;
                var (dx, dy) = Corner(main + size / 2 - dotMain / 2, dotMain, margin + 2.5, 5);
                s.DotMove.X = dx;
                s.DotMove.Y = dy;
            }
        }
        if (_hovered >= 0) MoveLabel(_hovered);
    }

    /// <summary>Top-left corner (canvas DIP) of a box spanning <paramref name="mainSize"/> along the dock from <paramref name="main"/>, <paramref name="edgeDistance"/> from the screen edge.</summary>
    private (double X, double Y) Corner(double main, double mainSize, double edgeDistance, double crossSize) => _edge switch
    {
        DockEdge.Left => (edgeDistance, main),
        DockEdge.Right => (_width - edgeDistance - crossSize, main),
        _ => (main, _height - edgeDistance - crossSize),
    };

    private void Place(FrameworkElement e, double main, double mainSize, double edgeDistance, double crossSize)
    {
        var (x, y) = Corner(main, mainSize, edgeDistance, crossSize);
        var horizontal = DockGeometry.IsHorizontal(_edge);
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
        e.Width = Math.Max(0, horizontal ? mainSize : crossSize);
        e.Height = Math.Max(0, horizontal ? crossSize : mainSize);
    }

    private void PlaceRect(Rectangle r, double main, double mainSize, double edgeDistance, double crossSize) => Place(r, main, mainSize, edgeDistance, crossSize);

    // ------------------------------------------------------------------ hover and label

    private int SlotAt(double pointerMain)
    {
        for (var i = 0; i < _slots.Count; i++)
        {
            var start = RestRowStart + _offset[i] - Gap / 2;
            var end = RestRowStart + _offset[i] + _base[i] * _scale[i] + Gap / 2;
            if (pointerMain >= start && pointerMain < end) return _slots[i].Data.Kind == DockSlotKind.Separator ? -1 : i;
        }
        return -1;
    }

    private void UpdateHover(int index)
    {
        if (index == _hovered) return;
        _hovered = index;
        if (index < 0)
        {
            _label.Visibility = Visibility.Collapsed;
            HoverChanged?.Invoke(null, Rect.Empty);
            return;
        }
        ShowLabel(index);
        HoverChanged?.Invoke(_slots[index].Data, ScreenRectOf(index));
    }

    private void ShowLabel(int index)
    {
        var text = _slots[index].Data.Label;
        _label.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
        if (_labelText.Text != text)
        {
            _labelText.Text = text;
            _label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        }
        MoveLabel(index);
    }

    private void MoveLabel(int index)
    {
        var size = _label.DesiredSize;
        var icon = _base[index] * _targetScale[index];
        var centre = RestRowStart + _offset[index] + _base[index] * _scale[index] / 2;
        var distance = DockGeometry.EdgeMargin + IconInset + icon + 10;
        double x, y;
        switch (_edge)
        {
            case DockEdge.Left:
                x = distance;
                y = Math.Clamp(centre - size.Height / 2, 0, Math.Max(0, _height - size.Height));
                break;
            case DockEdge.Right:
                x = _width - distance - size.Width;
                y = Math.Clamp(centre - size.Height / 2, 0, Math.Max(0, _height - size.Height));
                break;
            default:
                x = Math.Clamp(centre - size.Width / 2, 0, Math.Max(0, _width - size.Width));
                y = _height - distance - size.Height;
                break;
        }
        _labelMove.X = Math.Round(x);
        _labelMove.Y = Math.Round(y);
    }

    /// <summary>The icon at its resting size on screen (physical pixels), the anchor of previews and stacks.</summary>
    public Rect ScreenRectOf(int index)
    {
        if (index < 0 || index >= _slots.Count) return Rect.Empty;
        var size = _base[index] * Math.Max(_scale[index], _targetScale[index]);
        var main = RestRowStart + _targetOffset[index];
        var (x, y) = Corner(main, size, DockGeometry.EdgeMargin + IconInset, size);
        return new Rect(_placement.Window.X + x * _dpi, _placement.Window.Y + y * _dpi, size * _dpi, size * _dpi);
    }

    public Rect ScreenRectOf(DockSlotData slot) => ScreenRectOf(_slots.FindIndex(s => s.Data.Key == slot.Key));

    /// <summary>The capsule on screen (physical pixels).</summary>
    public Rect CapsuleScreenRect() =>
        new(_placement.Window.X + Canvas.GetLeft(_capsule) * _dpi, _placement.Window.Y + Canvas.GetTop(_capsule) * _dpi, _capsule.Width * _dpi, _capsule.Height * _dpi);

    // ------------------------------------------------------------------ show / hide

    private void SetSlideOffset(double fraction)
    {
        var d = _placement.HiddenOffset * fraction;
        _slide.X = _edge switch { DockEdge.Left => -d, DockEdge.Right => d, _ => 0 };
        _slide.Y = _edge == DockEdge.Bottom ? d : 0;
    }

    /// <summary>Slides the dock in (180 ms ease-out) or out towards the edge (ease-in), then hides the window.</summary>
    public void SlideTo(bool shown)
    {
        if (shown == _shown && !_animatingSlide) return;
        _shown = shown;
        if (shown)
        {
            if (!IsVisible) Show();
            BringToFront();
        }
        var property = DockGeometry.IsHorizontal(_edge) ? TranslateTransform.YProperty : TranslateTransform.XProperty;
        var hidden = _placement.HiddenOffset * (_edge == DockEdge.Left ? -1 : 1);
        var animation = new DoubleAnimation(shown ? 0 : hidden, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new CubicEase { EasingMode = shown ? EasingMode.EaseOut : EasingMode.EaseIn },
        };
        _animatingSlide = true;
        animation.Completed += (_, _) =>
        {
            _animatingSlide = false;
            if (_shown != shown) return;
            _slide.BeginAnimation(property, null);
            SetSlideOffset(shown ? 0 : 1);
            if (!shown)
            {
                SetPointer(double.NaN, inside: false);
                Hide();
            }
        };
        _slide.BeginAnimation(property, animation, HandoffBehavior.SnapshotAndReplace);
    }

    /// <summary>Hides at once (quiet mode, dock turned off): no animation.</summary>
    public void HideNow()
    {
        _shown = false;
        _animatingSlide = false;
        _slide.BeginAnimation(TranslateTransform.XProperty, null);
        _slide.BeginAnimation(TranslateTransform.YProperty, null);
        SetSlideOffset(1);
        SetPointer(double.NaN, inside: false);
        Hide();
    }

    // ------------------------------------------------------------------ bounce

    /// <summary>The classic launch bounce of an icon.</summary>
    public void Bounce(string key)
    {
        var s = _slots.FirstOrDefault(v => v.Data.Key == key);
        if (s?.Bounce == null) return;
        var sign = _edge == DockEdge.Left ? 1 : -1;
        var height = _iconSize * 0.42 * sign;
        var a = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(760) };
        a.KeyFrames.Add(new EasingDoubleKeyFrame(height, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(190)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(380)), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(height * 0.45, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(540)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        a.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(760)), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
        s.Bounce.BeginAnimation(DockGeometry.IsHorizontal(_edge) ? TranslateTransform.YProperty : TranslateTransform.XProperty, a);
    }

    // ------------------------------------------------------------------ mouse

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        _demoHold = false;
        var p = e.GetPosition(_canvas);
        var main = MainOf(p);
        SetPointer(main, inside: true);
        UpdateHover(SlotAt(main));
        if (_pressed >= 0 && !_dragging && e.LeftButton == MouseButtonState.Pressed && (p - _pressPoint).Length > DragThreshold)
            BeginInternalDrag(_pressed);
    }

    private void OnLeftDown(object sender, MouseButtonEventArgs e)
    {
        var p = e.GetPosition(_canvas);
        _pressed = SlotAt(MainOf(p));
        _pressPoint = p;
    }

    private void OnLeftUp(object sender, MouseButtonEventArgs e)
    {
        var pressed = _pressed;
        _pressed = -1;
        if (_dragging || pressed < 0 || pressed >= _slots.Count) return;
        if (SlotAt(MainOf(e.GetPosition(_canvas))) == pressed) SlotInvoked?.Invoke(_slots[pressed].Data, MouseButton.Left);
    }

    private void OnOtherButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return;
        var index = SlotAt(MainOf(e.GetPosition(_canvas)));
        if (index >= 0) SlotInvoked?.Invoke(_slots[index].Data, MouseButton.Middle);
        e.Handled = true;
    }

    private void OnRightUp(object sender, MouseButtonEventArgs e)
    {
        var index = SlotAt(MainOf(e.GetPosition(_canvas)));
        ContextMenuRequested?.Invoke(index >= 0 ? _slots[index].Data : null);
        e.Handled = true;
    }

    // ------------------------------------------------------------------ drag and drop

    private void BeginInternalDrag(int index)
    {
        if (index < 0 || index >= _slots.Count) return;
        var slot = _slots[index].Data;
        if (!slot.IsMovable) return;
        _dragging = true;
        _pressed = -1;
        DraggingChanged?.Invoke(true);
        try
        {
            var data = new DataObject(DragFormat, slot.Key);
            var result = DragDrop.DoDragDrop(this, data, DragDropEffects.Move);
            if (result == DragDropEffects.None && DistanceOutsideCapsule() is var distance && DockModel.ShouldUnpin(distance))
                DraggedOut?.Invoke(slot);
        }
        finally
        {
            _dragging = false;
            EndDragFeedback();
            DraggingChanged?.Invoke(false);
        }
    }

    /// <summary>How far (DIP) the pointer is from the resting capsule; 0 when on it.</summary>
    private double DistanceOutsideCapsule()
    {
        var (cx, cy) = DesktopLayerHelper.GetCursorPosition();
        var r = CapsuleScreenRect();
        var dx = Math.Max(0, Math.Max(r.Left - cx, cx - r.Right));
        var dy = Math.Max(0, Math.Max(r.Top - cy, cy - r.Bottom));
        return Math.Sqrt(dx * dx + dy * dy) / _dpi;
    }

    /// <summary>Index among the movable slots of <paramref name="stacks"/>'s section the pointer points at.</summary>
    private int InsertIndex(double pointerMain, bool stacks)
    {
        var index = 0;
        foreach (var s in SectionSlots(stacks))
        {
            var i = _slots.IndexOf(s);
            var centre = RestRowStart + _offset[i] + _base[i] * _scale[i] / 2;
            if (pointerMain > centre) index++;
        }
        return index;
    }

    private IEnumerable<SlotVisual> SectionSlots(bool stacks) =>
        _slots.Where(s => s.Data.Item != null && s.Data.Item.IsStack == stacks);

    /// <summary>Whether the pointer is over the right-hand section (stacks and Recycle Bin).</summary>
    private bool InStackSection(double pointerMain)
    {
        var separator = _slots.FindIndex(s => s.Data.Kind == DockSlotKind.Separator);
        return separator >= 0 && pointerMain > RestRowStart + _offset[separator];
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        var p = e.GetPosition(_canvas);
        var main = MainOf(p);
        SetPointer(main, inside: true);
        var index = SlotAt(main);
        UpdateHover(index);
        e.Effects = DragDropEffects.None;
        var stacks = InStackSection(main);
        if (e.Data.GetDataPresent(DragFormat) && e.Data.GetData(DragFormat) is string key && _slots.FirstOrDefault(s => s.Data.Key == key) is { } dragged)
        {
            if (dragged.Data.Item!.IsStack == stacks)
            {
                e.Effects = DragDropEffects.Move;
                ShowInsertMarker(InsertIndex(main, stacks), stacks);
            }
            else _insertMarker.Visibility = Visibility.Collapsed;
        }
        else if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            var target = index >= 0 ? _slots[index].Data : null;
            if (target?.Kind == DockSlotKind.RecycleBin) e.Effects = DragDropEffects.Move;
            else if (target?.Kind == DockSlotKind.App && DockModel.IsPinnable(target.Entry?.LaunchPath ?? "", false) && !IsFolder(target)) e.Effects = DragDropEffects.Copy;
            else
            {
                e.Effects = DragDropEffects.Link;
                ShowInsertMarker(InsertIndex(main, stacks), stacks);
            }
            if (e.Effects != DragDropEffects.Link) _insertMarker.Visibility = Visibility.Collapsed;
        }
        e.Handled = true;
    }

    private static bool IsFolder(DockSlotData slot) => slot.Entry?.LaunchPath is { } p && System.IO.Directory.Exists(p);

    private void ShowInsertMarker(int index, bool stacks)
    {
        var section = SectionSlots(stacks).ToList();
        double main;
        if (section.Count == 0)
        {
            var anchor = stacks ? _slots.FindIndex(s => s.Data.Kind == DockSlotKind.Separator) : _slots.FindIndex(s => s.Data.Kind is DockSlotKind.App);
            if (anchor < 0) anchor = 0;
            main = _slots.Count == 0 ? RestRowStart : RestRowStart + _offset[anchor] + (stacks ? _base[anchor] * _scale[anchor] + Gap / 2 : -Gap / 2);
        }
        else if (index >= section.Count)
        {
            var last = _slots.IndexOf(section[^1]);
            main = RestRowStart + _offset[last] + _base[last] * _scale[last] + Gap / 2;
        }
        else main = RestRowStart + _offset[_slots.IndexOf(section[index])] - Gap / 2;
        Place(_insertMarker, main - 1.5, 3, DockGeometry.EdgeMargin + 8, DockGeometry.CapsuleThickness(_iconSize) - 16);
        _insertMarker.Visibility = Visibility.Visible;
    }

    private void EndDragFeedback()
    {
        _insertMarker.Visibility = Visibility.Collapsed;
        if (!IsMouseOver) SetPointer(double.NaN, inside: false);
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        var main = MainOf(e.GetPosition(_canvas));
        var index = SlotAt(main);
        var stacks = InStackSection(main);
        EndDragFeedback();
        if (e.Data.GetDataPresent(DragFormat) && e.Data.GetData(DragFormat) is string key && _slots.FirstOrDefault(s => s.Data.Key == key) is { } dragged)
        {
            if (dragged.Data.Item!.IsStack == stacks)
            {
                var section = SectionSlots(stacks).ToList();
                var to = InsertIndex(main, stacks);
                var from = section.IndexOf(dragged);
                if (to > from) to--;
                if (to != from) Reordered?.Invoke(dragged.Data, to);
            }
        }
        else if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            FilesDropped?.Invoke(index >= 0 ? _slots[index].Data : null, InsertIndex(main, stacks), stacks, files);
        }
        e.Handled = true;
    }

    protected override void OnClosed(EventArgs e)
    {
        StopRendering();
        foreach (var s in _slots) s.Detach(_canvas);
        _slots.Clear();
        base.OnClosed(e);
    }

    /// <summary>Sandbox walkthrough: back to rest (no staged hover).</summary>
    internal void DemoRest()
    {
        _demoHold = false;
        SetPointer(double.NaN, inside: false);
    }

    /// <summary>Sandbox walkthrough: the pointer resting over the icon at <paramref name="index"/>, wave settled.</summary>
    internal void DemoHover(int index)
    {
        if (_slots.Count == 0) return;
        index = Math.Clamp(index, 0, _slots.Count - 1);
        var rest = 0.0;
        for (var i = 0; i < index; i++) rest += _base[i] + Gap;
        _demoHold = true;
        IsPointerInside = true;
        _hoverBand.Visibility = Visibility.Visible;
        _pointer = rest + _base[index] / 2;
        ComputeTarget();
        _hovered = -1;
        UpdateHover(index);
        // The real wave: the frame loop eases into the magnified layout, exactly as under the pointer.
        StartRendering();
    }

    // ------------------------------------------------------------------ icons

    private void LoadIcon(SlotVisual s)
    {
        if (s.Image == null || s.Data.IconPath is not { } path) return;
        if (_icons.TryGetValue(path, out var cached))
        {
            s.Image.Source = cached;
            return;
        }
        var px = _iconSize * Math.Max(1, _magnification) * _dpi;
        var size = px <= 48 ? 48 : px <= 64 ? 64 : px <= 96 ? 96 : px <= 128 ? 128 : 256;
        AppHost.Current.Icons.Request(path, size, img =>
        {
            if (img == null) return;
            _icons[path] = img;
            if (s.Data.IconPath == path && s.Image != null) s.Image.Source = img;
        });
    }

    /// <summary>The elements of one icon: its content, transforms, running dot and badge.</summary>
    private sealed class SlotVisual
    {
        private readonly DockWindow _owner;
        private readonly Grid? _root;
        private readonly Border? _badge;
        private readonly TextBlock? _badgeText;

        public SlotVisual(DockWindow owner, DockSlotData data)
        {
            _owner = owner;
            Data = data;
            if (data.Kind == DockSlotKind.Separator)
            {
                Separator = new Rectangle { Fill = DockTheme.Separator(owner._style), IsHitTestVisible = false };
                owner._canvas.Children.Insert(2, Separator);
                return;
            }
            _root = new Grid { IsHitTestVisible = false, Background = Brushes.Transparent };
            var content = CreateContent(owner, data);
            _root.Children.Add(content);
            _badgeText = new TextBlock { FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = DockTheme.Brush("Dock.Badge.Text", false), HorizontalAlignment = HorizontalAlignment.Center };
            _badge = new Border
            {
                Background = DockTheme.Brush("Dock.Badge.Background", false),
                CornerRadius = new CornerRadius(8),
                MinWidth = 16,
                Height = 16,
                Padding = new Thickness(4, 0, 4, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -5, -5, 0),
                Child = _badgeText,
            };
            _root.Children.Add(_badge);
            Bounce = new TranslateTransform();
            var group = new TransformGroup();
            group.Children.Add(Scale);
            group.Children.Add(Move);
            group.Children.Add(Bounce);
            _root.RenderTransform = group;
            owner._canvas.Children.Insert(2, _root);
            Dot = new Border { CornerRadius = new CornerRadius(2.5), Background = DockTheme.Dot(owner._style), IsHitTestVisible = false, Width = 5, Height = 5, RenderTransform = DotMove };
            owner._canvas.Children.Insert(2, Dot);
            Update(data);
            owner.LoadIcon(this);
        }

        public DockSlotData Data { get; private set; }
        public ScaleTransform Scale { get; } = new();
        public TranslateTransform Move { get; } = new();
        public TranslateTransform? Bounce { get; }
        public TranslateTransform DotMove { get; } = new();
        public Border? Dot { get; }
        public Rectangle? Separator { get; }
        public Image? Image { get; private set; }

        private FrameworkElement CreateContent(DockWindow owner, DockSlotData data)
        {
            switch (data.BuiltIn)
            {
                case DockBuiltIn.Launchpad:
                    return DockIcons.Launchpad();
                case DockBuiltIn.Calendar:
                    return owner._calendar.Element.Parent is Panel p ? Detached(p, owner._calendar.Element) : owner._calendar.Element;
                case DockBuiltIn.Weather:
                    return owner._weather.Element.Parent is Panel w ? Detached(w, owner._weather.Element) : owner._weather.Element;
                case DockBuiltIn.Search:
                    return DockIcons.Glyph("\uE721", "Dock.Tile.Search");
                case DockBuiltIn.Dashboard:
                    return new Image
                    {
                        Source = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/DeskVault;component/Assets/DeskVault.png")),
                        Stretch = Stretch.Uniform,
                    };
            }
            if (data.Kind == DockSlotKind.Stack && data.Item?.Kind == DockItemKind.TabStack)
                return DockIcons.Glyph("\uE8F1", "Dock.Tile.Stack");
            if (data.Kind == DockSlotKind.MinimizedWindow) return CreateMinimizedTile(owner, data);
            Image = new Image { Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(Image, BitmapScalingMode.HighQuality);
            return Image;
        }

        private static FrameworkElement Detached(Panel parent, FrameworkElement element)
        {
            parent.Children.Remove(element);
            return element;
        }

        private Viewbox? _window;
        private ImageSource? _thumbnail;

        /// <summary>
        /// A minimised window: its thumbnail with rounded corners (or a small frosted window when it has none), and
        /// the program's icon as an 18 px badge in the bottom-right corner (loaded like any dock icon).
        /// </summary>
        private FrameworkElement CreateMinimizedTile(DockWindow owner, DockSlotData data)
        {
            var grid = new Grid();
            _window = new Viewbox { Stretch = Stretch.Uniform, Margin = new Thickness(2, 4, 2, 4) };
            grid.Children.Add(_window);
            Image = new Image
            {
                Width = 18,
                Height = 18,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, -2, -1),
            };
            RenderOptions.SetBitmapScalingMode(Image, BitmapScalingMode.HighQuality);
            grid.Children.Add(Image);
            ShowWindowPicture(owner, data.Thumbnail);
            return grid;
        }

        /// <summary>The theme or dock style changed: a minimised window's frame and placeholder take the new colours.</summary>
        public void RefreshWindowPicture()
        {
            if (_window != null) ShowWindowPicture(_owner, _thumbnail);
        }

        private void ShowWindowPicture(DockWindow owner, ImageSource? thumbnail)
        {
            if (_window == null) return;
            _thumbnail = thumbnail;
            var dark = DockTheme.IsDarkSurface(owner._style);
            var border = DockTheme.Brush("Dock.Min.Border", dark);
            if (thumbnail is { Width: > 0, Height: > 0 })
            {
                var aspect = Math.Clamp(thumbnail.Width / thumbnail.Height, 0.5, 2.5);
                _window.Child = new Border
                {
                    Width = 100,
                    Height = 100 / aspect,
                    CornerRadius = new CornerRadius(9),
                    BorderThickness = new Thickness(1.5),
                    BorderBrush = border,
                    Background = new ImageBrush(thumbnail) { Stretch = Stretch.UniformToFill },
                };
                return;
            }
            var card = new Grid { Width = 100, Height = 68 };
            card.Children.Add(new Border { CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(1.5), BorderBrush = border, Background = DockTheme.Brush("Dock.Min.Card", dark) });
            card.Children.Add(new Border { Height = 14, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(1.5, 1.5, 1.5, 0), CornerRadius = new CornerRadius(8, 8, 0, 0), Background = DockTheme.Brush("Dock.Min.Bar", dark) });
            _window.Child = card;
        }

        public void Update(DockSlotData data)
        {
            var iconChanged = !string.Equals(data.IconPath, Data.IconPath, StringComparison.OrdinalIgnoreCase);
            Data = data;
            if (_window != null && !ReferenceEquals(data.Thumbnail, _thumbnail)) ShowWindowPicture(_owner, data.Thumbnail);
            if (_badge != null && _badgeText != null)
            {
                _badge.Visibility = data.Badge == null ? Visibility.Collapsed : Visibility.Visible;
                _badgeText.Text = data.Badge ?? "";
            }
            if (Dot != null)
            {
                Dot.Visibility = data.IsRunning ? Visibility.Visible : Visibility.Collapsed;
                var horizontal = DockGeometry.IsHorizontal(_owner._edge);
                var length = data.IsActive ? 14.0 : 5.0;
                Dot.Tag = data.IsActive;
                Dot.Width = horizontal ? length : 5;
                Dot.Height = horizontal ? 5 : length;
            }
            if (iconChanged) _owner.LoadIcon(this);
        }

        public void Resize(double iconSize)
        {
            if (_root == null) return;
            _root.Width = _root.Height = iconSize;
            if (Dot != null) Update(Data);
        }

        public void Detach(Canvas canvas)
        {
            if (_root != null)
            {
                _root.Children.Clear();
                canvas.Children.Remove(_root);
            }
            if (Dot != null) canvas.Children.Remove(Dot);
            if (Separator != null) canvas.Children.Remove(Separator);
        }
    }
}
