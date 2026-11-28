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
}
