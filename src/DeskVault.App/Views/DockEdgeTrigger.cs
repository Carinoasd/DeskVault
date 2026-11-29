using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using DeskVault.Core.Models;
using DeskVault.Win32;

namespace DeskVault.App.Views;

/// <summary>
/// The 2 px strip along the screen edge, exactly as long as the tucked-away dock (the rest of the edge stays free for
/// the Windows taskbar's own auto-hide). Resting the pointer on it for 120 ms, or dragging files onto it, slides the
/// dock out. No global mouse hook: the strip is an ordinary transparent topmost window. A pointer that only passes by
/// steps it aside for a moment, so a click on the edge still reaches the window underneath.
/// </summary>
public sealed class DockEdgeTrigger : Window
{
    private readonly DispatcherTimer _dwell = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly DispatcherTimer _stepAside = new() { Interval = TimeSpan.FromMilliseconds(900) };
    private PixelRect _strip;
    private IntPtr _hwnd;

    public DockEdgeTrigger(MonitorDescriptor monitor, PixelRect strip)
    {
        Monitor = monitor;
        _strip = strip;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        AllowDrop = true;
        Width = 2;
        Height = 2;
        Title = "DeskVault Dock Edge";
        _dwell.Tick += (_, _) =>
        {
            _dwell.Stop();
            if (IsMouseOver) Triggered?.Invoke(this, EventArgs.Empty);
            else StepAside();
        };
        _stepAside.Tick += (_, _) =>
        {
            _stepAside.Stop();
            if (Visibility == Visibility.Hidden && Armed) Visibility = Visibility.Visible;
            Place();
        };
        MouseEnter += (_, _) => _dwell.Start();
        MouseLeave += (_, _) =>
        {
            if (!_dwell.IsEnabled) return;
            _dwell.Stop();
            StepAside();
        };
        DragEnter += (_, e) =>
        {
            e.Effects = DragDropEffects.Copy;
            Triggered?.Invoke(this, EventArgs.Empty);
            e.Handled = true;
        };
    }

    public MonitorDescriptor Monitor { get; }

    /// <summary>Whether the strip should be on screen (the dock is tucked away and not quiet).</summary>
    public bool Armed { get; private set; }

    public event EventHandler? Triggered;

    public void Arm(bool armed)
    {
        Armed = armed;
        if (armed)
        {
            if (!IsVisible) Show();
            Visibility = Visibility.Visible;
            Place();
        }
        else
        {
            _dwell.Stop();
            if (IsVisible) Hide();
        }
    }

    public void MoveTo(PixelRect strip)
    {
        _strip = strip;
        Place();
    }

    private void StepAside()
    {
        Visibility = Visibility.Hidden;
        _stepAside.Start();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        DesktopLayerHelper.ApplyToolWindowStyle(_hwnd, noActivate: true);
        // WPF applies Windows' suggested rectangle on a DPI change; the strip's own place wins.
        HwndSource.FromHwnd(_hwnd)?.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool _) =>
        {
            if (msg == 0x02E0) Dispatcher.BeginInvoke(Place, DispatcherPriority.Loaded);
            return IntPtr.Zero;
        });
        Place();
    }

    private void Place()
    {
        if (_hwnd == IntPtr.Zero || _strip.Width <= 0 || _strip.Height <= 0) return;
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
