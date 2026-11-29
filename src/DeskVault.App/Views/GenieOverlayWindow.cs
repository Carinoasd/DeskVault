using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using DeskVault.Core.Dock;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Win32;

namespace DeskVault.App.Views;

/// <summary>
/// The genie minimise (280 ms) and restore (240 ms) animation, drawn by DeskVault itself above everything: a
/// borderless, transparent, topmost window that never activates and lets every click through (WS_EX_TRANSPARENT |
/// WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE), sized to the window and the dock slot only. The window's in-memory picture is
/// the texture of a 13 × 17 vertex mesh (Viewport3D, orthographic camera); each CompositionTarget.Rendering frame only
/// writes the new vertex positions (GenieMeshMath into preallocated arrays, swapped between two point collections) and
/// the opacity. When the animation ends (or after a safety timeout) the frame loop stops, the mesh, its texture and the
/// window are released at once; an animation still running when DeskVault exits is closed by the exit list.
/// </summary>
public sealed class GenieOverlayWindow : Window
{
    public static readonly TimeSpan MinimizeDuration = TimeSpan.FromMilliseconds(280);
    public static readonly TimeSpan RestoreDuration = TimeSpan.FromMilliseconds(240);

    private static int _live;

    private readonly ImageSource _picture;
    private readonly PixelRect _window;
    private readonly Point _target;
    private readonly DockEdge _edge;
    private readonly bool _restore;
    private readonly DockMinimizeEffect _effect;
    private readonly Action? _finished;
    private readonly PixelRect _frame;
    private readonly double[] _xs = new double[GenieMeshMath.VertexCount];
    private readonly double[] _ys = new double[GenieMeshMath.VertexCount];
    private Point3DCollection _shown = new(GenieMeshMath.VertexCount);
    private Point3DCollection _spare = new(GenieMeshMath.VertexCount);
    private readonly MeshGeometry3D _mesh = new();
    private readonly GeometryModel3D _model = new();
    private readonly Viewport3D _viewport = new() { IsHitTestVisible = false };
    private readonly Stopwatch _clock = new();
    private readonly DispatcherTimer _safety = new();
    private PixelRect _sourceDip;
    private Point _targetDip;
    private IntPtr _hwnd;
    private IDisposable? _exitToken;
    private bool _rendering;
    private bool _done;
    private bool _closed;

    /// <summary>Animations on screen now (sandbox checks: 0 once they are over).</summary>
    public static int LiveCount => Volatile.Read(ref _live);

    /// <summary>Sandbox walkthrough: the next animation stops at this progress (for a screenshot) until <see cref="DemoRelease"/>.</summary>
    internal static double? DemoHold { get; set; }

    private static GenieOverlayWindow? _held;

    /// <summary>Sandbox walkthrough: ends the held animation.</summary>
    internal static void DemoRelease()
    {
        var held = _held;
        _held = null;
        held?.Finish();
    }

    private GenieOverlayWindow(ImageSource picture, PixelRect window, Point target, DockEdge edge, bool restore, DockMinimizeEffect effect, Action? finished)
    {
        _picture = picture;
        _window = window;
        _target = target;
        _edge = effect == DockMinimizeEffect.Scale ? DockEdge.Bottom : edge;
        _restore = restore;
        _effect = effect;
        _finished = finished;
        // Only the area the picture moves through: the window and the dock slot.
        var left = Math.Min(window.Left, target.X - 32);
        var top = Math.Min(window.Top, target.Y - 32);
        var right = Math.Max(window.Right, target.X + 32);
        var bottom = Math.Max(window.Bottom, target.Y + 32);
        _frame = new PixelRect(Math.Floor(left) - 2, Math.Floor(top) - 2, Math.Ceiling(right - left) + 4, Math.Ceiling(bottom - top) + 4);

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Focusable = false;
        IsHitTestVisible = false;
        Title = "DeskVault Genie";
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -32000;
        Top = -32000;
        Width = 1;
        Height = 1;

        for (var i = 0; i < GenieMeshMath.VertexCount; i++)
        {
            _shown.Add(new Point3D());
            _spare.Add(new Point3D());
        }
        var indices = new Int32Collection(GenieMeshMath.Rows * GenieMeshMath.Columns * 6);
        var texture = new PointCollection(GenieMeshMath.VertexCount);
        const int stride = GenieMeshMath.Columns + 1;
        for (var r = 0; r <= GenieMeshMath.Rows; r++)
            for (var c = 0; c <= GenieMeshMath.Columns; c++)
            {
                var (u, v) = GenieMeshMath.TextureAt(r, c, _edge);
                texture.Add(new Point(u, v));
                if (r == GenieMeshMath.Rows || c == GenieMeshMath.Columns) continue;
                var i = r * stride + c;
                indices.Add(i);
                indices.Add(i + stride);
                indices.Add(i + 1);
                indices.Add(i + 1);
                indices.Add(i + stride);
                indices.Add(i + stride + 1);
            }
        _mesh.TriangleIndices = indices;
        _mesh.TextureCoordinates = texture;
        _mesh.Positions = _shown;
        var material = new DiffuseMaterial(new ImageBrush(picture) { Stretch = Stretch.Fill });
        _model.Geometry = _mesh;
        _model.Material = material;
        _model.BackMaterial = material;
        var scene = new Model3DGroup();
        scene.Children.Add(new AmbientLight(Colors.White));
        scene.Children.Add(_model);
        _viewport.Children.Add(new ModelVisual3D { Content = scene });
        Content = _viewport;

        _safety.Interval = (restore ? RestoreDuration : MinimizeDuration) + TimeSpan.FromMilliseconds(600);
        _safety.Tick += (_, _) => Finish();
    }

    /// <summary>
    /// Plays the animation of <paramref name="picture"/> between <paramref name="window"/> and the dock slot at
    /// <paramref name="target"/> (both physical pixels): into the slot, or out of it when <paramref name="restore"/>.
    /// <paramref name="finished"/> runs when it is over (at once for the None effect or a degenerate window).
    /// </summary>
    public static GenieOverlayWindow? Play(ImageSource picture, PixelRect window, Point target, DockEdge edge, bool restore, DockMinimizeEffect effect, Action? finished)
    {
        if (effect == DockMinimizeEffect.None || window.Width < 8 || window.Height < 8 || !double.IsFinite(target.X) || !double.IsFinite(target.Y))
        {
            finished?.Invoke();
            return null;
        }
        var overlay = new GenieOverlayWindow(picture, window, target, edge, restore, effect, finished);
        overlay.Start();
        return overlay;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        // WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_LAYERED: clicks go straight through.
        DesktopLayerHelper.ApplyClickThroughStyle(_hwnd);
    }

    private void Start()
    {
        Interlocked.Increment(ref _live);
        _exitToken = ExitResources.Shared.Register("Genie animation overlay", () =>
        {
            if (Dispatcher.CheckAccess()) Finish();
            else Dispatcher.BeginInvoke(Finish);
        });
        Show();
        DesktopLayerHelper.SetWindowBounds(_hwnd, _frame, keepZOrder: false);
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        if (dpi <= 0 || !double.IsFinite(dpi)) dpi = 1;
        var width = _frame.Width / dpi;
        var height = _frame.Height / dpi;
        _viewport.Width = width;
        _viewport.Height = height;
        // World: x to the right, y up (screen y is negated); the camera looks straight down at the whole frame.
        _viewport.Camera = new OrthographicCamera(new Point3D(width / 2, -height / 2, 10), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), width);
        _sourceDip = new PixelRect((_window.X - _frame.X) / dpi, (_window.Y - _frame.Y) / dpi, _window.Width / dpi, _window.Height / dpi);
        _targetDip = new Point((_target.X - _frame.X) / dpi, (_target.Y - _frame.Y) / dpi);
        if (DemoHold is { } hold)
        {
            DemoHold = null;
            Draw(hold);
            _held = this;
            return;
        }
        Draw(_restore ? 1 : 0);
        _clock.Start();
        _rendering = true;
        CompositionTarget.Rendering += OnRendering;
        _safety.Start();
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var duration = _restore ? RestoreDuration : MinimizeDuration;
        var progress = Math.Min(1, _clock.Elapsed.TotalMilliseconds / duration.TotalMilliseconds);
        Draw(_restore ? 1 - progress : progress);
        if (progress >= 1) Finish();
    }

    /// <summary>One frame: the vertex positions for progress <paramref name="t"/> (0 = the window, 1 = in the dock).</summary>
    private void Draw(double t)
    {
        if (_effect == DockMinimizeEffect.Scale) GenieMeshMath.ComputeScale(_sourceDip, _targetDip.X, _targetDip.Y, t, _xs, _ys);
        else GenieMeshMath.Compute(_sourceDip, _targetDip.X, _targetDip.Y, _edge, t, _xs, _ys);
        var next = _spare;
        for (var i = 0; i < _xs.Length; i++) next[i] = new Point3D(_xs[i], -_ys[i], 0);
        _spare = _shown;
        _shown = next;
        _mesh.Positions = next;
        _viewport.Opacity = GenieMeshMath.Opacity(t);
    }

    private void Finish()
    {
        if (_done) return;
        _done = true;
        StopRendering();
        Close();
        _finished?.Invoke();
    }

    private void StopRendering()
    {
        _safety.Stop();
        _clock.Stop();
        if (!_rendering) return;
        _rendering = false;
        CompositionTarget.Rendering -= OnRendering;
    }

    protected override void OnClosed(EventArgs e)
    {
        // Closed by DeskVault shutting down as well: never close again from the exit list.
        _done = true;
        StopRendering();
        // Released at once: the mesh, its texture (the window's picture) and the scene.
        _mesh.Positions = null;
        _mesh.TextureCoordinates = null;
        _mesh.TriangleIndices = null;
        _model.Material = null;
        _model.BackMaterial = null;
        _model.Geometry = null;
        _viewport.Children.Clear();
        _exitToken?.Dispose();
        _exitToken = null;
        if (!_closed)
        {
            _closed = true;
            Interlocked.Decrement(ref _live);
        }
        base.OnClosed(e);
    }
}
