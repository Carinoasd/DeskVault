using System.Globalization;
using System.Windows;
using System.Windows.Controls;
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
/// The weather card above the dock's weather tile: the place, the temperature in large type, the weather in words,
/// how warm it feels, humidity, today's low and high, when it was fetched, and buttons to fetch it again or change the
/// city. Without a report it says why (no city yet, not found, offline) instead. Closes when it loses the focus.
/// </summary>
public sealed class DockWeatherPopup : Window
{
    private readonly Border _card = new() { CornerRadius = new CornerRadius(14), BorderThickness = new Thickness(1), Padding = new Thickness(18, 14, 18, 14), MinWidth = 260 };
    private readonly TextBlock _place = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 300 };
    private readonly TextBlock _temperature = new() { FontSize = 40, FontWeight = FontWeights.Light, Margin = new Thickness(0, 2, 12, 0) };
    private readonly TextBlock _word = new() { FontSize = 15, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _feels = new() { FontSize = 12.5 };
    private readonly TextBlock _humidity = new() { FontSize = 12.5 };
    private readonly TextBlock _range = new() { FontSize = 12.5 };
    private readonly TextBlock _updated = new() { FontSize = 11.5, Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _status = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, MaxWidth = 280, Margin = new Thickness(0, 6, 0, 4) };
    private readonly StackPanel _details = new();
    private readonly Wpf.Ui.Controls.Button _refresh = new() { Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary, Margin = new Thickness(0, 0, 8, 0) };
    private readonly Wpf.Ui.Controls.Button _city = new() { Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary };
    private readonly TranslateTransform _rise = new();
    private IntPtr _hwnd;
    private Rect _anchor;
    private MonitorDescriptor? _monitor;
    private DockEdge _edge;

    public DockWeatherPopup()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        Title = "DeskVault Weather";
        FontFamily = (FontFamily)Application.Current.FindResource("DV.FontFamily");

        var now = new StackPanel { Orientation = Orientation.Horizontal };
        now.Children.Add(_temperature);
        now.Children.Add(_word);
        var rows = new StackPanel { Margin = new Thickness(0, 4, 0, 0) };
        rows.Children.Add(_feels);
        rows.Children.Add(_humidity);
        rows.Children.Add(_range);
        _details.Children.Add(now);
        _details.Children.Add(rows);
        _details.Children.Add(_updated);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(_refresh);
        buttons.Children.Add(_city);
        var body = new StackPanel();
        body.Children.Add(_place);
        body.Children.Add(_details);
        body.Children.Add(_status);
        body.Children.Add(buttons);
        _card.Child = body;
        _card.RenderTransform = _rise;
        Content = _card;

        _refresh.Click += (_, _) => _ = AppHost.Current.Weather?.RefreshAsync();
        _city.Click += (_, _) => ChangeCity();
        Deactivated += (_, _) => Dismiss();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Escape) return;
            Dismiss();
            e.Handled = true;
        };
        ThemeService.ThemeChanged += OnThemeChanged;
        if (AppHost.Current.Weather is { } weather) weather.Changed += OnWeatherChanged;
        ApplyColours();
    }

    public bool IsOpen => IsVisible;

    public event EventHandler? Dismissed;

    private void OnThemeChanged(object? sender, EventArgs e) => ApplyColours();

    private void OnWeatherChanged(object? sender, EventArgs e)
    {
        if (!IsVisible) return;
        Fill();
        Relayout();
    }

    private void ApplyColours()
    {
        var app = Application.Current.Resources;
        _card.Background = app["Popup.Background"] as Brush;
        _card.BorderBrush = app["Popup.Border"] as Brush;
        var text = app["Popup.Text"] as Brush;
        var sub = app["Popup.SubText"] as Brush;
        foreach (var t in new[] { _place, _temperature, _word }) t.Foreground = text;
        foreach (var t in new[] { _feels, _humidity, _range, _updated, _status }) t.Foreground = sub;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        DesktopLayerHelper.ApplyToolWindowStyle(_hwnd);
    }

    public void ShowFor(Rect anchor, MonitorDescriptor monitor, DockEdge edge)
    {
        _anchor = anchor;
        _monitor = monitor;
        _edge = edge;
        Fill();
        if (!IsVisible) Show();
        Relayout();
        Activate();
        var horizontal = DockGeometry.IsHorizontal(edge);
        var from = edge == DockEdge.Left ? -14.0 : 14.0;
        _rise.BeginAnimation(horizontal ? TranslateTransform.YProperty : TranslateTransform.XProperty,
            new DoubleAnimation(from, 0, TimeSpan.FromMilliseconds(160)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
    }

    /// <summary>The card's text from the weather service's current state.</summary>
    private void Fill()
    {
        var weather = AppHost.Current.Weather;
        var s = AppHost.Current.Settings;
        var f = s.DockWeatherUseFahrenheit;
        var report = weather?.Report;
        _place.Text = weather?.PlaceName is { Length: > 0 } place ? place : s.DockWeatherCity.Length > 0 ? s.DockWeatherCity : Loc.T("S.Weather.Title");
        _refresh.Content = Loc.T("S.Weather.Refresh");
        _city.Content = Loc.T("S.Weather.ChangeCity");
        _refresh.IsEnabled = s.DockWeatherCity.Length > 0;
        if (report != null)
        {
            _details.Visibility = Visibility.Visible;
            _temperature.Text = WeatherModel.Degrees(report.TemperatureC, f);
            _word.Text = WeatherModel.Label(report.Kind, report.IsDay, Loc.Current);
            _feels.Text = Loc.T("S.Weather.Feels") + "  " + WeatherModel.Degrees(report.ApparentC, f);
            _humidity.Text = Loc.T("S.Weather.Humidity") + "  " + report.Humidity.ToString(CultureInfo.InvariantCulture) + "%";
            _range.Text = Loc.T("S.Weather.Today") + "  " + WeatherModel.Degrees(report.MinC, f) + " – " + WeatherModel.Degrees(report.MaxC, f);
            _updated.Text = Loc.F("S.Weather.Updated", report.FetchedAt.ToString("HH:mm", CultureInfo.InvariantCulture));
        }
        else _details.Visibility = Visibility.Collapsed;
        var status = weather?.State switch
        {
            WeatherState.NoCity => Loc.T("S.Weather.NoCity"),
            WeatherState.NotFound => Loc.F("S.Weather.NotFound", s.DockWeatherCity),
            WeatherState.Loading => Loc.T("S.Weather.Loading"),
            WeatherState.Offline => Loc.T("S.Weather.Offline"),
            _ => "",
        };
        _status.Text = status;
        _status.Visibility = status.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ChangeCity()
    {
        var s = AppHost.Current.Settings;
        Dismiss();
        if (InputDialog.Ask(Loc.T("S.Weather.CityPrompt"), s.DockWeatherCity, Loc.T("S.Weather.ChangeCity")) is not { } city) return;
        s.DockWeatherCity = WeatherModel.CleanCity(city);
        AppHost.Current.SaveSettings();
    }

    /// <summary>Sized to its content now and placed over the weather tile (the window is reused).</summary>
    private void Relayout()
    {
        if (_monitor is not { } monitor || _hwnd == IntPtr.Zero) return;
        SizeToContent = SizeToContent.WidthAndHeight;
        _card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var dpi = monitor.DpiScale > 0 ? monitor.DpiScale : 1;
        var w = Math.Ceiling(_card.DesiredSize.Width * dpi);
        var h = Math.Ceiling(_card.DesiredSize.Height * dpi);
        var work = monitor.WorkArea;
        var gap = 16 * dpi;
        double x, y;
        switch (_edge)
        {
            case DockEdge.Left:
                x = _anchor.Right + gap;
                y = DockPreviewLayout.CentredOver(_anchor.Top + _anchor.Height / 2, h, work.Top, work.Bottom);
                break;
            case DockEdge.Right:
                x = _anchor.Left - gap - w;
                y = DockPreviewLayout.CentredOver(_anchor.Top + _anchor.Height / 2, h, work.Top, work.Bottom);
                break;
            default:
                x = DockPreviewLayout.CentredOver(_anchor.Left + _anchor.Width / 2, w, work.Left, work.Right);
                y = _anchor.Top - gap - h;
                break;
        }
        DesktopLayerHelper.SetWindowBounds(_hwnd, new PixelRect(Math.Round(x), Math.Round(y), w, h), keepZOrder: false);
        UpdateLayout();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        if (IsVisible) Dispatcher.BeginInvoke(Relayout, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    public void Dismiss()
    {
        if (!IsVisible) return;
        Hide();
        Dismissed?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnClosed(EventArgs e)
    {
        ThemeService.ThemeChanged -= OnThemeChanged;
        if (AppHost.Current.Weather is { } weather) weather.Changed -= OnWeatherChanged;
        base.OnClosed(e);
    }
}
