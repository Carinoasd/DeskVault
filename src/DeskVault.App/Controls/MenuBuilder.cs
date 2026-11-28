using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using DeskVault.App.Services;

namespace DeskVault.App.Controls;

/// <summary>Fluent-styled context menus built in code (headers come from the string dictionaries).</summary>
public sealed class MenuBuilder
{
    private readonly ContextMenu _menu = new();
    private ItemsControl _target;

    public MenuBuilder()
    {
        _target = _menu;
        _menu.SetResourceReference(Control.FontFamilyProperty, "DV.FontFamily");
    }

    public ContextMenu Menu => _menu;

    public static UIElement Glyph(string glyph) => new TextBlock
    {
        Text = glyph,
        FontFamily = new FontFamily("Segoe MDL2 Assets"),
        FontSize = 14,
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalAlignment = HorizontalAlignment.Center,
    };

    public MenuBuilder Item(string key, string? glyph, Action action, bool enabled = true, bool isChecked = false, string? headerOverride = null,
        string? gesture = null)
    {
        var mi = new MenuItem
        {
            Header = headerOverride ?? Loc.T(key),
            IsEnabled = enabled,
            IsCheckable = false,
            IsChecked = isChecked,
            InputGestureText = gesture ?? "",
        };
        if (glyph != null && !isChecked) mi.Icon = Glyph(glyph);
        mi.Click += (_, _) => action();
        _target.Items.Add(mi);
        return this;
    }

    public MenuBuilder Check(string key, bool isChecked, Action action, bool enabled = true) =>
        Item(key, null, action, enabled, isChecked);

    /// <summary>An item with a colour dot as its icon (colour tags).</summary>
    public MenuBuilder ColorItem(string key, Brush? color, Action action, bool isChecked)
    {
        var mi = new MenuItem { Header = Loc.T(key), IsChecked = isChecked };
        if (color != null)
            mi.Icon = new System.Windows.Shapes.Ellipse
            {
                Width = 12, Height = 12, Fill = color, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
            };
        mi.Click += (_, _) => action();
        _target.Items.Add(mi);
        return this;
    }

    /// <summary>One line of small, non-interactive text under the previous item.</summary>
    public MenuBuilder Note(string key)
    {
        var text = new TextBlock { Text = Loc.T(key), FontSize = 11, Opacity = 0.72, TextWrapping = TextWrapping.NoWrap };
        _target.Items.Add(new MenuItem
        {
            Header = text,
            IsHitTestVisible = false,
            Focusable = false,
            StaysOpenOnClick = true,
            Padding = new Thickness(0, -4, 0, 2),
        });
        return this;
    }

    public MenuBuilder Separator()
    {
        if (_target.Items.Count > 0 && _target.Items[^1] is not System.Windows.Controls.Separator) _target.Items.Add(new System.Windows.Controls.Separator());
        return this;
    }

    public MenuBuilder Sub(string key, string? glyph, Action<MenuBuilder> build, bool enabled = true)
    {
        var mi = new MenuItem { Header = Loc.T(key), IsEnabled = enabled };
        if (glyph != null) mi.Icon = Glyph(glyph);
        var previous = _target;
        _target = mi;
        build(this);
        _target = previous;
        if (mi.Items.Count == 0) mi.IsEnabled = false;
        _target.Items.Add(mi);
        return this;
    }

    public void Open(UIElement? placementTarget = null, Action? closed = null)
    {
        if (_menu.Items.Count > 0 && _menu.Items[^1] is System.Windows.Controls.Separator) _menu.Items.RemoveAt(_menu.Items.Count - 1);
        if (placementTarget != null)
        {
            _menu.PlacementTarget = placementTarget;
            _menu.Placement = PlacementMode.Bottom;
        }
        else
        {
            _menu.Placement = PlacementMode.MousePoint;
        }
        if (closed != null) _menu.Closed += (_, _) => closed();
        _menu.IsOpen = true;
    }
}
