using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Core.Rules;
using DeskVault.Core.Storage;

namespace DeskVault.Core.Layout;

/// <summary>Applies visual layout styles and smart-categorisation results to the stored boxes.</summary>
public sealed class ShelfArrangementService
{
    private readonly SqliteRepository _repo;

    public ShelfArrangementService(SqliteRepository repo) => _repo = repo;

    /// <summary>
    /// LeftTabbed merges every virtual box into one tabbed box; the multi-box styles split a single
    /// multi-tab box into one box per tab. Geometry is then laid out for the style.
    /// </summary>
    /// <remarks>Merging, splitting and laying out every box is one transaction (all or nothing, one reload).</remarks>
    public void ApplyStyle(ShelfLayoutStyle style, PixelRect workArea, double scale) =>
        _repo.RunInTransaction(() => ApplyStyleCore(style, workArea, scale));

    private void ApplyStyleCore(ShelfLayoutStyle style, PixelRect workArea, double scale)
    {
        var boxes = _repo.GetBoxes().Where(b => b.IsVisible).ToList();
        if (boxes.Count == 0)
        {
            var box = CreateBox(CoreText.Get("Box.Default"), CoreText.Get("Cat.Common"));
            boxes.Add(box);
        }

        if (style == ShelfLayoutStyle.LeftTabbed && boxes.Count(b => b.Mode == BoxMode.Virtual) > 1)
        {
            var target = boxes.First(b => b.Mode == BoxMode.Virtual);
            foreach (var other in boxes.Where(b => b.Mode == BoxMode.Virtual && b.Id != target.Id).ToList())
            {
                MergeInto(other, target);
                boxes.Remove(other);
            }
        }
        else if (style is ShelfLayoutStyle.TwoColumn or ShelfLayoutStyle.Symmetric or ShelfLayoutStyle.SlimStrip
                 && boxes.Count == 1 && boxes[0].Mode == BoxMode.Virtual)
        {
            var single = boxes[0];
            var tabs = _repo.GetTabs(single.Id);
            foreach (var tab in tabs.Skip(1))
            {
                var nb = new ShelfBox { Name = tab.Name, Width = single.Width, Height = single.Height };
                _repo.InsertBox(nb);
                tab.BoxId = nb.Id;
                tab.SortOrder = 1;
                _repo.UpdateTab(tab);
                nb.ActiveTabId = tab.Id;
                _repo.UpdateBox(nb);
                boxes.Add(nb);
            }
            if (tabs.Count > 1)
            {
                single.Name = tabs[0].Name;
                single.ActiveTabId = tabs[0].Id;
            }
        }

        var geometry = LayoutStyleGeometry.Compute(style, boxes.Count, workArea, scale);
        if (style != ShelfLayoutStyle.Free)
        {
            for (var i = 0; i < boxes.Count; i++)
            {
                var (bounds, collapsed, auto) = geometry[i];
                boxes[i].Bounds = bounds;
                boxes[i].IsCollapsed = collapsed;
                boxes[i].AutoCollapse = auto;
                _repo.UpdateBox(boxes[i], notify: false);
            }
        }
        else
        {
            foreach (var b in boxes.Where(b => b.AutoCollapse || b.IsCollapsed))
            {
                b.AutoCollapse = false;
                b.IsCollapsed = false;
                _repo.UpdateBox(b, notify: false);
            }
        }
        _repo.UpdateBox(boxes[0]);
    }

    private void MergeInto(ShelfBox source, ShelfBox target)
    {
        var targetTabs = _repo.GetTabs(target.Id);
        foreach (var tab in _repo.GetTabs(source.Id))
        {
            var same = targetTabs.FirstOrDefault(t => string.Equals(t.Name, tab.Name, StringComparison.CurrentCultureIgnoreCase));
            if (same != null)
            {
                foreach (var item in _repo.GetItems(tab.Id)) _repo.MoveItemToTab(item.Id, same.Id);
                _repo.DeleteTab(tab.Id);
            }
            else
            {
                tab.BoxId = target.Id;
                tab.SortOrder = targetTabs.Count + 1;
                _repo.UpdateTab(tab);
                targetTabs.Add(tab);
            }
        }
        _repo.DeleteBox(source.Id);
    }

    public ShelfBox CreateBox(string name, string firstTabName, BoxMode mode = BoxMode.Virtual, string? portalPath = null) =>
        _repo.RunInTransaction(() =>
        {
            var box = new ShelfBox { Name = name, Mode = mode, PortalPath = portalPath };
            _repo.InsertBox(box);
            var tab = new ShelfTab { BoxId = box.Id, Name = firstTabName };
            _repo.InsertTab(tab);
            box.ActiveTabId = tab.Id;
            _repo.UpdateBox(box);
            return box;
        });

    /// <summary>
    /// Writes a smart-categorisation result. <paramref name="singleBox"/> creates one tabbed box,
    /// otherwise one box per category. Returns the boxes that received items.
    /// </summary>
    /// <remarks>Every box, tab and reference of the result is written in one transaction.</remarks>
    public IReadOnlyList<ShelfBox> ApplyCategorization(IEnumerable<CategorizedEntry> entries, bool singleBox, PixelRect workArea, double scale) =>
        _repo.RunInTransaction(() => ApplyCategorizationCore(entries, singleBox, workArea, scale));

    private IReadOnlyList<ShelfBox> ApplyCategorizationCore(IEnumerable<CategorizedEntry> entries, bool singleBox, PixelRect workArea, double scale)
    {
        var groups = entries
            .GroupBy(e => e.CategoryKey)
            .OrderBy(g => IndexOf(g.Key))
            .ToList();
        var touched = new List<ShelfBox>();
        if (groups.Count == 0) return touched;

        if (singleBox)
        {
            var box = _repo.GetBoxes().FirstOrDefault(b => b.Mode == BoxMode.Virtual)
                      ?? CreateBox(CoreText.Get("Box.Default"), CoreText.Get(groups[0].Key));
            var tabs = _repo.GetTabs(box.Id);
            foreach (var g in groups)
            {
                var name = CoreText.Get(g.Key);
                var tab = tabs.FirstOrDefault(t => CoreText.AllTranslations(g.Key).Contains(t.Name, StringComparer.CurrentCultureIgnoreCase)
                                                   || string.Equals(t.Name, name, StringComparison.CurrentCultureIgnoreCase));
                if (tab == null)
                {
                    tab = new ShelfTab { BoxId = box.Id, Name = name };
                    _repo.InsertTab(tab);
                    tabs.Add(tab);
                }
                _repo.AddPathsToTab(tab.Id, g.Select(e => e.Path));
            }
            if (box.ActiveTabId == 0 || tabs.All(t => t.Id != box.ActiveTabId)) box.ActiveTabId = tabs[0].Id;
            var geo = LayoutStyleGeometry.Compute(ShelfLayoutStyle.LeftTabbed, 1, workArea, scale)[0];
            box.Bounds = geo.Bounds;
            _repo.UpdateBox(box);
            touched.Add(box);
        }
        else
        {
            foreach (var g in groups)
            {
                var name = CoreText.Get(g.Key);
                var box = CreateBox(name, name);
                _repo.AddPathsToTab(box.ActiveTabId, g.Select(e => e.Path));
                touched.Add(box);
            }
            var geometry = LayoutStyleGeometry.Compute(ShelfLayoutStyle.TwoColumn, touched.Count, workArea, scale);
            for (var i = 0; i < touched.Count; i++)
            {
                touched[i].Bounds = geometry[i].Bounds;
                _repo.UpdateBox(touched[i]);
            }
        }
        return touched;
    }

    private static int IndexOf(string key)
    {
        for (var i = 0; i < AutoCategorizer.CategoryOrder.Count; i++)
            if (AutoCategorizer.CategoryOrder[i] == key) return i;
        return int.MaxValue;
    }
}
