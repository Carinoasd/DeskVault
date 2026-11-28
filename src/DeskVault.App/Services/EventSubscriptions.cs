namespace DeskVault.App.Services;

/// <summary>
/// The subscriptions of a short-lived object (a dashboard page) to long-lived events: settings, theme, language and
/// repository changes. <see cref="Dispose"/> removes them all, so a closed dashboard is not kept alive by those events
/// and does not keep reloading in the background.
/// </summary>
public sealed class EventSubscriptions : IDisposable
{
    private readonly List<Action> _undo = new();

    /// <summary>Subscribes <paramref name="handler"/> now and unsubscribes it on <see cref="Dispose"/>.</summary>
    public void Add(Action<EventHandler> subscribe, Action<EventHandler> unsubscribe, EventHandler handler)
    {
        subscribe(handler);
        _undo.Add(() => unsubscribe(handler));
    }

    public int Count => _undo.Count;

    public void Dispose()
    {
        foreach (var undo in _undo) undo();
        _undo.Clear();
    }
}
