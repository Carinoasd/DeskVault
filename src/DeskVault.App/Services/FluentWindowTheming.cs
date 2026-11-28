using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using DeskVault.Win32;
using Wpf.Ui.Controls;

namespace DeskVault.App.Services;

/// <summary>
/// Live light/dark switching for every Fluent window (dashboard, wizard and all dialogs).
/// With WindowBackdropType.None, WPF-UI writes a fixed background brush into each window while it initialises;
/// that local value kept the old theme's surface after a live switch (white panes with white text). Every window
/// is pointed back at the DeskVault palette on load and on each theme change, and its DWM title bar follows.
/// </summary>
public static class FluentWindowTheming
{
    private static readonly ConditionalWeakTable<FluentWindow, Tracked> Windows = new();

    private sealed class Tracked
    {
        public Control? Navigation { get; set; }
    }

    /// <summary>Hooks every FluentWindow when it is loaded (call once at startup).</summary>
    public static void RegisterGlobally() =>
        EventManager.RegisterClassHandler(typeof(FluentWindow), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) =>
            {
                if (sender is FluentWindow window) Attach(window);
            }));

    /// <param name="navigation">Optional navigation pane whose background follows the window.</param>
    public static void Attach(FluentWindow window, Control? navigation = null)
    {
        if (Windows.TryGetValue(window, out var tracked))
        {
            if (navigation != null) tracked.Navigation = navigation;
            Apply(window, tracked);
            return;
        }
        tracked = new Tracked { Navigation = navigation };
        Windows.Add(window, tracked);
        EventHandler onThemeChanged = (_, _) => Apply(window, tracked);
        ThemeService.ThemeChanged += onThemeChanged;
        window.Closed += (_, _) => ThemeService.ThemeChanged -= onThemeChanged;
        window.SourceInitialized += (_, _) => Apply(window, tracked);
        Apply(window, tracked);
        // WPF-UI restores its own background while the window initialises; re-apply after that has run.
        window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Apply(window, tracked));
    }

    private static void Apply(FluentWindow window, Tracked tracked)
    {
        window.SetResourceReference(Control.BackgroundProperty, "DV.WindowBackground");
        tracked.Navigation?.SetResourceReference(Control.BackgroundProperty, "DV.NavBackground");
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd != IntPtr.Zero) WindowTheme.SetDarkTitleBar(hwnd, ThemeService.IsDark);
    }
}
