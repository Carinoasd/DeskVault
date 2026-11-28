using System.Windows;
using DeskVault.App.Views;

namespace DeskVault.App.Services;

/// <summary>Stacks <see cref="FloatingToastWindow"/>s in the bottom-right corner of the primary work area.</summary>
public static class ToastService
{
    private static readonly List<FloatingToastWindow> Open = new();
    private const int MaxVisible = 4;

    public static void ShowInfo(string title, string message) => Show(title, message, Array.Empty<ToastAction>());

    public static void Show(string title, string message, IReadOnlyList<ToastAction> actions, TimeSpan? duration = null)
    {
        var app = Application.Current;
        if (app == null) return;
        if (!app.Dispatcher.CheckAccess())
        {
            app.Dispatcher.BeginInvoke(() => Show(title, message, actions, duration));
            return;
        }
        // Quiet mode: nothing pops up over a full-screen game, video or presentation (the history still has it all).
        if (AppHost.IsInitialized && AppHost.Current.Quiet?.IsQuiet == true)
        {
            Core.Infrastructure.AppLogger.Info("Notification held back (quiet mode): " + title);
            return;
        }
        while (Open.Count >= MaxVisible) Open[0].FadeOut();
        var toast = new FloatingToastWindow(title, message, actions, duration);
        toast.Dismissed += (_, _) =>
        {
            Open.Remove(toast);
            Restack();
        };
        toast.Show();
        toast.UpdateLayout();
        Open.Add(toast);
        var area = SystemParameters.WorkArea;
        var top = area.Bottom - StackHeight();
        toast.SlideIn(area.Right - toast.ActualWidth - 4, top);
    }

    private static double StackHeight() => Open.Sum(t => t.ActualHeight) + 4;

    private static void Restack()
    {
        var area = SystemParameters.WorkArea;
        var bottom = area.Bottom - 4;
        // Oldest toast sits at the bottom; newer ones stack upwards.
        for (var i = 0; i < Open.Count; i++)
        {
            bottom -= Open[i].ActualHeight;
            Open[i].MoveTo(bottom);
        }
    }

    public static void CloseAll()
    {
        foreach (var t in Open.ToList()) t.Close();
        Open.Clear();
    }
}
