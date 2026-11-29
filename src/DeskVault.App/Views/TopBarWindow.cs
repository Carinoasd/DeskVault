using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DeskVault.App.Services;
using DeskVault.Core.Dock;
using DeskVault.Core.Models;
using DeskVault.Win32;

namespace DeskVault.App.Views;

public enum TopBarAction { Menu, Search, Launchpad, Quiet, Volume, Clock }

/// <summary>
/// The macOS-style top bar (off by default): a 28 DIP strip along the top of a monitor in the dock's style and theme,
/// with a 1 px line below. Left: DeskVault's icon (its menu) and the foreground program's name in bold. Right, each
/// part can be turned off: network speed (up and down on two lines), CPU and memory use, the search, launchpad, quiet
/// and volume buttons, and the date and time. Topmost and never activated (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE). In
/// "always show" it reserves its height like any docked toolbar, so maximised windows start below it; otherwise it
/// slides down in 120 ms when called back and up again when left.
/// </summary>
public sealed class TopBarWindow : Window
{
    public static readonly TimeSpan SlideDuration = TimeSpan.FromMilliseconds(120);
    private const int WM_DPICHANGED = 0x02E0;

    private readonly Border _bar = new() { BorderThickness = new Thickness(0, 0, 0, 1) };
    private readonly TranslateTransform _slide = new();
    private readonly TextBlock _app = new()
    {
        FontSize = 13,
        FontWeight = FontWeights.Bold,
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
        MaxWidth = 420,
        Margin = new Thickness(6, 0, 0, 1),
    };
    private readonly TextBlock _up = Small();
    private readonly TextBlock _down = Small();
    private readonly TextBlock _cpu = Small();
    private readonly TextBlock _mem = Small();
    private readonly TextBlock _clock = new() { FontSize = 12.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly FrameworkElement _network;
    private readonly FrameworkElement _system;
    private readonly FrameworkElement _shortcuts;
    private readonly FrameworkElement _clockPart;
    private readonly TextBlock _quietGlyph;
    private readonly List<TextBlock> _glyphs = new();
    private IntPtr _hwnd;
    private HwndSource? _source;
    private TopBarReservation? _reservation;
    private bool _shown = true;
    private bool _closing;
    private long _placedAt;
    private Brush _hover = Brushes.Transparent;

    public TopBarWindow(MonitorDescriptor monitor, bool reserve)
    {
        Monitor = monitor;
        Reserves = reserve;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Title = "DeskVault Top Bar";
        WindowStartupLocation = WindowStartupLocation.Manual;
        FontFamily = (FontFamily)Application.Current.FindResource("DV.FontFamily");
        Left = -32000;
        Top = -32000;
        Width = 400;
        Height = TopBarLayout.Height;

        var logo = new Image
        {
            Source = new BitmapImage(new Uri("pack://application:,,,/DeskVault;component/Assets/DeskVault.png")),
            Width = 16,
            Height = 16,
        };
        RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
        var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(Clickable(logo, TopBarAction.Menu, "DeskVault"));
        left.Children.Add(_app);

        _network = TwoLines(_up, _down);
        _system = TwoLines(_cpu, _mem);
        var shortcuts = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 0, 4, 0) };
        shortcuts.Children.Add(Clickable(Glyph("\uE721"), TopBarAction.Search, Loc.T("S.TopBar.Search")));
        shortcuts.Children.Add(Clickable(Glyph("\uE8FC"), TopBarAction.Launchpad, Loc.T("S.Dock.Launchpad")));
        _quietGlyph = Glyph("\uE708");
        shortcuts.Children.Add(Clickable(_quietGlyph, TopBarAction.Quiet, Loc.T("S.TopBar.Quiet")));
        shortcuts.Children.Add(Clickable(Glyph("\uE767"), TopBarAction.Volume, Loc.T("S.TopBar.Volume")));
        _shortcuts = shortcuts;
        _clockPart = Clickable(_clock, TopBarAction.Clock, null);
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(_network);
        right.Children.Add(_system);
        right.Children.Add(_shortcuts);
        right.Children.Add(_clockPart);

        var grid = new Grid { Margin = new Thickness(8, 0, 8, 0) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 2);
        grid.Children.Add(left);
        grid.Children.Add(right);
        _bar.Child = grid;
        _bar.RenderTransform = _slide;
        Content = _bar;
        MouseEnter += (_, _) => PointerInsideChanged?.Invoke(true);
        MouseLeave += (_, _) => PointerInsideChanged?.Invoke(false);
    }

    public MonitorDescriptor Monitor { get; private set; }

    /// <summary>"Always show": the bar holds its strip like a docked toolbar.</summary>
    public bool Reserves { get; }

    /// <summary>Sandbox runs: the bar never takes room from the real screen (other programs' windows are never moved).</summary>
    internal static bool NoReservation { get; set; }

    public bool IsShown => _shown;

    /// <summary>The program name shown (sandbox checks).</summary>
    public string AppName => _app.Text;

    public event Action<TopBarAction, TopBarWindow>? ActionRequested;

    public event Action<bool>? PointerInsideChanged;

    /// <summary>The shell reports a full-screen program opening (true) or closing (false) on the bar's monitor.</summary>
    public event Action<bool>? FullScreenAppChanged;

    private static TextBlock Small() => new() { FontSize = 9.5, LineHeight = 11.5, LineStackingStrategy = LineStackingStrategy.BlockLineHeight };

    private static FrameworkElement TwoLines(TextBlock top, TextBlock bottom)
    {
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0), MinWidth = 64 };
        panel.Children.Add(top);
        panel.Children.Add(bottom);
        return panel;
    }

    private TextBlock Glyph(string glyph)
    {
        var text = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
        _glyphs.Add(text);
        return text;
    }

    private Border Clickable(UIElement content, TopBarAction action, string? tip)
    {
        var border = new Border
        {
            Child = content,
            Padding = new Thickness(7, 3, 7, 3),
            CornerRadius = new CornerRadius(5),
            Background = Brushes.Transparent,
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = tip,
        };
        border.MouseEnter += (_, _) => border.Background = _hover;
        border.MouseLeave += (_, _) => border.Background = Brushes.Transparent;
        border.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            ActionRequested?.Invoke(action, this);
        };
        return border;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        DesktopLayerHelper.ApplyToolWindowStyle(_hwnd, noActivate: true);
        _source = HwndSource.FromHwnd(_hwnd);
        _source?.AddHook(WndProc);
        if (Reserves && !NoReservation) _reservation = new TopBarReservation(_hwnd);
        Place();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if ((uint)msg == TopBarReservation.CallbackMessage && TopBarReservation.CallbackMessage != 0)
        {
            switch (wParam.ToInt32())
            {
                // Another toolbar or the taskbar moved: take the strip again (not in answer to our own placing).
                case TopBarReservation.ABN_POSCHANGED when Environment.TickCount64 - _placedAt > 500:
                    Dispatcher.BeginInvoke(Place);
                    break;
                case TopBarReservation.ABN_FULLSCREENAPP:
                    FullScreenAppChanged?.Invoke(lParam != IntPtr.Zero);
                    break;
            }
            handled = true;
        }
        else if (msg == WM_DPICHANGED)
        {
            Dispatcher.BeginInvoke(Place, DispatcherPriority.Loaded);
        }
        return IntPtr.Zero;
    }

    /// <summary>Takes the top of its monitor (the reserved strip in "always show").</summary>
    public void Place()
    {
        if (_hwnd == IntPtr.Zero || _closing) return;
        var dpi = Monitor.DpiScale > 0 ? Monitor.DpiScale : 1;
        var height = (int)Math.Round(TopBarLayout.Height * dpi);
        var rect = _reservation != null ? _reservation.Reserve(Monitor.Bounds, height) : TopBarLayout.BarRect(Monitor.Bounds, dpi);
        _placedAt = Environment.TickCount64;
        DesktopLayerHelper.SetWindowBounds(_hwnd, rect, keepZOrder: false);
        DesktopLayerHelper.BringToTopmost(_hwnd);
    }

    public void MoveTo(MonitorDescriptor monitor)
    {
        Monitor = monitor;
        Place();
    }

    /// <summary>Slides the bar down (120 ms, ease-out) or up (ease-in, then hidden).</summary>
    public void SetShown(bool shown)
    {
        if (_closing || (shown == _shown && IsVisible == shown)) return;
        _shown = shown;
        var height = ActualHeight > 0 ? ActualHeight : TopBarLayout.Height;
        if (shown)
        {
            if (!IsVisible) Show();
            Place();
            _slide.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(-height, 0, SlideDuration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
            return;
        }
        var up = new DoubleAnimation(-height, SlideDuration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn } };
        up.Completed += (_, _) =>
        {
            if (!_shown && !_closing) Hide();
        };
        _slide.BeginAnimation(TranslateTransform.YProperty, up);
    }

    public void ApplyColours(DockStyle style, bool quietOn)
    {
        var dark = DockTheme.IsDarkSurface(style);
        _bar.Background = DockTheme.Brush($"TopBar.{style}.Background", ThemeService.IsDark);
        _bar.BorderBrush = DockTheme.Brush("TopBar.Border", dark);
        _hover = DockTheme.Brush("TopBar.Hover", dark);
        var text = DockTheme.Brush("TopBar.Text", dark);
        var sub = DockTheme.Brush("TopBar.SubText", dark);
        _app.Foreground = text;
        _clock.Foreground = text;
        foreach (var t in new[] { _up, _down, _cpu, _mem }) t.Foreground = sub;
        foreach (var g in _glyphs) g.Foreground = text;
        _quietGlyph.Foreground = quietOn ? DockTheme.Brush("TopBar.Active", dark) : text;
    }

    /// <summary>Which parts of the right side are on.</summary>
    public void ApplyParts(bool network, bool system, bool shortcuts, bool clock)
    {
        _network.Visibility = network ? Visibility.Visible : Visibility.Collapsed;
        _system.Visibility = system ? Visibility.Visible : Visibility.Collapsed;
        _shortcuts.Visibility = shortcuts ? Visibility.Visible : Visibility.Collapsed;
        _clockPart.Visibility = clock ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SetAppName(string name) => _app.Text = name;

    public void SetMetrics(string up, string down, string cpu, string memory)
    {
        _up.Text = up;
        _down.Text = down;
        _cpu.Text = cpu;
        _mem.Text = memory;
    }

    public void SetClock(string text) => _clock.Text = text;

    /// <summary>Exit list: gives the reserved strip back (any thread).</summary>
    public void ReleaseReservation() => _reservation?.Dispose();

    protected override void OnClosed(EventArgs e)
    {
        _closing = true;
        _slide.BeginAnimation(TranslateTransform.YProperty, null);
        _reservation?.Dispose();
        _reservation = null;
        _source?.RemoveHook(WndProc);
        _source = null;
        base.OnClosed(e);
    }
}
