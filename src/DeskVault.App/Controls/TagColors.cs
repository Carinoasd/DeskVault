using System.Windows.Media;
using DeskVault.App.Services;
using DeskVault.Core.Models;

namespace DeskVault.App.Controls;

/// <summary>The five note colours for the strip along a note's top edge.</summary>
public static class NoteColors
{
    public static readonly NoteColor[] All = { NoteColor.Yellow, NoteColor.Red, NoteColor.Green, NoteColor.Blue, NoteColor.Purple };

    private static readonly Dictionary<NoteColor, SolidColorBrush> Brushes = new()
    {
        [NoteColor.Yellow] = ThemeService.Brush("#FFB224"),
        [NoteColor.Red] = ThemeService.Brush("#E5484D"),
        [NoteColor.Green] = ThemeService.Brush("#30A46C"),
        [NoteColor.Blue] = ThemeService.Brush("#0090FF"),
        [NoteColor.Purple] = ThemeService.Brush("#8E4EC6"),
    };

    public static SolidColorBrush? Brush(NoteColor color) => Brushes.GetValueOrDefault(color);

    public static string NameKey(NoteColor color) => color switch
    {
        NoteColor.Yellow => "S.Color.Yellow",
        NoteColor.Red => "S.Color.Red",
        NoteColor.Green => "S.Color.Green",
        NoteColor.Blue => "S.Color.Blue",
        NoteColor.Purple => "S.Color.Purple",
        _ => "S.Color.Clear",
    };
}

/// <summary>The six colour tags: one saturated colour each, readable as a dot on light, dark and clear glass.</summary>
public static class TagColors
{
    public static readonly ItemColor[] All =
        { ItemColor.Red, ItemColor.Orange, ItemColor.Green, ItemColor.Blue, ItemColor.Purple, ItemColor.Gray };

    private static readonly Dictionary<ItemColor, SolidColorBrush> Brushes = new()
    {
        [ItemColor.Red] = ThemeService.Brush("#E5484D"),
        [ItemColor.Orange] = ThemeService.Brush("#F76B15"),
        [ItemColor.Green] = ThemeService.Brush("#30A46C"),
        [ItemColor.Blue] = ThemeService.Brush("#0090FF"),
        [ItemColor.Purple] = ThemeService.Brush("#8E4EC6"),
        [ItemColor.Gray] = ThemeService.Brush("#8B8D98"),
    };

    public static SolidColorBrush? Brush(ItemColor color) => Brushes.GetValueOrDefault(color);

    /// <summary>String key of the colour's name ("S.Color.Red", ...).</summary>
    public static string NameKey(ItemColor color) => color switch
    {
        ItemColor.Red => "S.Color.Red",
        ItemColor.Orange => "S.Color.Orange",
        ItemColor.Green => "S.Color.Green",
        ItemColor.Blue => "S.Color.Blue",
        ItemColor.Purple => "S.Color.Purple",
        ItemColor.Gray => "S.Color.Gray",
        _ => "S.Color.Clear",
    };
}
