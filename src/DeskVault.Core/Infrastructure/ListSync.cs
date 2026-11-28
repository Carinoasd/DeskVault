using System.Collections.ObjectModel;

namespace DeskVault.Core.Infrastructure;

/// <summary>
/// Brings an observable list to a new content with the fewest changes: items that stay keep their identity (and so
/// their on-screen element), gone ones are removed, new ones inserted and the rest moved. A list that already shows
/// <c>next</c> raises no change at all.
/// </summary>
public static class ListSync
{
    /// <param name="added">Called for every item inserted (not for kept ones).</param>
    /// <returns>True when the list changed.</returns>
    public static bool Apply<T>(ObservableCollection<T> list, IReadOnlyList<T> next, Action<T>? added = null) where T : class
    {
        var changed = false;
        var keep = new HashSet<T>(next, ReferenceEqualityComparer.Instance);
        for (var i = list.Count - 1; i >= 0; i--)
        {
            if (keep.Contains(list[i])) continue;
            list.RemoveAt(i);
            changed = true;
        }
        for (var i = 0; i < next.Count; i++)
        {
            var item = next[i];
            if (i < list.Count && ReferenceEquals(list[i], item)) continue;
            var at = -1;
            for (var j = i + 1; j < list.Count; j++)
            {
                if (!ReferenceEquals(list[j], item)) continue;
                at = j;
                break;
            }
            if (at >= 0)
            {
                list.Move(at, i);
            }
            else
            {
                list.Insert(i, item);
                added?.Invoke(item);
            }
            changed = true;
        }
        return changed;
    }
}
