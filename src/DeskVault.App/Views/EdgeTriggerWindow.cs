using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DeskVault.Core.Models;
using DeskVault.Win32;

namespace DeskVault.App.Views;

/// <summary>
/// 2 px transparent topmost strip on the outer screen edge. It only reacts to native OLE file drags
/// (no global mouse hook): a drag resting on it for 250 ms slides the drop shelf out. Plain mouse
/// movement makes the strip step aside for a moment so clicks reach the window underneath.
/// </summary>
public sealed class EdgeTriggerWindow : Window
{
    private readonly DispatcherTimer _dwell = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly DispatcherTimer _stepAside = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    private readonly PixelRect _strip;
    private IntPtr _hwnd;

    public EdgeTriggerWindow(PixelRect strip, bool isLeftEdge, MonitorDescriptor monitor)
    {
        _strip = strip;
        IsLeftEdge = isLeftEdge;
        Monitor = monitor;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        AllowDrop = true;
        Width = 2;
        Height = 100;
        _dwell.Tick += (_, _) =>
        {
            _dwell.Stop();
            Triggered?.Invoke(this, EventArgs.Empty);
        };
        _stepAside.Tick += (_, _) =>
        {
            _stepAside.Stop();
            Visibility = Visibility.Visible;
            Place();
        };
        DragEnter += (_, e) =>
        {
            e.Effects = DragDropEffects.Copy;
            if (e.Data.GetDataPresent(DataFormats.FileDrop)) _dwell.Start();
            e.Handled = true;
        };
        DragOver += (_, e) =>
        {
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;
        };
        DragLeave += (_, _) => _dwell.Stop();
        Drop += (_, e) =>
        {
            _dwell.Stop();
            if (e.Data.GetData(DataFormats.FileDrop) is string[] files) FilesDropped?.Invoke(this, files);
        };
        MouseEnter += (_, _) =>
        {
            // Not a drag: get out of the way so scrollbars / edges of maximized windows stay clickable.
            Visibility = Visibility.Hidden;
            _stepAside.Start();
        };
    }

    public bool IsLeftEdge { get; }
    public MonitorDescriptor Monitor { get; }

    public event EventHandler? Triggered;
    public event EventHandler<string[]>? FilesDropped;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        DesktopLayerHelper.ApplyToolWindowStyle(_hwnd, noActivate: true);
        Place();
    }

    private void Place()
    {
        if (_hwnd == IntPtr.Zero) return;
        DesktopLayerHelper.SetWindowBounds(_hwnd, _strip);
        DesktopLayerHelper.BringToTopmost(_hwnd);
    }

    protected override void OnClosed(EventArgs e)
    {
        _dwell.Stop();
        _stepAside.Stop();
        base.OnClosed(e);
    }
}
