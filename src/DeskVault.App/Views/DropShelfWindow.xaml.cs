using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DeskVault.App.Controls;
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
    private DropShelfEntryViewModel? _hoveredRow;

    public DropShelfWindow(DropShelfViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();
        // Floats above browsers and the dashboard: the nearly opaque pop-up palette of the dashboard theme, not the
        // translucent desktop glass of the boxes.
        ThemeService.ApplyPopupPalette(this);
        ThemeService.ThemeChanged += OnThemeChanged;
        Closed += (_, _) => ThemeService.ThemeChanged -= OnThemeChanged;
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
        // Activatable (the clipboard search box and the Space preview need the keyboard); it still never takes the
        // focus on its own: ShowActivated is false and it slides in without activation.
        DesktopLayerHelper.ApplyToolWindowStyle(_hwnd);
    }

    /// <summary>Slides in next to a screen edge (vertically centred) or near the cursor.</summary>
    /// <param name="activate">Alt+W: take the keyboard (search, Space preview). Edge drags never activate it.</param>
    public void ShowAt(MonitorDescriptor monitor, bool leftEdge, (int X, int Y)? nearCursor = null, bool activate = false)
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
        if (activate) Activate();
    }

    public void HideShelf()
    {
        _autoHide.Stop();
        Hide();
    }

    private void OnThemeChanged(object? sender, EventArgs e) => ThemeService.ApplyPopupPalette(this);

    /// <summary>Holding the empty part of the header moves the shelf (the tab switch and the buttons keep their clicks).</summary>
    private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left || e.ClickCount > 1) return;
        e.Handled = true;
        _autoHide.Stop();
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // The button was already released.
        }
        if (!_vm.IsPinned && !IsMouseOver) _autoHide.Start();
    }

    /// <summary>
    /// The wheel over the two tabs switches between files and clipboard history (as over a box's tab strip); over the
    /// lists it scrolls them as usual.
    /// </summary>
    private void OnTabStripWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        _vm.IsClipboardTab = e.Delta < 0;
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

    // -------------------------------------------------------------- quick preview and row menu

    private void OnRowMouseEnter(object sender, MouseEventArgs e) => _hoveredRow = (sender as FrameworkElement)?.DataContext as DropShelfEntryViewModel;

    private void PreviewEntry(DropShelfEntryViewModel? entry)
    {
        var paths = _vm.Items.Select(i => i.Path).ToList();
        if (paths.Count == 0) return;
        var index = entry == null ? 0 : Math.Max(0, paths.IndexOf(entry.Path));
        _autoHide.Stop();
        QuickPreviewWindow.ShowFor(paths, index);
    }

    private void OnRowRightClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not DropShelfEntryViewModel entry) return;
        e.Handled = true;
        new MenuBuilder()
            .Item("S.Preview.Quick", "\uE7B3", () => PreviewEntry(entry), gesture: "Space")
            .Item("S.Item.Reveal", "\uE838", () => ShellActions.Reveal(entry.Path))
            .Item("S.Item.CopyPath", "\uE8C8", () => ShellActions.CopyPath(entry.Path))
            .Separator()
            .Item("S.Drop.Remove", "\uE711", () => _vm.Remove(entry.Path))
            .Open(null);
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (ClipSearch.IsKeyboardFocusWithin)
        {
            if (e.Key == Key.Escape)
            {
                if (_vm.ClipQuery.Length > 0) _vm.ClipQuery = "";
                else HideShelf();
                e.Handled = true;
            }
            return;
        }
        switch (e.Key)
        {
            case Key.Space when !_vm.IsClipboardTab && Keyboard.Modifiers == ModifierKeys.None:
                PreviewEntry(_hoveredRow);
                e.Handled = true;
                break;
            case Key.Escape:
                _vm.IsPinned = false;
                HideShelf();
                e.Handled = true;
                break;
        }
    }

    // -------------------------------------------------------------- clipboard tab

    private static ClipboardHistoryService? ClipHistory => AppHost.Current.ClipboardHistory;

    private static ClipEntryViewModel? ClipOf(object sender) => (sender as FrameworkElement)?.DataContext as ClipEntryViewModel;

    /// <summary>A click writes the entry back to the clipboard (text as plain text).</summary>
    private void OnClipClick(object sender, MouseButtonEventArgs e)
    {
        if (ClipOf(sender) is not { } clip) return;
        e.Handled = true;
        if (ClipHistory?.CopyBack(clip.Entry) == true) ToastService.ShowInfo(Loc.T("S.Clip.Copied"), clip.Preview);
    }

    private void OnClipPinClick(object sender, RoutedEventArgs e)
    {
        if (ClipOf(sender) is not { } clip) return;
        e.Handled = true;
        AppHost.Current.Repository.SetClipPinned(clip.Entry.Id, !clip.IsPinned);
    }

    private void OnClipRightClick(object sender, MouseButtonEventArgs e)
    {
        if (ClipOf(sender) is not { } clip) return;
        e.Handled = true;
        new MenuBuilder()
            .Item(clip.IsText ? "S.Clip.CopyPlain" : "S.Clip.CopyImage", "\uE8C8", () => OnClipClick(sender, e))
            .Item(clip.IsPinned ? "S.Clip.Unpin" : "S.Clip.Pin", clip.IsPinned ? "\uE77A" : "\uE718",
                () => AppHost.Current.Repository.SetClipPinned(clip.Entry.Id, !clip.IsPinned))
            .Separator()
            .Item("S.Common.Delete", "\uE74D", () => ClipHistory?.Delete(clip.Entry))
            .Open(null);
    }

    private void OnClipPauseClick(object sender, RoutedEventArgs e) => ClipHistory?.SetPaused(!AppHost.Current.Settings.ClipboardPaused);

    private void OnClipClearClick(object sender, RoutedEventArgs e) => ClipHistory?.ClearUnpinned();

    private void OnClipEnableClick(object sender, RoutedEventArgs e)
    {
        AppHost.Current.Settings.ClipboardHistoryEnabled = true;
        AppHost.Current.SaveSettings();
    }
}
