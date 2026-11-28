using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using DeskVault.App.Services;
using DeskVault.Win32;

namespace DeskVault.App.Controls;

/// <summary>
/// Copy of the dragged tile that follows the pointer. It is click-through and sits beside the pointer, so it never
/// becomes the drop target itself. One window serves every drag (it is hidden between drags, not closed), it has no
/// blur effect on its layered surface, and it only moves when the pointer did.
/// </summary>
public sealed class DragGhostWindow : Window
{
    private static DragGhostWindow? _shared;

    private readonly Image _image;
    private readonly TextBlock _label;
    private readonly Border _badge;
    private readonly TextBlock _badgeText;
    private IntPtr _hwnd;
    private (int X, int Y) _lastCursor = (int.MinValue, int.MinValue);

    /// <summary>The shared ghost, filled for this drag (created on first use).</summary>
    /// <param name="count">Number of dragged entries; more than one shows a count badge in the top-right corner.</param>
    public static DragGhostWindow Present(ImageSource? icon, string name, double iconSize, int count = 1)
    {
        var ghost = _shared ??= new DragGhostWindow();
        ghost.Fill(icon, name, iconSize, count);
        return ghost;
    }

    private DragGhostWindow()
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
        // Readable over anything: the opaque pop-up palette, not the translucent desktop glass.
        ThemeService.ApplyPopupPalette(this);
        ThemeService.ThemeChanged += OnThemeChanged;
        Closed += (_, _) =>
        {
            ThemeService.ThemeChanged -= OnThemeChanged;
            if (_shared == this) _shared = null;
        };

        _image = new Image { HorizontalAlignment = HorizontalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        _label = new TextBlock
        {
            FontSize = 12,
            TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0),
        };
        _label.SetResourceReference(TextBlock.ForegroundProperty, "Glass.Text");
        var stack = new StackPanel();
        stack.Children.Add(_image);
        stack.Children.Add(_label);
        var card = new Border
        {
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(10, 8, 10, 6),
            Margin = new Thickness(6, 6, 8, 8),
            BorderThickness = new Thickness(1.5),
            Child = stack,
        };
        card.SetResourceReference(Border.BackgroundProperty, "Glass.Background");
        card.SetResourceReference(Border.BorderBrushProperty, "Glass.Accent");
        // A flat offset layer gives depth without a blur effect (which is expensive on a layered window).
        var shadow = new Border
        {
            CornerRadius = new CornerRadius(9),
            Margin = new Thickness(8, 9, 6, 5),
            Background = ThemeService.Brush(Color.FromArgb(0x30, 0x00, 0x00, 0x00)),
        };
        _badgeText = new TextBlock
        {
            Foreground = Brushes.White,
            FontSize = 11,
            FontWeight = FontWeights.SemiBold,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        _badge = new Border
        {
            MinWidth = 20,
            Height = 20,
            Padding = new Thickness(6, 0, 6, 0),
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1.5),
            BorderBrush = Brushes.White,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Child = _badgeText,
        };
        _badge.SetResourceReference(Border.BackgroundProperty, "Glass.Accent");
        var grid = new Grid();
        grid.Children.Add(shadow);
        grid.Children.Add(card);
        grid.Children.Add(_badge);
        Content = grid;
    }

    private void OnThemeChanged(object? sender, EventArgs e) => ThemeService.ApplyPopupPalette(this);

    private void Fill(ImageSource? icon, string name, double iconSize, int count)
    {
        _image.Source = icon;
        _image.Width = iconSize;
        _image.Height = iconSize;
        _label.Text = name;
        _label.MaxWidth = iconSize + 56;
        _badgeText.Text = count.ToString(System.Globalization.CultureInfo.CurrentCulture);
        _badge.Visibility = count > 1 ? Visibility.Visible : Visibility.Collapsed;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        DesktopLayerHelper.ApplyClickThroughStyle(_hwnd);
    }

    /// <summary>Placed at the pointer first, then shown, so it never flashes where the previous drag ended.</summary>
    public void ShowNearCursor()
    {
        _hwnd = new WindowInteropHelper(this).EnsureHandle();
        _lastCursor = (int.MinValue, int.MinValue);
        FollowCursor();
        if (!IsVisible) Show();
    }

    /// <summary>Keeps the ghost below-right of the pointer tip, which stays over the real drop target.</summary>
    public void FollowCursor()
    {
        if (_hwnd == IntPtr.Zero) return;
        var cursor = DesktopLayerHelper.GetCursorPosition();
        if (cursor == _lastCursor) return;
        _lastCursor = cursor;
        DesktopLayerHelper.MoveTopmost(_hwnd, cursor.X + 12, cursor.Y + 14);
    }

    /// <summary>Hides the ghost until the next drag; the window itself is kept.</summary>
    public void Conceal()
    {
        Hide();
        _image.Source = null;
    }
}
