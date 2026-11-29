using DeskVault.Core.Models;

namespace DeskVault.Core.Dock;

/// <summary>Sizes of the live window preview cards and of the pop-ups above a dock icon.</summary>
public static class DockPreviewLayout
{
    public const double CardWidth = 232;
    public const double ThumbnailHeight = 136;
    public const double TitleHeight = 30;
    public const double Gap = 10;
    public const double Padding = 10;
    public const double MinCardWidth = 120;

    /// <summary>The largest rectangle with the source's aspect ratio centred inside <paramref name="box"/>.</summary>
    public static PixelRect Fit(PixelRect box, double sourceWidth, double sourceHeight)
    {
        if (!(sourceWidth > 0) || !(sourceHeight > 0) || !(box.Width > 0) || !(box.Height > 0)) return new PixelRect(box.X, box.Y, 0, 0);
        var scale = Math.Min(box.Width / sourceWidth, box.Height / sourceHeight);
        var w = sourceWidth * scale;
        var h = sourceHeight * scale;
        return new PixelRect(box.X + (box.Width - w) / 2, box.Y + (box.Height - h) / 2, w, h);
    }

    /// <summary>Card width for <paramref name="count"/> cards in a row no wider than <paramref name="available"/> (DIP).</summary>
    public static double CardWidthFor(int count, double available)
    {
        if (count <= 0) return CardWidth;
        var room = (available - 2 * Padding - (count - 1) * Gap) / count;
        return Math.Clamp(Math.Floor(room), MinCardWidth, CardWidth);
    }

    /// <summary>Total width of a row of <paramref name="count"/> cards of <paramref name="cardWidth"/>.</summary>
    public static double RowWidth(int count, double cardWidth) =>
        count <= 0 ? 0 : 2 * Padding + count * cardWidth + (count - 1) * Gap;

    /// <summary>Left edge of a pop-up centred over <paramref name="anchorCentre"/>, kept inside [min, max].</summary>
    public static double CentredOver(double anchorCentre, double length, double min, double max) =>
        DockMagnification.ClampStart(anchorCentre - length / 2, length, min, max);
}
