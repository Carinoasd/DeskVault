using System.Windows;
using DeskVault.App.Services;
using DeskVault.App.Views.Pages;

namespace DeskVault.App.Views;

public enum DashboardPage { Shelves, Tidy, Notes, Duplicates, Radar, History, Settings }

/// <summary>Start11 / Windows 11 Settings style Fluent control panel with seven pages.</summary>
public partial class DashboardWindow
{
    private readonly PageProvider _pages = new();

    public DashboardWindow()
    {
        InitializeComponent();
        // Window background, navigation pane and DWM title bar follow live theme switches.
        FluentWindowTheming.Attach(this, Nav);
        Nav.SetServiceProvider(_pages);
        Loaded += (_, _) =>
        {
            if (Nav.SelectedItem == null) Navigate(DashboardPage.Shelves);
        };
    }

    public static Type PageType(DashboardPage page) => page switch
    {
        DashboardPage.Tidy => typeof(TidyPage),
        DashboardPage.Notes => typeof(NotesPage),
        DashboardPage.Duplicates => typeof(DuplicatesPage),
        DashboardPage.Radar => typeof(RadarPage),
        DashboardPage.History => typeof(HistoryPage),
        DashboardPage.Settings => typeof(SettingsPage),
        _ => typeof(ShelvesPage),
    };

    public void Navigate(DashboardPage page) => Nav.Navigate(PageType(page));

    /// <summary>Creates each page once and keeps it (state survives navigation).</summary>
    private sealed class PageProvider : IServiceProvider
    {
        private readonly Dictionary<Type, object> _cache = new();

        public object? GetService(Type serviceType)
        {
            if (_cache.TryGetValue(serviceType, out var page)) return page;
            if (!typeof(FrameworkElement).IsAssignableFrom(serviceType)) return null;
            page = Activator.CreateInstance(serviceType)!;
            _cache[serviceType] = page;
            return page;
        }
    }
}

/// <summary>Opens (or focuses) the single dashboard window.</summary>
public static class DashboardLauncher
{
    private static DashboardWindow? _window;

    public static bool IsOpen => _window != null;

    public static void Show(DashboardPage page = DashboardPage.Shelves)
    {
        if (_window == null)
        {
            _window = new DashboardWindow();
            _window.Closed += (_, _) => _window = null;
            _window.Show();
        }
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
        _window.Topmost = true;
        _window.Topmost = false;
        _window.Navigate(page);
    }

    /// <summary>Registers dashboard shortcuts in the desktop windows' menus.</summary>
    public static void RegisterMenuHooks()
    {
        ShelfBoxWindow.DashboardMenuHook = m => m.Item("S.Tray.OpenDashboard", "\uE713", () => Show());
    }
}
