using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DeskVault.App.Services;
using DeskVault.App.ViewModels;
using DeskVault.Core.Models;
using DeskVault.Win32;

namespace DeskVault.App.Views;

/// <summary>Screen-edge file shelf ("Dropover" for Windows): collect, then drag out / copy / zip.</summary>
public partial class DropShelfWindow
{
    private readonly DropShelfViewModel _vm;
    private readonly DispatcherTimer _autoHide = new() { Interval = TimeSpan.FromMilliseconds(1600) };
    private Point _press;
    private object? _pressed;
    private bool _draggingOut;
    private IntPtr _hwnd;

    public DropShelfWindow(DropShelfViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();
        _autoHide.Tick += (_, _) =>
        {
            _autoHide.Stop();
            if (!_vm.IsPinned && !IsMouseOver && !_draggingOut) HideShelf();
        };
        MouseLeave += (_, _) => { if (!_vm.IsPinned) _autoHide.Start(); };
        MouseEnter += (_, _) => _autoHide.Stop();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        DesktopLayerHelper.ApplyToolWindowStyle(_hwnd, noActivate: true);
    }

    /// <summary>Slides in next to a screen edge (vertically centred) or near the cursor.</summary>
    public void ShowAt(MonitorDescriptor monitor, bool leftEdge, (int X, int Y)? nearCursor = null)
    {
        if (!IsVisible) Show();
        _hwnd = new WindowInteropHelper(this).Handle;
        var scale = monitor.DpiScale;
        var w = Width * scale;
        var h = Height * scale;
        var work = monitor.WorkArea;
        double x, y;
        if (nearCursor is { } c)
        {
            x = Math.Clamp(c.X - w / 2, work.Left, work.Right - w);
            y = Math.Clamp(c.Y - h / 2, work.Top, work.Bottom - h);
        }
        else
        {
            x = leftEdge ? work.Left : work.Right - w;
            y = work.Top + (work.Height - h) / 2;
        }
        DesktopLayerHelper.SetWindowBounds(_hwnd, new PixelRect(x, y, w, h), keepZOrder: false);
        DesktopLayerHelper.BringToTopmost(_hwnd);
        var from = nearCursor != null ? 0 : (leftEdge ? -60 : 60);
        Slide.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty,
            new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        if (!_vm.IsPinned && !IsMouseOver) _autoHide.Start();
    }

    public void HideShelf()
    {
        _autoHide.Stop();
        Hide();
    }

    private void OnCloseClick(object sender, RoutedEventArgs e)
    {
        _vm.IsPinned = false;
        HideShelf();
    }

    // -------------------------------------------------------------- drop in

    private void OnDragOverWindow(object sender, DragEventArgs e)
    {
        _autoHide.Stop();
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) && !_draggingOut ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnDropWindow(object sender, DragEventArgs e)
    {
        if (_draggingOut) return;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) _vm.Add(files);
        e.Handled = true;
    }

    // -------------------------------------------------------------- drag out

    private bool MovedEnough(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        return Math.Abs(p.X - _press.X) >= SystemParameters.MinimumHorizontalDragDistance
               || Math.Abs(p.Y - _press.Y) >= SystemParameters.MinimumVerticalDragDistance;
    }

    private void DragOut(DependencyObject source, IReadOnlyCollection<string> paths)
    {
        var existing = paths.Where(p => System.IO.File.Exists(p) || System.IO.Directory.Exists(p)).ToArray();
        if (existing.Length == 0) return;
        _draggingOut = true;
        try
        {
            var data = new DataObject(DataFormats.FileDrop, existing);
            // Copy only: the shelf holds references and must never move the originals.
            DragDrop.DoDragDrop(source, data, DragDropEffects.Copy | DragDropEffects.Link);
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            Core.Infrastructure.AppLogger.Warn("Drop shelf drag failed", ex);
        }
        finally
        {
            _draggingOut = false;
            _pressed = null;
        }
        if (!_vm.IsPinned && !IsMouseOver) _autoHide.Start();
    }

    private void OnRowMouseDown(object sender, MouseButtonEventArgs e)
    {
        _pressed = (sender as FrameworkElement)?.DataContext;
        _press = e.GetPosition(this);
    }

    private void OnRowMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _pressed is not DropShelfEntryViewModel entry || !MovedEnough(e)) return;
        DragOut((DependencyObject)sender, new[] { entry.Path });
    }

    private void OnRowMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (_pressed is DropShelfEntryViewModel entry && !_draggingOut && e.ClickCount == 1 && !MovedEnough(e))
            ShellActions.Reveal(entry.Path);
        _pressed = null;
    }

    private void OnDragAllMouseDown(object sender, MouseButtonEventArgs e)
    {
        _pressed = "all";
        _press = e.GetPosition(this);
        e.Handled = true;
    }

    private void OnDragAllMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || !Equals(_pressed, "all") || !MovedEnough(e)) return;
        DragOut((DependencyObject)sender, _vm.Queue.Paths);
    }

    private void OnZipMouseDown(object sender, MouseButtonEventArgs e)
    {
        _pressed = "zip";
        _press = e.GetPosition(this);
        e.Handled = true;
    }

    private void OnZipMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || !Equals(_pressed, "zip") || !MovedEnough(e) || _vm.ZipPath == null) return;
        DragOut((DependencyObject)sender, new[] { _vm.ZipPath });
    }

    // -------------------------------------------------------------- actions

    private void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is DropShelfEntryViewModel entry) _vm.Remove(entry.Path);
    }

    private void OnCopyClick(object sender, RoutedEventArgs e) => _vm.CopyAllToClipboard();

    private async void OnZipClick(object sender, RoutedEventArgs e) => await _vm.PackAsync();

    private void OnClearClick(object sender, RoutedEventArgs e) => _vm.Clear();
}
