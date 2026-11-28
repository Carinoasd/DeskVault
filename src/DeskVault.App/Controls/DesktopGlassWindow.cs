using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DeskVault.Core.Layout;
using DeskVault.Core.Models;
using DeskVault.Win32;

namespace DeskVault.App.Controls;

[Flags]
public enum ResizeEdges
{
    None = 0,
    Left = 1,
    Top = 2,
    Right = 4,
    Bottom = 8,
}

/// <summary>
/// Base for desktop-layer windows (shelf boxes and sticky notes): an independent tool window pinned
/// to HWND_BOTTOM (no Explorer/WorkerW hijacking), positioned in physical pixels for PerMonitorV2,
/// with custom drag / 8-direction resize (8 px grid + edge magnet), roll-up and hover auto-expand.
/// </summary>
public abstract class DesktopGlassWindow : Window
{
    public const double CollapsedHeightDip = 34;

    private IntPtr _hwnd;
    private PixelRect _expandedBounds;
    private bool _collapsed;
    private bool _hoverExpanded;
    private bool _dragHover;
    private ResizeEdges _resizeEdges;
    private bool _dragging;
    private (int X, int Y) _startCursor;
    private PixelRect _startBounds;
    private readonly DispatcherTimer _enterTimer;
    private readonly DispatcherTimer _leaveTimer;
    private bool _aboveDesktop;

    protected DesktopGlassWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = System.Windows.Media.Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SizeToContent = SizeToContent.Manual;
        SetResourceReference(FontFamilyProperty, "DV.FontFamily");
        _enterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _enterTimer.Tick += (_, _) =>
        {
            _enterTimer.Stop();
            // A drag that rests on a rolled-up box opens it (auto-collapse or not) so items can be placed inside.
            if (_collapsed && !_hoverExpanded && ((IsMouseOver && AutoCollapse) || _dragHover)) ExpandTemporarily();
        };
        _leaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _leaveTimer.Tick += (_, _) =>
        {
            _leaveTimer.Stop();
            if (_hoverExpanded && !IsMouseOver && !_dragHover && !_dragging && _resizeEdges == ResizeEdges.None && !IsBusy) CollapseAfterHover();
        };
        // Hidden (Alt+H, double click on the wallpaper): the next show starts on the desktop layer again.
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is false) _aboveDesktop = false;
        };
    }

    /// <summary>True while "show desktop" is active and this window sits right above the desktop.</summary>
    public bool IsAboveDesktop => _aboveDesktop;

    /// <summary>
    /// "Show desktop" (Win+D) brought the desktop in front of this window: show it again right above the desktop,
    /// without activating it, until another program comes forward.
    /// </summary>
    public void ShowAboveDesktop()
    {
        if (_hwnd == IntPtr.Zero || !IsVisible) return;
        _aboveDesktop = true;
        DesktopLayerHelper.ShowAboveDesktop(_hwnd);
    }

    /// <summary>Another program came forward: back to the bottom of the z-order.</summary>
    public void ReturnToDesktopLayer()
    {
        if (!_aboveDesktop) return;
        _aboveDesktop = false;
        if (_hwnd != IntPtr.Zero) DesktopLayerHelper.SendToBottom(_hwnd);
    }

    public IntPtr Handle => _hwnd;

    /// <summary>Supplies the bounds of every other glass window (for magnet snapping).</summary>
    public Func<IEnumerable<PixelRect>>? OtherBounds { get; set; }

    public bool GridSnap { get; set; } = true;
    public bool IsLayoutLocked { get; set; }
    public bool AutoCollapse { get; set; }
    public bool IsCollapsed => _collapsed && !_hoverExpanded;

    /// <summary>The stored roll-up state (also true while a rolled-up box is temporarily expanded by hovering).</summary>
    public bool IsRolledUp => _collapsed;

    public PixelRect ExpandedBounds => _expandedBounds;

    /// <summary>True while a context menu / inline editor is open (prevents auto-collapse).</summary>
    protected virtual bool IsBusy => false;

    /// <summary>Called whenever the persisted geometry changes.</summary>
    protected abstract void OnGeometryCommitted(PixelRect expandedBounds, bool collapsed);

    /// <summary>Called when the visual collapsed state changes (show/hide content).</summary>
    protected abstract void OnCollapsedVisualChanged(bool collapsed);

    public void Initialize(PixelRect bounds, bool collapsed)
    {
        FinishRoll();
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        _expandedBounds = bounds;
        _collapsed = collapsed;
        OnCollapsedVisualChanged(collapsed);
        ApplyBounds();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        DesktopLayerHelper.ApplyToolWindowStyle(_hwnd);
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // While "show desktop" is active the window stays above the desktop instead of being forced to the bottom.
        if (!_aboveDesktop) DesktopLayerHelper.HandleMessage(msg, lParam);
        return IntPtr.Zero;
    }

    public double ScaleAt(PixelRect r)
    {
        var m = DesktopLayerHelper.MonitorFromPhysicalPoint((int)(r.X + r.Width / 2), (int)(r.Y + Math.Min(r.Height, 40) / 2));
        return m?.DpiScale ?? 1;
    }

    protected PixelRect WorkAreaAt(int x, int y) =>
        DesktopLayerHelper.MonitorFromPhysicalPoint(x, y)?.WorkArea ?? new PixelRect(0, 0, SystemParameters.PrimaryScreenWidth, SystemParameters.PrimaryScreenHeight);

    private PixelRect VisibleBounds()
    {
        if (!_collapsed || _hoverExpanded) return _expandedBounds;
        return _expandedBounds with { Height = Math.Round(CollapsedHeightDip * ScaleAt(_expandedBounds)) };
    }

    private void ApplyBounds()
    {
        if (_hwnd == IntPtr.Zero) return;
        DesktopLayerHelper.SetWindowBounds(_hwnd, VisibleBounds());
        if (!_aboveDesktop) DesktopLayerHelper.SendToBottom(_hwnd);
    }

    /// <summary>Moves/resizes from outside (layout styles, snapshots, monitor changes).</summary>
    public void SetBounds(PixelRect expanded, bool collapsed, bool persist)
    {
        FinishRoll();
        _expandedBounds = expanded;
        _hoverExpanded = false;
        if (_collapsed != collapsed)
        {
            _collapsed = collapsed;
            OnCollapsedVisualChanged(collapsed);
        }
        ApplyBounds();
        if (persist) OnGeometryCommitted(_expandedBounds, _collapsed);
    }

    public PixelRect CurrentPhysicalBounds() => _hwnd == IntPtr.Zero ? VisibleBounds() : DesktopLayerHelper.GetWindowBounds(_hwnd);

    public void ToggleCollapse() => SetCollapsed(!_collapsed);

    public void SetCollapsed(bool collapsed)
    {
        var contentWasShown = !_collapsed || _hoverExpanded;
        _hoverExpanded = false;
        _collapsed = collapsed;
        OnGeometryCommitted(_expandedBounds, _collapsed);
        void Apply()
        {
            OnCollapsedVisualChanged(collapsed);
            ApplyBounds();
        }
        // Rolling up a box that is only open while hovered, or opening one that is: nothing visible changes.
        if (contentWasShown == !collapsed) Apply();
        else AnimateRoll(collapsed, Apply);
    }

    private void ExpandTemporarily()
    {
        _hoverExpanded = true;
        AnimateRoll(false, () =>
        {
            OnCollapsedVisualChanged(false);
            ApplyBounds();
        });
    }

    private void CollapseAfterHover()
    {
        _hoverExpanded = false;
        AnimateRoll(true, () =>
        {
            OnCollapsedVisualChanged(true);
            ApplyBounds();
        });
    }

    // ------------------------------------------------------------- roll-up animation

    private const int RollMilliseconds = 160;
    private Action? _rollFinish;
    private int _rollToken;

    /// <summary>Applies the end state of a roll that is still animating.</summary>
    private void FinishRoll()
    {
        var finish = _rollFinish;
        _rollFinish = null;
        finish?.Invoke();
    }

    /// <summary>
    /// Rolls the window up to its title bar or down again with a short eased clip, never resizing the window on every
    /// frame: rolling up shrinks the visible part and then the window; rolling down grows the window and then reveals
    /// the content. Applied at once when the window is hidden or Windows' "animate controls and elements inside
    /// windows" setting is off.
    /// </summary>
    private void AnimateRoll(bool collapse, Action applyState)
    {
        FinishRoll();
        var root = Content as FrameworkElement;
        if (root == null || !IsVisible || _hwnd == IntPtr.Zero || !SystemParameters.ClientAreaAnimation || root.ActualWidth <= 0)
        {
            applyState();
            return;
        }
        var fullDip = Math.Max(CollapsedHeightDip, _expandedBounds.Height / ScaleAt(_expandedBounds));
        var closed = new Rect(0, 0, root.ActualWidth, CollapsedHeightDip);
        var open = new Rect(0, 0, root.ActualWidth, fullDip);
        var radius = TryFindResource("Glass.CornerRadius") is CornerRadius r ? r.TopLeft : 8;
        var clip = new RectangleGeometry(collapse ? open : closed, radius, radius);
        root.Clip = clip;
        if (!collapse) applyState();
        var token = ++_rollToken;
        _rollFinish = () =>
        {
            clip.BeginAnimation(RectangleGeometry.RectProperty, null);
            root.Clip = null;
            if (collapse) applyState();
        };
        var animation = new RectAnimation(collapse ? open : closed, collapse ? closed : open, TimeSpan.FromMilliseconds(RollMilliseconds))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        animation.Completed += (_, _) =>
        {
            if (token == _rollToken) FinishRoll();
        };
        clip.BeginAnimation(RectangleGeometry.RectProperty, animation);
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        _leaveTimer.Stop();
        if (_collapsed && AutoCollapse && !_hoverExpanded) _enterTimer.Start();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _enterTimer.Stop();
        if (_hoverExpanded) _leaveTimer.Start();
    }

    /// <summary>Re-arms the hover collapse after a menu or dialog closes.</summary>
    protected void RearmAutoCollapse()
    {
        if (_hoverExpanded && !IsMouseOver) _leaveTimer.Start();
    }

    // WPF raises DragLeave + DragEnter when the pointer moves between child elements (both inside one OLE
    // callback), and DragLeave alone when it leaves the window or the drag is cancelled.

    protected override void OnDragEnter(DragEventArgs e)
    {
        base.OnDragEnter(e);
        if (_dragHover) return;
        _dragHover = true;
        _leaveTimer.Stop();
        if (_collapsed && !_hoverExpanded)
        {
            _enterTimer.Interval = TimeSpan.FromMilliseconds(450);
            _enterTimer.Start();
        }
    }

    protected override void OnDragLeave(DragEventArgs e)
    {
        base.OnDragLeave(e);
        EndDragHover();
    }

    protected override void OnDrop(DragEventArgs e)
    {
        base.OnDrop(e);
        EndDragHover();
    }

    private void EndDragHover()
    {
        _dragHover = false;
        _enterTimer.Stop();
        _enterTimer.Interval = TimeSpan.FromMilliseconds(150);
        if (_hoverExpanded) _leaveTimer.Start();
    }

    // ------------------------------------------------------------- drag & resize

    // Measured once when a move or resize starts: the other windows (magnet edges), the monitors (work areas) and
    // the DPI scale. Mouse moves then only read the cursor and do arithmetic, with no monitor or window queries.
    private PixelRect[] _gestureOthers = Array.Empty<PixelRect>();
    private IReadOnlyList<MonitorDescriptor> _gestureMonitors = Array.Empty<MonitorDescriptor>();
    private double _gestureScale = 1;
    private MoveGesture? _move;
    private ResizeGesture? _resize;

    /// <summary>Smallest size a box or note can be resized to (DIP).</summary>
    private const double MinResizeWidth = 180, MinResizeHeight = 120;

    private void BeginGesture()
    {
        _startCursor = DesktopLayerHelper.GetCursorPosition();
        _gestureOthers = OtherBounds?.Invoke().ToArray() ?? Array.Empty<PixelRect>();
        _gestureMonitors = DesktopLayerHelper.GetMonitors();
        _gestureScale = ScaleAt(_startBounds);
        _move = _dragging ? new MoveGesture(_startBounds, _startCursor, _gestureOthers, GestureWorkArea, _gestureScale) : null;
        _resize = _resizeEdges == ResizeEdges.None
            ? null
            : new ResizeGesture(_startBounds, _startCursor, _resizeEdges.HasFlag(ResizeEdges.Left), _resizeEdges.HasFlag(ResizeEdges.Top),
                _resizeEdges.HasFlag(ResizeEdges.Right), _resizeEdges.HasFlag(ResizeEdges.Bottom), _gestureOthers, GestureWorkArea,
                _gestureScale, MinResizeWidth, MinResizeHeight);
    }

    /// <summary>Work area of the monitor under the point, from the monitors measured when the gesture started.</summary>
    private PixelRect GestureWorkArea(int x, int y)
    {
        MonitorDescriptor? nearest = null;
        var best = double.MaxValue;
        foreach (var m in _gestureMonitors)
        {
            var b = m.Bounds;
            var dx = x < b.Left ? b.Left - x : x >= b.Right ? x - b.Right + 1 : 0;
            var dy = y < b.Top ? b.Top - y : y >= b.Bottom ? y - b.Bottom + 1 : 0;
            var distance = dx * dx + dy * dy;
            if (distance >= best) continue;
            best = distance;
            nearest = m;
            if (distance == 0) break;
        }
        return nearest?.WorkArea ?? WorkAreaAt(x, y);
    }

    /// <summary>Starts moving the window (call from the title bar's MouseLeftButtonDown).</summary>
    public void BeginMove(MouseButtonEventArgs e)
    {
        if (IsLayoutLocked || e.ClickCount > 1) return;
        _dragging = true;
        _resizeEdges = ResizeEdges.None;
        _startBounds = VisibleBounds();
        BeginGesture();
        CaptureMouse();
        e.Handled = true;
    }

    public void BeginResize(ResizeEdges edges, MouseButtonEventArgs e)
    {
        if (IsLayoutLocked || (_collapsed && !_hoverExpanded)) return;
        _resizeEdges = edges;
        _dragging = false;
        _startBounds = _expandedBounds;
        BeginGesture();
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!IsMouseCaptured || (!_dragging && _resizeEdges == ResizeEdges.None)) return;
        var (cx, cy) = DesktopLayerHelper.GetCursorPosition();
        if (_dragging)
        {
            // Pixel for pixel with the pointer (only the magnet holds it; the grid applies on release). Only the
            // position changes: no size, no z-order, no DPI or monitor query, and only when it really moved.
            if (_move?.MoveTo((cx, cy)) is not { } p) return;
            _expandedBounds = _expandedBounds with { X = p.X, Y = p.Y };
            DesktopLayerHelper.MoveWindow(_hwnd, p.X, p.Y);
            return;
        }
        // Resizing: the moving edges follow the pointer pixel for pixel (magnet and minimum size only; the grid
        // applies on release), and the window is resized only when its bounds really change.
        if (_resize?.ResizeTo((cx, cy)) is not { } bounds) return;
        _expandedBounds = bounds;
        DesktopLayerHelper.SetWindowBounds(_hwnd, bounds);
    }

    /// <summary>
    /// The move ends: the window settles on the 8 px grid when grid snapping is on (the magnet still wins near an
    /// edge or a neighbour). Nothing happens after a plain click.
    /// </summary>
    private void SettleMove()
    {
        var move = _move;
        _move = null;
        if (move?.Release(GridSnap) is not { } p) return;
        _expandedBounds = _expandedBounds with { X = p.X, Y = p.Y };
        DesktopLayerHelper.MoveWindow(_hwnd, p.X, p.Y);
    }

    /// <summary>The resize ends: the moved edges settle on the 8 px grid the same way (the magnet still wins).</summary>
    private void SettleResize()
    {
        var resize = _resize;
        _resize = null;
        if (resize?.Release(GridSnap) is not { } bounds) return;
        _expandedBounds = bounds;
        DesktopLayerHelper.SetWindowBounds(_hwnd, bounds);
    }

    /// <summary>Settles whichever gesture is running (on release, or when the mouse capture is lost).</summary>
    private void SettleGesture()
    {
        if (_dragging) SettleMove();
        else if (_resizeEdges != ResizeEdges.None) SettleResize();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!_dragging && _resizeEdges == ResizeEdges.None) return;
        SettleGesture();
        _dragging = false;
        _resizeEdges = ResizeEdges.None;
        ReleaseMouseCapture();
        // WPF may adapt the size after crossing monitors with different DPI; persist what Windows reports.
        var actual = DesktopLayerHelper.GetWindowBounds(_hwnd);
        _expandedBounds = _expandedBounds with { X = actual.X, Y = actual.Y, Width = actual.Width };
        if (!_collapsed || _hoverExpanded) _expandedBounds = _expandedBounds with { Height = actual.Height };
        if (!_aboveDesktop) DesktopLayerHelper.SendToBottom(_hwnd);
        OnGeometryCommitted(_expandedBounds, _collapsed);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_dragging || _resizeEdges != ResizeEdges.None)
        {
            SettleGesture();
            _dragging = false;
            _resizeEdges = ResizeEdges.None;
            OnGeometryCommitted(_expandedBounds, _collapsed);
        }
    }

    /// <summary>Attach to the eight transparent resize borders (Tag = "Left", "TopRight", ...).</summary>
    protected void OnResizeGripDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement fe || fe.Tag is not string tag) return;
        var edges = ResizeEdges.None;
        if (tag.Contains("Left")) edges |= ResizeEdges.Left;
        if (tag.Contains("Right")) edges |= ResizeEdges.Right;
        if (tag.Contains("Top")) edges |= ResizeEdges.Top;
        if (tag.Contains("Bottom")) edges |= ResizeEdges.Bottom;
        BeginResize(edges, e);
    }
}
