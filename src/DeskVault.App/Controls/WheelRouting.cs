using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DeskVault.App.Controls;

/// <summary>
/// The mouse wheel over nested scrolling content scrolls the innermost scroll viewer that can still move in that
/// direction. A WPF ScrollViewer marks every wheel event handled, even when it cannot scroll (a list without a height
/// limit, one already at its end), which would leave the page underneath stuck; here such a scroll viewer passes the
/// wheel on to the next one up. Pop-ups (a combo box drop-down) keep their own wheel.
/// </summary>
public static class WheelRouting
{
    public static void Attach(UIElement root) => root.PreviewMouseWheel += OnPreviewMouseWheel;

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || e.Delta == 0 || e.OriginalSource is not DependencyObject source) return;
        ScrollViewer? innermost = null;
        for (var d = source; d != null && !ReferenceEquals(d, sender); d = Parent(d))
        {
            if (d is not ScrollViewer viewer) continue;
            innermost ??= viewer;
            if (!CanScroll(viewer, e.Delta)) continue;
            // The innermost one can move: its own handling is right.
            if (ReferenceEquals(viewer, innermost)) return;
            e.Handled = true;
            viewer.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = viewer });
            return;
        }
    }

    /// <summary>Scrolls vertically and is not yet at the end the wheel turns towards.</summary>
    public static bool CanScroll(ScrollViewer viewer, int delta) =>
        viewer.ScrollableHeight > 0 && (delta > 0 ? viewer.VerticalOffset > 0 : viewer.VerticalOffset < viewer.ScrollableHeight);

    /// <summary>The visual parent; text elements (a Run under the mouse) go through their logical parent. Stops at a pop-up's root.</summary>
    private static DependencyObject? Parent(DependencyObject d) =>
        d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
}
