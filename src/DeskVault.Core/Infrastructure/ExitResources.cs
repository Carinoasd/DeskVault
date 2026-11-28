namespace DeskVault.Core.Infrastructure;

/// <summary>
/// Registry of native resources that must be released on every kind of exit: system hooks (SetWinEventHook,
/// WH_MOUSE_LL), the clipboard format listener and background timers. A normal shutdown disposes them; the
/// <see cref="ExitGuard"/> cleanup and its watchdog call <see cref="ReleaseAll"/>, so a failed or hung WPF shutdown
/// still unregisters everything. Each release runs exactly once, newest first; a failing release never stops the rest.
/// </summary>
public sealed class ExitResources
{
    public static ExitResources Shared { get; } = new();

    private readonly object _gate = new();
    private readonly List<Registration> _items = new();

    /// <summary>Registers <paramref name="release"/>; disposing the returned token releases it early (and unregisters it).</summary>
    public IDisposable Register(string name, Action release)
    {
        var r = new Registration(this, name, release);
        lock (_gate) _items.Add(r);
        return r;
    }

    public int Count
    {
        get { lock (_gate) return _items.Count; }
    }

    public IReadOnlyList<string> Names
    {
        get { lock (_gate) return _items.Select(i => i.Name).ToList(); }
    }

    /// <summary>Releases everything still registered. Safe on any thread and safe to call repeatedly.</summary>
    /// <returns>Number of releases that ran in this call.</returns>
    public int ReleaseAll()
    {
        List<Registration> items;
        lock (_gate)
        {
            items = _items.AsEnumerable().Reverse().ToList();
            _items.Clear();
        }
        var released = 0;
        foreach (var item in items)
            if (item.TryRelease()) released++;
        return released;
    }

    private void Remove(Registration r)
    {
        lock (_gate) _items.Remove(r);
    }

    private sealed class Registration : IDisposable
    {
        private readonly ExitResources _owner;
        private readonly Action _release;
        private int _released;

        public Registration(ExitResources owner, string name, Action release)
        {
            _owner = owner;
            Name = name;
            _release = release;
        }

        public string Name { get; }

        public bool TryRelease()
        {
            if (Interlocked.Exchange(ref _released, 1) == 1) return false;
            try
            {
                _release();
            }
            catch (Exception ex)
            {
                AppLogger.Warn("Releasing " + Name + " failed", ex);
            }
            return true;
        }

        public void Dispose()
        {
            _owner.Remove(this);
            TryRelease();
        }
    }
}
