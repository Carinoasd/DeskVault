using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DeskVault.Core.Infrastructure;

namespace DeskVault.App.Services;

/// <summary>
/// Sandbox walkthrough check for the translations: walks a window's visual tree and logs every visible text that does
/// not fit — a single line wider than the room it was given (clipped or ending in "…"), or wrapped text taller than its
/// height limit. Measured with the text's own font, so it reports what the eye would see, in every language.
/// </summary>
internal static class TruncationScan
{
    /// <summary>Logs "truncation: …" lines for <paramref name="root"/>; returns how many texts do not fit.</summary>
    public static int Log(Visual root, string label)
    {
        var found = Scan(root).ToList();
        foreach (var line in found) AppLogger.Info($"truncation [{Loc.Current}] {label}: {line}");
        AppLogger.Info($"truncation scan [{Loc.Current}] {label}: {found.Count} text(s) cut off");
        return found.Count;
    }

    public static IEnumerable<string> Scan(Visual root)
    {
        var dpi = VisualTreeHelper.GetDpi(root).PixelsPerDip;
        foreach (var tb in Descendants(root).OfType<TextBlock>())
        {
            if (!tb.IsVisible || tb.ActualWidth < 1 || string.IsNullOrWhiteSpace(tb.Text)) continue;
            // Data that is meant to be shortened (paths and file names in lists) is not a translation problem.
            if (tb.Text.Contains('\\') || tb.Text.Contains(":/", StringComparison.Ordinal)) continue;
            var typeface = new Typeface(tb.FontFamily, tb.FontStyle, tb.FontWeight, tb.FontStretch);
            var text = new FormattedText(tb.Text, CultureInfo.CurrentUICulture, tb.FlowDirection, typeface, tb.FontSize, Brushes.Black, dpi);
            if (tb.TextWrapping == TextWrapping.NoWrap)
            {
                if (text.Width > tb.ActualWidth + 1) yield return $"\"{tb.Text}\" needs {text.Width:0} px, has {tb.ActualWidth:0}";
                continue;
            }
            text.MaxTextWidth = tb.ActualWidth;
            var limit = Math.Min(double.IsInfinity(tb.MaxHeight) ? double.MaxValue : tb.MaxHeight, tb.ActualHeight > 0 ? tb.ActualHeight : double.MaxValue);
            if (text.Height > limit + 1) yield return $"\"{tb.Text}\" needs {text.Height:0} px of height, has {limit:0}";
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var stack = new Stack<DependencyObject>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            yield return current;
            for (var i = VisualTreeHelper.GetChildrenCount(current) - 1; i >= 0; i--) stack.Push(VisualTreeHelper.GetChild(current, i));
        }
    }
}
