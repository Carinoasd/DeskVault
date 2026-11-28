namespace DeskVault.Core.Layout;

/// <summary>
/// Explorer-style selection over the entries of one box view, keyed by path (unique within a tab or folder):
/// click selects one, Ctrl+click toggles, Shift+click selects the range from the anchor, Ctrl+A selects all, Esc clears.
/// </summary>
public sealed class ShelfSelection
{
    private readonly HashSet<string> _selected = new(StringComparer.OrdinalIgnoreCase);
    private string? _anchor;

    public int Count => _selected.Count;

    public bool IsEmpty => _selected.Count == 0;

    public string? Anchor => _anchor;

    public bool Contains(string key) => _selected.Contains(key);

    public event EventHandler? Changed;

    public void Clear()
    {
        if (_selected.Count == 0 && _anchor == null) return;
        _selected.Clear();
        _anchor = null;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Plain click: only this entry.</summary>
    public void Select(string key)
    {
        _selected.Clear();
        _selected.Add(key);
        _anchor = key;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Ctrl+click.</summary>
    public void Toggle(string key)
    {
        if (!_selected.Remove(key)) _selected.Add(key);
        _anchor = key;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Shift+click (Ctrl+Shift keeps the current selection and adds the range). The anchor stays where it was.</summary>
    public void SelectRange(IReadOnlyList<string> order, string to, bool additive = false)
    {
        var end = IndexOf(order, to);
        if (end < 0) return;
        var start = _anchor != null ? IndexOf(order, _anchor) : -1;
        if (start < 0)
        {
            start = end;
            _anchor = to;
        }
        if (!additive) _selected.Clear();
        for (var i = Math.Min(start, end); i <= Math.Max(start, end); i++) _selected.Add(order[i]);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Ctrl+A.</summary>
    public void SelectAll(IReadOnlyList<string> order)
    {
        _selected.Clear();
        foreach (var k in order) _selected.Add(k);
        _anchor = order.Count > 0 ? order[0] : null;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Drops keys that are no longer listed (after a refresh or a filter).</summary>
    public void Retain(IReadOnlyCollection<string> visible)
    {
        var set = visible as IReadOnlySet<string> ?? visible.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var removed = _selected.RemoveWhere(k => !set.Contains(k));
        if (_anchor != null && !set.Contains(_anchor)) _anchor = null;
        if (removed > 0) Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The selected keys in display order.</summary>
    public List<string> InOrder(IReadOnlyList<string> order) => order.Where(_selected.Contains).ToList();

    private static int IndexOf(IReadOnlyList<string> order, string key)
    {
        for (var i = 0; i < order.Count; i++)
            if (string.Equals(order[i], key, StringComparison.OrdinalIgnoreCase)) return i;
        return -1;
    }
}
