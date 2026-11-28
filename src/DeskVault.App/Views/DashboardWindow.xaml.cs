using System.Windows;
using DeskVault.App.Services;
using DeskVault.App.Views.Pages;

namespace DeskVault.App.Views;

public enum DashboardPage { Shelves, Tidy, Notes, Workspaces, Duplicates, Radar, History, Settings }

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
        // The next open builds new pages: release this window's pages from the settings, theme, language and
        // repository events, and stop a running scan.
        Closed += (_, _) => _pages.DisposeAll();
    }

    public static Type PageType(DashboardPage page) => page switch
    {
        DashboardPage.Tidy => typeof(TidyPage),
        DashboardPage.Notes => typeof(NotesPage),
        DashboardPage.Workspaces => typeof(WorkspacesPage),
        DashboardPage.Duplicates => typeof(DuplicatesPage),
        DashboardPage.Radar => typeof(RadarPage),
        DashboardPage.History => typeof(HistoryPage),
        DashboardPage.Settings => typeof(SettingsPage),
        _ => typeof(ShelvesPage),
    };

    public void Navigate(DashboardPage page) => Nav.Navigate(PageType(page));

    /// <summary>Sandbox walkthrough (--demo): scrolls a page so the cards further down are captured.</summary>
    internal void DemoScroll(DashboardPage page, double offset)
    {
        if (_pages.GetService(PageType(page)) is not System.Windows.Controls.Page p) return;
        if (p is SettingsPage settings && offset > 1000) settings.DemoExpandSponsor();
        p.UpdateLayout();
        // The page's own scroll viewer, or the one the navigation view wraps the page in.
        if (p.Content is System.Windows.Controls.ScrollViewer { ScrollableHeight: > 0 } inner)
        {
            inner.ScrollToVerticalOffset(offset);
            return;
        }
        for (DependencyObject? d = p; d != null; d = System.Windows.Media.VisualTreeHelper.GetParent(d))
        {
            if (d is System.Windows.Controls.ScrollViewer { ScrollableHeight: > 0 } outer)
            {
                outer.ScrollToVerticalOffset(offset);
                return;
            }
        }
    }

    /// <summary>The view models of the pages built so far (sandbox resource check).</summary>
    internal IReadOnlyList<object> PageViewModels() => _pages.ViewModels();

    /// <summary>Sandbox walkthrough (--demo): the settings page's backup section.</summary>
    internal void DemoBackupSection()
    {
        if (_pages.GetService(PageType(DashboardPage.Settings)) is SettingsPage settings) settings.DemoBackupSection();
    }

    /// <summary>Sandbox walkthrough (--demo): the tidy page's rule test box with an example.</summary>
    internal void DemoRuleTest(string name, double sizeMb, double ageDays)
    {
        if (_pages.GetService(PageType(DashboardPage.Tidy)) is TidyPage tidy) tidy.DemoRuleTest(name, sizeMb, ageDays);
    }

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

        public IReadOnlyList<object> ViewModels() =>
            _cache.Values.OfType<FrameworkElement>().Select(p => p.DataContext).OfType<object>().ToList();

        /// <summary>Disposes every page's view model (and the page itself when it is disposable).</summary>
        public void DisposeAll()
        {
            foreach (var page in _cache.Values)
            {
                if (page is FrameworkElement { DataContext: IDisposable vm }) vm.Dispose();
                (page as IDisposable)?.Dispose();
            }
            _cache.Clear();
        }
    }
}

/// <summary>Opens (or focuses) the single dashboard window.</summary>
public static class DashboardLauncher
{
    private static DashboardWindow? _window;

    public static bool IsOpen => _window != null;

    /// <summary>The open dashboard, if any (sandbox resource check).</summary>
    internal static DashboardWindow? Window => _window;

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

    /// <summary>Sandbox walkthrough (--demo): shows a page scrolled down by <paramref name="offset"/>.</summary>
    internal static void DemoShowScrolled(DashboardPage page, double offset)
    {
        Show(page);
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _window?.DemoScroll(page, offset);
        };
        timer.Start();
    }

    /// <summary>Sandbox walkthrough (--demo): the tidy page with the rule test box filled in.</summary>
    internal static void DemoRuleTest(string name, double sizeMb, double ageDays)
    {
        Show(DashboardPage.Tidy);
        _window?.DemoRuleTest(name, sizeMb, ageDays);
    }

    /// <summary>Sandbox walkthrough (--demo): the settings page at its backup section.</summary>
    internal static void DemoBackupSection()
    {
        Show(DashboardPage.Settings);
        _window?.DemoBackupSection();
    }

    /// <summary>Closes and re-creates the dashboard (every page reloads, e.g. after a restore).</summary>
    public static void Reopen(DashboardPage page)
    {
        var old = _window;
        _window = null;
        old?.Dispatcher.BeginInvoke(() =>
        {
            old.Close();
            Show(page);
        });
        if (old == null) Show(page);
    }

    /// <summary>Registers dashboard shortcuts in the desktop windows' menus.</summary>
    public static void RegisterMenuHooks()
    {
        ShelfBoxWindow.DashboardMenuHook = m => m.Item("S.Tray.OpenDashboard", "\uE713", () => Show());
    }
}
