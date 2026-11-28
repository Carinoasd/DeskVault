using System.Collections.ObjectModel;
using System.Collections.Specialized;
using DeskVault.Core.Infrastructure;

namespace DeskVault.Core.Tests;

/// <summary>The reload after a save touches only the tiles that changed (no rebuild, no flicker).</summary>
public class ListSyncTests
{
    private sealed record Tile(string Name);

    private static (ObservableCollection<Tile> List, List<NotifyCollectionChangedAction> Events) Observed(params Tile[] tiles)
    {
        var list = new ObservableCollection<Tile>(tiles);
        var events = new List<NotifyCollectionChangedAction>();
        list.CollectionChanged += (_, e) => events.Add(e.Action);
        return (list, events);
    }

    [Fact]
    public void AListThatAlreadyShowsTheResult_RaisesNothing()
    {
        Tile a = new("a"), b = new("b"), c = new("c");
        var (list, events) = Observed(a, b, c);
        Assert.False(ListSync.Apply(list, new[] { a, b, c }));
        Assert.Empty(events);
    }

    [Fact]
    public void Reordering_OnlyMoves_AndKeepsEveryInstance()
    {
        Tile a = new("a"), b = new("b"), c = new("c"), d = new("d");
        var (list, events) = Observed(a, b, c, d);
        Assert.True(ListSync.Apply(list, new[] { c, a, b, d }));
        Assert.Equal(new[] { c, a, b, d }, list);
        Assert.All(events, e => Assert.Equal(NotifyCollectionChangedAction.Move, e));
        Assert.Single(events);
    }

    [Fact]
    public void AddedAndRemovedTiles_AreTheOnlyOnesTouched()
    {
        Tile a = new("a"), b = new("b"), c = new("c"), n = new("new");
        var (list, events) = Observed(a, b, c);
        var added = new List<Tile>();
        Assert.True(ListSync.Apply(list, new[] { a, n, c }, added.Add));
        Assert.Equal(new[] { a, n, c }, list);
        Assert.Same(a, list[0]);
        Assert.Same(c, list[2]);
        Assert.Equal(new[] { n }, added);
        Assert.Equal(new[] { NotifyCollectionChangedAction.Remove, NotifyCollectionChangedAction.Add }, events);
        Assert.DoesNotContain(NotifyCollectionChangedAction.Reset, events);
    }

    [Fact]
    public void EmptyingAndFilling_Work()
    {
        Tile a = new("a"), b = new("b");
        var (list, _) = Observed(a, b);
        Assert.True(ListSync.Apply(list, Array.Empty<Tile>()));
        Assert.Empty(list);
        Assert.True(ListSync.Apply(list, new[] { b, a }));
        Assert.Equal(new[] { b, a }, list);
    }
}
