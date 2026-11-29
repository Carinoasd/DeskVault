using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
/// The full-screen launchpad (Alt+L or the dock's rocket): a frosted overlay on the monitor under the pointer with a
/// search box that has focus as soon as it opens (pinyin and initials work), category pills from the shelf tabs and
/// a grid of large icons. Arrow keys move, Enter opens, Space previews, Tab changes category; a click on an icon opens
/// it and closes the launchpad, a click on the background or Esc closes it.
/// </summary>
public sealed class LaunchpadWindow : Window
{
    private const double TileWidth = 124;
    private const double TileHeight = 120;

    private readonly TextBox _search = new()
    {
        FontSize = 16,
        Height = 40,
        Width = 420,
        Padding = new Thickness(40, 8, 12, 8),
        BorderThickness = new Thickness(1),
        VerticalContentAlignment = VerticalAlignment.Center,
    };
    private readonly TextBlock _searchGlyph = new()
    {
        Text = "\uE721",
        FontFamily = new FontFamily("Segoe MDL2 Assets"),
        FontSize = 15,
        Margin = new Thickness(14, 0, 0, 0),
        VerticalAlignment = VerticalAlignment.Center,
        IsHitTestVisible = false,
    };
    private readonly TextBlock _placeholder = new() { FontSize = 15, Margin = new Thickness(41, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
    private readonly WrapPanel _pills = new() { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 8) };
    private readonly WrapPanel _grid = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private readonly TextBlock _empty = new() { FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 60, 0, 0) };
    private readonly Grid _root = new();
    private readonly List<(LaunchpadEntry Entry, Border Tile)> _tiles = new();
    private List<LaunchpadEntry> _catalog = new();
    private List<string> _categories = new();
    private string? _category;
    private int _selected = -1;
    private IntPtr _hwnd;
    private bool _closing;
    private PixelRect? _bounds;
    // The arrow keys are picking icons (typing again hands Space and Left / Right back to the search box).
    private bool _navigating;

    public LaunchpadWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Title = "DeskVault Launchpad";
        FontFamily = (FontFamily)Application.Current.FindResource("DV.FontFamily");

        var searchBox = new Grid { HorizontalAlignment = HorizontalAlignment.Center };
        searchBox.Children.Add(_search);
        searchBox.Children.Add(_searchGlyph);
        searchBox.Children.Add(_placeholder);
        _search.Resources[typeof(Border)] = new Style(typeof(Border)) { Setters = { new Setter(Border.CornerRadiusProperty, new CornerRadius(20)) } };

        _scroll.Content = new StackPanel { Children = { _grid, _empty } };
        var top = new StackPanel { Margin = new Thickness(0, 56, 0, 0) };
        top.Children.Add(searchBox);
        top.Children.Add(_pills);
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _root.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(_scroll, 1);
        _scroll.Margin = new Thickness(48, 16, 48, 32);
        _root.Children.Add(top);
        _root.Children.Add(_scroll);
        // Hit-testable everywhere, so a click on empty space reaches the background handler below.
        _root.Background = Brushes.Transparent;
        Content = _root;

        _search.TextChanged += (_, _) =>
        {
            _navigating = false;
            _placeholder.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Fill();
        };
        PreviewKeyDown += OnKey;
        // A click on the background (not on an icon, a pill or the search box) closes the launchpad.
        MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource == _root || e.OriginalSource == _scroll || e.OriginalSource == _grid || e.OriginalSource is ScrollContentPresenter || e.OriginalSource == this)
                CloseLaunchpad();
        };
        Deactivated += (_, _) =>
        {
            if (!QuickPreviewWindow.IsOpen) CloseLaunchpad();
        };
        ThemeService.ThemeChanged += OnThemeChanged;
        ApplyColours();
    }

    public static LaunchpadWindow? Current { get; private set; }

    public static bool IsOpen => Current?.IsVisible == true;

    /// <summary>Opens the launchpad on the monitor under the pointer, or closes it when it is open.</summary>
    public static void Toggle()
    {
        if (Current is { IsVisible: true } open)
        {
            open.CloseLaunchpad();
            return;
        }
        Current = new LaunchpadWindow();
        Current.Closed += (_, _) => Current = null;
        Current.Open();
    }

    private void OnThemeChanged(object? sender, EventArgs e) => ApplyColours();

    private void ApplyColours()
    {
        Background = DockTheme.Brush("Launchpad.Scrim");
        _search.Background = DockTheme.Brush("Launchpad.Search");
        _search.BorderBrush = DockTheme.Brush("Launchpad.SearchBorder");
        _search.Foreground = DockTheme.Brush("Launchpad.Text");
        _search.CaretBrush = DockTheme.Brush("Launchpad.Text");
        _searchGlyph.Foreground = DockTheme.Brush("Launchpad.SubText");
        _placeholder.Foreground = DockTheme.Brush("Launchpad.SubText");
        _empty.Foreground = DockTheme.Brush("Launchpad.SubText");
        BuildPills();
        foreach (var (_, tile) in _tiles)
            if (tile.Child is StackPanel { Children.Count: 2 } s && s.Children[1] is TextBlock t) t.Foreground = DockTheme.Brush("Launchpad.Text");
        Highlight();
    }

    private void Open()
    {
        var repo = AppHost.Current.Repository;
        _catalog = LaunchpadCatalog.Build(repo.GetAllTabs(), repo.GetAllItems(), repo.GetDockItems());
        _categories = LaunchpadCatalog.Categories(_catalog);
        _placeholder.Text = Loc.F("S.Launchpad.SearchHint", _catalog.Count);
        _empty.Text = Loc.T("S.Launchpad.Empty");
        BuildPills();
        Fill();
        var (x, y) = DesktopLayerHelper.GetCursorPosition();
        var monitor = DesktopLayerHelper.MonitorFromPhysicalPoint(x, y) ?? DesktopLayerHelper.PrimaryMonitor();
        Opacity = 0;
        Show();
        _bounds = monitor?.Bounds;
        if (_bounds is { } b && _hwnd != IntPtr.Zero) DesktopLayerHelper.SetWindowBounds(_hwnd, b, keepZOrder: false);
        Activate();
        _search.Focus();
        Keyboard.Focus(_search);
        // The dock stays usable above the launchpad (it never takes the focus, so the launchpad stays open).
        if (AppHost.Current.Dock?.Window is { IsShownOnScreen: true } dock) dock.BringToFront();
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(140)));
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        DesktopLayerHelper.ApplyToolWindowStyle(_hwnd);
        // WPF applies Windows' suggested rectangle on a DPI change; the launchpad keeps covering its monitor.
        HwndSource.FromHwnd(_hwnd)?.AddHook((IntPtr _, int msg, IntPtr _, IntPtr _, ref bool _) =>
        {
            if (msg == 0x02E0 && _bounds is { } b)
                Dispatcher.BeginInvoke(() => DesktopLayerHelper.SetWindowBounds(_hwnd, b, keepZOrder: false), System.Windows.Threading.DispatcherPriority.Loaded);
            return IntPtr.Zero;
        });
    }

    private void BuildPills()
    {
        _pills.Children.Clear();
        void Add(string? category, string text)
        {
            var selected = string.Equals(_category, category, StringComparison.CurrentCultureIgnoreCase);
            var pill = new Border
            {
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(14, 5, 14, 6),
                Margin = new Thickness(4),
                Cursor = Cursors.Hand,
                Background = DockTheme.Brush(selected ? "Launchpad.PillSelected" : "Launchpad.Pill"),
                Child = new TextBlock { Text = text, FontSize = 13, Foreground = DockTheme.Brush(selected ? "Launchpad.PillSelectedText" : "Launchpad.Text") },
            };
            pill.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                SelectCategory(category);
            };
            _pills.Children.Add(pill);
        }
        Add(null, Loc.T("S.Launchpad.All"));
        foreach (var c in _categories) Add(c, c);
    }

    private void SelectCategory(string? category)
    {
        _category = category;
        BuildPills();
        Fill();
        _search.Focus();
    }

    private void Fill()
    {
        _tiles.Clear();
        _grid.Children.Clear();
        foreach (var entry in LaunchpadCatalog.Filter(_catalog, _category, _search.Text)) AddTile(entry);
        _empty.Visibility = _tiles.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _selected = _tiles.Count > 0 ? 0 : -1;
        Highlight();
        _scroll.ScrollToTop();
    }

    private void AddTile(LaunchpadEntry entry)
    {
        var image = new Image { Width = 64, Height = 64, HorizontalAlignment = HorizontalAlignment.Center };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        AppHost.Current.Icons.Request(entry.Path, 96, img => image.Source = img);
        var name = new TextBlock
        {
            Text = entry.Name,
            FontSize = 12.5,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxHeight = 36,
            Margin = new Thickness(0, 8, 0, 0),
            Foreground = DockTheme.Brush("Launchpad.Text"),
        };
        var tile = new Border
        {
            Width = TileWidth,
            Height = TileHeight,
            Padding = new Thickness(8, 12, 8, 6),
            Margin = new Thickness(6),
            CornerRadius = new CornerRadius(14),
            Cursor = Cursors.Hand,
            ToolTip = entry.Path,
            Background = Brushes.Transparent,
            Child = new StackPanel { Children = { image, name } },
        };
        var index = _tiles.Count;
        tile.MouseEnter += (_, _) =>
        {
            _selected = index;
            Highlight();
        };
        tile.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Launch(index);
        };
        _tiles.Add((entry, tile));
        _grid.Children.Add(tile);
    }

    private void Highlight()
    {
        var selection = DockTheme.Brush("Launchpad.Selection");
        for (var i = 0; i < _tiles.Count; i++) _tiles[i].Tile.Background = i == _selected ? selection : Brushes.Transparent;
        if (_selected >= 0 && _selected < _tiles.Count) _tiles[_selected].Tile.BringIntoView();
    }

    private int Columns => Math.Max(1, (int)((_grid.ActualWidth > 0 ? _grid.ActualWidth : _scroll.ActualWidth) / (TileWidth + 12)));

    private void Launch(int index)
    {
        if (index < 0 || index >= _tiles.Count) return;
        var entry = _tiles[index].Entry;
        CloseLaunchpad();
        ShellActions.Launch(entry.Path, entry.ShelfItem, entry.RunAsAdmin);
        AppHost.Current.RecordUsage(entry.Path);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                if (_search.Text.Length > 0) _search.Text = "";
                else CloseLaunchpad();
                break;
            case Key.Enter:
                Launch(_selected);
                break;
            // While typing, Space and Left / Right belong to the search box; once the arrows pick icons (or the box is
            // empty) they preview and move.
            case Key.Space when _selected >= 0 && (_navigating || _search.Text.Length == 0):
                QuickPreviewWindow.ShowFor(_tiles.Select(t => t.Entry.Path).ToList(), _selected, () =>
                {
                    if (IsVisible) Activate();
                });
                break;
            case Key.Tab:
            {
                var all = new List<string?> { null };
                all.AddRange(_categories);
                var at = all.FindIndex(c => string.Equals(c, _category, StringComparison.CurrentCultureIgnoreCase));
                var step = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? -1 : 1;
                SelectCategory(all[((at < 0 ? 0 : at) + step + all.Count) % all.Count]);
                break;
            }
            case Key.Up or Key.Down when _tiles.Count > 0:
            case Key.Left or Key.Right when _tiles.Count > 0 && (_navigating || _search.Text.Length == 0):
                _navigating = true;
                var direction = e.Key switch { Key.Left => NavDirection.Left, Key.Right => NavDirection.Right, Key.Up => NavDirection.Up, _ => NavDirection.Down };
                _selected = DockStack.MoveInGrid(_selected, _tiles.Count, Columns, direction);
                Highlight();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    /// <summary>Sandbox walkthrough: types into the search box.</summary>
    internal void DemoSearch(string text) => _search.Text = text;

    /// <summary>Fades out (100 ms) and closes.</summary>
    public void CloseLaunchpad()
    {
        if (_closing) return;
        _closing = true;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(100));
        fade.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fade);
    }

    protected override void OnClosed(EventArgs e)
    {
        ThemeService.ThemeChanged -= OnThemeChanged;
        base.OnClosed(e);
    }
}
