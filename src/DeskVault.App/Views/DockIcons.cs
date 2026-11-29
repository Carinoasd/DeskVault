using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeskVault.App.Services;
using DeskVault.Core.Dock;

namespace DeskVault.App.Views;

/// <summary>
/// Vector tiles for the dock's built-in icons (launchpad rocket, live calendar, search, shelf-tab stacks). Drawn at
/// 64 × 64 inside a Viewbox, so they stay sharp at any size and any magnification.
/// </summary>
public static class DockIcons
{
    private const double Design = 64;
    private const double Radius = 14;

    // A rocket pointing up-right (24 × 24 units): body, window, fins and flame.
    private static readonly Geometry RocketBody = Frozen("M12,2.2 C15.6,5.2 16.6,9.4 15.4,14.6 L8.6,14.6 C7.4,9.4 8.4,5.2 12,2.2 Z");
    private static readonly Geometry RocketWindow = Frozen("M12,7.2 A1.9,1.9 0 1 1 11.99,7.2 Z");
    private static readonly Geometry RocketFins = Frozen("M8.9,10.8 L5.6,15.2 L8.9,15.2 Z M15.1,10.8 L18.4,15.2 L15.1,15.2 Z");
    private static readonly Geometry RocketFlame = Frozen("M10.2,15.6 L12,20.6 L13.8,15.6 Z");

    private static Geometry Frozen(string data)
    {
        var g = Geometry.Parse(data);
        g.Freeze();
        return g;
    }

    private static Viewbox Box(UIElement content) => new()
    {
        Child = new Grid { Width = Design, Height = Design, Children = { content } },
        Stretch = Stretch.Uniform,
    };

    private static Border Tile(string backgroundKey, UIElement? child = null) => new()
    {
        CornerRadius = new CornerRadius(Radius),
        Background = DockTheme.Brush(backgroundKey, false),
        BorderBrush = DockTheme.Brush("Dock.Glass.Highlight", true),
        BorderThickness = new Thickness(1),
        Child = child,
    };

    public static FrameworkElement Launchpad()
    {
        var white = DockTheme.Brush("Dock.Tile.Glyph", false);
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(new System.Windows.Shapes.Path { Data = RocketFlame, Fill = DockTheme.Brush("Dock.Calendar.Strip", false) });
        canvas.Children.Add(new System.Windows.Shapes.Path { Data = RocketFins, Fill = white });
        canvas.Children.Add(new System.Windows.Shapes.Path { Data = RocketBody, Fill = white });
        canvas.Children.Add(new System.Windows.Shapes.Path { Data = RocketWindow, Fill = DockTheme.Brush("Dock.Tile.Launchpad", false) });
        var rocket = new Viewbox
        {
            Child = canvas,
            Margin = new Thickness(12),
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new RotateTransform(40),
        };
        return Box(Tile("Dock.Tile.Launchpad", rocket));
    }

    public static FrameworkElement Glyph(string glyph, string backgroundKey) =>
        Box(Tile(backgroundKey, new TextBlock
        {
            Text = glyph,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 30,
            Foreground = DockTheme.Brush("Dock.Tile.Glyph", false),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        }));

    /// <summary>The live calendar: month on a red strip, today's date in bold below.</summary>
    public sealed class Calendar
    {
        private readonly TextBlock _month = new()
        {
            FontSize = 13,
            FontWeight = FontWeights.SemiBold,
            Foreground = DockTheme.Brush("Dock.Calendar.StripText", false),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };

        private readonly TextBlock _day = new()
        {
            FontSize = 32,
            FontWeight = FontWeights.Bold,
            Foreground = DockTheme.Brush("Dock.Calendar.Day", false),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, -2, 0, 0),
        };

        public Calendar()
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(19) });
            grid.RowDefinitions.Add(new RowDefinition());
            var strip = new Border { Background = DockTheme.Brush("Dock.Calendar.Strip", false), CornerRadius = new CornerRadius(Radius, Radius, 0, 0), Child = _month };
            Grid.SetRow(_day, 1);
            grid.Children.Add(strip);
            grid.Children.Add(_day);
            Element = Box(new Border
            {
                CornerRadius = new CornerRadius(Radius),
                Background = DockTheme.Brush("Dock.Calendar.Tile", false),
                BorderBrush = DockTheme.Brush("Dock.Flat.Border", false),
                BorderThickness = new Thickness(1),
                Child = grid,
                ClipToBounds = true,
            });
            Update(DateTime.Now);
        }

        public FrameworkElement Element { get; }

        public void Update(DateTime today)
        {
            _month.Text = DockCalendar.MonthLabel(today, Loc.Current);
            _day.Text = today.Day.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// The live weather tile (only while the weather is turned on): a sky for the current weather with the sun, moon,
    /// clouds, rain, snow, fog or lightning drawn on it, and the short word for it at the bottom ("晴", "多雲", "Rain").
    /// The temperature is shown by the dock's red badge.
    /// </summary>
    public sealed class Weather
    {
        private readonly Border _tile = new() { CornerRadius = new CornerRadius(Radius), BorderThickness = new Thickness(1), ClipToBounds = true };
        private readonly Canvas _art = new() { Width = Design, Height = Design };
        private readonly TextBlock _word = new() { FontSize = 12.5, FontWeight = FontWeights.SemiBold };

        public Weather()
        {
            var grid = new Grid();
            grid.Children.Add(_art);
            grid.Children.Add(new Viewbox
            {
                Child = _word,
                StretchDirection = StretchDirection.DownOnly,
                MaxWidth = Design - 8,
                Height = 15,
                VerticalAlignment = VerticalAlignment.Bottom,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 4),
            });
            _tile.Child = grid;
            _tile.BorderBrush = DockTheme.Brush("Dock.Glass.Highlight", true);
            Element = Box(_tile);
            Update(null, true, "--");
        }

        public FrameworkElement Element { get; }

        /// <summary>Draws <paramref name="kind"/> (null: no report yet, a grey sky) with <paramref name="word"/> below.</summary>
        public void Update(WeatherKind? kind, bool isDay, string word)
        {
            var sky = SkyKey(kind, isDay);
            var top = (Color)ColorConverter.ConvertFromString(DockTheme.Hex($"Weather.{sky}.Top", false));
            var bottom = (Color)ColorConverter.ConvertFromString(DockTheme.Hex($"Weather.{sky}.Bottom", false));
            // The sky reaches its deep colour above the word, so the word always sits on it (WCAG AA, audited).
            var gradient = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
            gradient.GradientStops.Add(new GradientStop(top, 0));
            gradient.GradientStops.Add(new GradientStop(bottom, 0.68));
            gradient.GradientStops.Add(new GradientStop(bottom, 1));
            gradient.Freeze();
            _tile.Background = gradient;
            _word.Foreground = DockTheme.Brush("Weather.Text", false);
            _word.Text = word;
            _art.Children.Clear();
            switch (kind)
            {
                case WeatherKind.Clear when isDay:
                    Sun(32, 23, 11);
                    break;
                case WeatherKind.Clear:
                    Moon(32, 23, 11);
                    break;
                case WeatherKind.PartlyCloudy:
                    if (isDay) Sun(24, 18, 9);
                    else Moon(24, 18, 9);
                    Cloud(35, 30, 1, "Weather.Cloud");
                    break;
                case WeatherKind.Cloudy:
                    Cloud(24, 21, 0.8, "Weather.CloudFar");
                    Cloud(36, 29, 1, "Weather.Cloud");
                    break;
                case WeatherKind.Fog:
                    Cloud(32, 18, 0.9, "Weather.Cloud");
                    for (var i = 0; i < 3; i++) Bar(14 + i * 3, 31 + i * 5, 36 - i * 6, "Weather.Fog");
                    break;
                case WeatherKind.Drizzle:
                    Cloud(32, 19, 1, "Weather.Cloud");
                    for (var i = 0; i < 3; i++) Drop(22 + i * 10, 33, 3, "Weather.Rain");
                    break;
                case WeatherKind.Rain:
                    Cloud(32, 19, 1, "Weather.Cloud");
                    for (var i = 0; i < 4; i++) Drop(19 + i * 9, 32, 7, "Weather.Rain");
                    break;
                case WeatherKind.Snow:
                    Cloud(32, 19, 1, "Weather.Cloud");
                    for (var i = 0; i < 3; i++) Flake(22 + i * 10, 36 + (i % 2) * 3);
                    break;
                case WeatherKind.Thunder:
                    Cloud(32, 18, 1, "Weather.CloudDark");
                    Bolt(30, 29);
                    break;
                default:
                    Cloud(32, 23, 1, "Weather.CloudFar");
                    break;
            }
        }

        /// <summary>The palette name of the sky behind a kind of weather (a clear night has its own).</summary>
        public static string SkyKey(WeatherKind? kind, bool isDay) => kind switch
        {
            null => "None",
            WeatherKind.Clear => isDay ? "ClearDay" : "ClearNight",
            _ => kind.Value.ToString(),
        };

        private void Add(UIElement shape, double left, double top)
        {
            Canvas.SetLeft(shape, left);
            Canvas.SetTop(shape, top);
            _art.Children.Add(shape);
        }

        private void Sun(double cx, double cy, double r)
        {
            var gold = DockTheme.Brush("Weather.Sun", false);
            for (var i = 0; i < 8; i++)
            {
                var angle = i * Math.PI / 4;
                _art.Children.Add(new System.Windows.Shapes.Line
                {
                    X1 = cx + Math.Cos(angle) * (r + 3),
                    Y1 = cy + Math.Sin(angle) * (r + 3),
                    X2 = cx + Math.Cos(angle) * (r + 7),
                    Y2 = cy + Math.Sin(angle) * (r + 7),
                    Stroke = gold,
                    StrokeThickness = 2.4,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                });
            }
            Add(new System.Windows.Shapes.Ellipse { Width = r * 2, Height = r * 2, Fill = gold }, cx - r, cy - r);
        }

        private void Moon(double cx, double cy, double r)
        {
            var moon = new CombinedGeometry(GeometryCombineMode.Exclude,
                new EllipseGeometry(new Point(cx, cy), r, r),
                new EllipseGeometry(new Point(cx + r * 0.55, cy - r * 0.45), r * 0.85, r * 0.85));
            moon.Freeze();
            _art.Children.Add(new System.Windows.Shapes.Path { Data = moon, Fill = DockTheme.Brush("Weather.Moon", false) });
        }

        /// <summary>A cloud centred at (cx, cy), about 30 × 16 units at scale 1.</summary>
        private void Cloud(double cx, double cy, double scale, string colourKey)
        {
            var group = new GeometryGroup { FillRule = FillRule.Nonzero };
            group.Children.Add(new EllipseGeometry(new Point(cx - 8 * scale, cy + 2 * scale), 8 * scale, 6.5 * scale));
            group.Children.Add(new EllipseGeometry(new Point(cx + 1 * scale, cy - 3 * scale), 9.5 * scale, 9 * scale));
            group.Children.Add(new EllipseGeometry(new Point(cx + 9.5 * scale, cy + 2.5 * scale), 7 * scale, 6 * scale));
            group.Children.Add(new RectangleGeometry(new Rect(cx - 8 * scale, cy + 1 * scale, 17.5 * scale, 7.5 * scale)));
            group.Freeze();
            _art.Children.Add(new System.Windows.Shapes.Path { Data = group, Fill = DockTheme.Brush(colourKey, false) });
        }

        private void Drop(double x, double y, double length, string colourKey) =>
            _art.Children.Add(new System.Windows.Shapes.Line
            {
                X1 = x,
                Y1 = y,
                X2 = x - length * 0.35,
                Y2 = y + length,
                Stroke = DockTheme.Brush(colourKey, false),
                StrokeThickness = 2.2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
            });

        private void Bar(double x, double y, double width, string colourKey) =>
            Add(new System.Windows.Shapes.Rectangle { Width = width, Height = 2.6, RadiusX = 1.3, RadiusY = 1.3, Fill = DockTheme.Brush(colourKey, false) }, x, y);

        private void Flake(double cx, double cy) =>
            Add(new System.Windows.Shapes.Ellipse { Width = 4.6, Height = 4.6, Fill = DockTheme.Brush("Weather.Cloud", false) }, cx - 2.3, cy - 2.3);

        private void Bolt(double x, double y)
        {
            var bolt = Geometry.Parse(FormattableString.Invariant(
                $"M{x + 4},{y} L{x - 2},{y + 9} L{x + 2},{y + 9} L{x - 1},{y + 16} L{x + 7},{y + 6} L{x + 3},{y + 6} L{x + 6},{y} Z"));
            bolt.Freeze();
            _art.Children.Add(new System.Windows.Shapes.Path { Data = bolt, Fill = DockTheme.Brush("Weather.Sun", false) });
        }
    }
}
