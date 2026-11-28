using DeskVault.Core.Models;
using DeskVault.Core.Search;

namespace DeskVault.Core.Dock;

/// <summary>One launchpad icon: a shelf item or a pinned dock program.</summary>
public sealed record LaunchpadEntry(string Path, string Name, string? Alias, IReadOnlyList<string> Categories, ShelfItem? ShelfItem, bool RunAsAdmin);

/// <summary>
/// What the full-screen launchpad shows: every shelf item (in box, tab and item order) plus the programs pinned to the
/// dock, one icon per path, with the shelf tab names as categories; filtered by category and by the same fuzzy,
/// pinyin-initial matching as the quick search.
/// </summary>
public static class LaunchpadCatalog
{
    public static List<LaunchpadEntry> Build(IEnumerable<ShelfTab> tabs, IEnumerable<ShelfItem> items, IEnumerable<DockItem> dock)
    {
        var tabNames = tabs.ToDictionary(t => t.Id, t => t.Name);
        var tabOrder = tabs.Select((t, i) => (t.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var byPath = new Dictionary<string, (LaunchpadEntry Entry, List<string> Categories)>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        foreach (var item in items.Where(i => !i.IsVirtual && !string.IsNullOrWhiteSpace(i.Path))
                                  .OrderBy(i => tabOrder.TryGetValue(i.TabId, out var o) ? o : int.MaxValue)
                                  .ThenBy(i => i.SortOrder))
        {
            var category = tabNames.TryGetValue(item.TabId, out var n) ? n : null;
            if (byPath.TryGetValue(item.Path, out var existing))
            {
                if (category != null && !existing.Categories.Contains(category, StringComparer.CurrentCultureIgnoreCase)) existing.Categories.Add(category);
                continue;
            }
            var categories = category == null ? new List<string>() : new List<string> { category };
            byPath[item.Path] = (new LaunchpadEntry(item.Path, NameOf(item.Path, item.Alias), item.Alias, categories, item, item.RunAsAdmin), categories);
            order.Add(item.Path);
        }
        foreach (var d in dock.Where(d => d.Kind == DockItemKind.App && !string.IsNullOrWhiteSpace(d.Path)))
        {
            if (byPath.ContainsKey(d.Path)) continue;
            var categories = new List<string>();
            byPath[d.Path] = (new LaunchpadEntry(d.Path, NameOf(d.Path, d.Alias), d.Alias, categories, null, d.RunAsAdmin), categories);
            order.Add(d.Path);
        }
        return order.Select(p => byPath[p].Entry).ToList();
    }

    /// <summary>Category pills after "All": the tab names in their order, each once.</summary>
    public static List<string> Categories(IEnumerable<LaunchpadEntry> entries)
    {
        var list = new List<string>();
        foreach (var c in entries.SelectMany(e => e.Categories))
            if (!list.Contains(c, StringComparer.CurrentCultureIgnoreCase)) list.Add(c);
        return list;
    }

    /// <summary>
    /// Entries of <paramref name="category"/> (null: all) matching <paramref name="query"/>; without a query in
    /// catalogue order, with one by match quality (name or alias, pinyin initials included).
    /// </summary>
    public static List<LaunchpadEntry> Filter(IReadOnlyList<LaunchpadEntry> entries, string? category, string? query)
    {
        IEnumerable<LaunchpadEntry> pool = entries;
        if (!string.IsNullOrEmpty(category))
            pool = pool.Where(e => e.Categories.Contains(category, StringComparer.CurrentCultureIgnoreCase));
        var q = (query ?? "").Trim();
        if (q.Length == 0) return pool.ToList();
        return pool
            .Select((e, i) => (e, i, score: Math.Max(SearchMatcher.Score(q, e.Name), AliasScore(q, e.Alias))))
            .Where(x => x.score > 0)
            .OrderByDescending(x => x.score)
            .ThenBy(x => x.i)
            .Select(x => x.e)
            .ToList();
    }

    /// <summary>An alias match ranks a little above the same match on the name; no match stays 0.</summary>
    private static double AliasScore(string query, string? alias)
    {
        if (string.IsNullOrWhiteSpace(alias)) return 0;
        var score = SearchMatcher.Score(query, alias);
        return score > 0 ? score + 2 : 0;
    }

    public static string NameOf(string path, string? alias)
    {
        if (!string.IsNullOrWhiteSpace(alias)) return alias!;
        var trimmed = path.TrimEnd('\\', '/');
        var name = System.IO.Path.GetFileNameWithoutExtension(trimmed);
        return string.IsNullOrEmpty(name) ? trimmed : name;
    }
}
