using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using DeskVault.Win32;

namespace DeskVault.App.Controls;

/// <summary>
/// Translucent copy of the dragged tile that follows the pointer. It is click-through and sits beside the
/// pointer, so it never becomes the drop target itself.
/// </summary>
public sealed class DragGhostWindow : Window
{
    private IntPtr _hwnd;

    /// <param name="count">Number of dragged entries; more than one shows a count badge in the top-right corner.</param>
    public DragGhostWindow(ImageSource? icon, string name, double iconSize, int count = 1)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -10000;
        Top = -10000;
        IsHitTestVisible = false;
        Focusable = false;
        SetResourceReference(FontFamilyProperty, "DV.FontFamily");

        var image = new Image { Source = icon, Width = iconSize, Height = iconSize, HorizontalAlignment = HorizontalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        var label = new TextBlock
        {
            Text = name,
            FontSize = 12,
            MaxWidth = iconSize + 56,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0),
        };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Glass.Text");
        var stack = new StackPanel();
        stack.Children.Add(image);
        stack.Children.Add(label);
        var card = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8, 10, 6),
            Margin = new Thickness(6),
            BorderThickness = new Thickness(1.5),
            Opacity = 0.9,
            Child = stack,
            Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Opacity = 0.3 },
        };
        card.SetResourceReference(Border.BackgroundProperty, "Glass.Background");
        card.SetResourceReference(Border.BorderBrushProperty, "Glass.Accent");
        if (count <= 1)
        {
            Content = card;
            return;
        }
        var badgeText = new TextBlock
        {
            Text = count.ToString(System.Globalization.CultureInfo.CurrentCulture),
            Foreground = Brushes.White,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var badge = new Border
        {
            MinWidth = 20,
            Height = 20,
            Padding = new Thickness(6, 0, 6, 0),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1.5),
            BorderBrush = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Child = badgeText,
        };
        badge.SetResourceReference(Border.BackgroundProperty, "Glass.Accent");
        var grid = new Grid();
        grid.Children.Add(card);
        grid.Children.Add(badge);
        Content = grid;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        DesktopLayerHelper.ApplyClickThroughStyle(_hwnd);
    }

    public void ShowNearCursor()
    {
        Show();
        FollowCursor();
    }

    /// <summary>Keeps the ghost below-right of the pointer tip, which stays over the real drop target.</summary>
    public void FollowCursor()
    {
        if (_hwnd == IntPtr.Zero) return;
        var (x, y) = DesktopLayerHelper.GetCursorPosition();
        DesktopLayerHelper.MoveTopmost(_hwnd, x + 12, y + 14);
    }
}
