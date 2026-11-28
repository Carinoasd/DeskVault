using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Core.Rules;

namespace DeskVault.Core.Shelves;

/// <summary>A new desktop entry and the category tab it goes to.</summary>
public sealed record IntakeDecision(string Path, string CategoryKey);

/// <summary>
/// Desktop auto-intake: new files and shortcuts saved to the desktop show up in a box even while the Windows desktop
/// icons are hidden. Pure decisions only; the watcher lives in the app.
/// </summary>
public static class DesktopIntake
{
    /// <summary>Entries that never enter a box on their own: downloads in progress, Office lock files, desktop.ini, known paths.</summary>
    public static bool ShouldIgnore(string path, IReadOnlySet<string>? known = null)
    {
        if (string.IsNullOrWhiteSpace(path) || VirtualItems.IsVirtual(path)) return true;
        var name = Path.GetFileName(path.TrimEnd('\\', '/'));
        if (string.IsNullOrEmpty(name)) return true;
        if (FileGuards.IsTemporary(name)) return true;
        if (string.Equals(name, "desktop.ini", StringComparison.OrdinalIgnoreCase)) return true;
        return known != null && known.Contains(path);
    }

    /// <summary>Hidden or system entries (and entries that cannot be read) are left alone.</summary>
    public static bool IsHiddenOrSystem(string path)
    {
        try
        {
            return FileGuards.IsHiddenOrSystem(File.GetAttributes(path));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return true;
        }
    }

    /// <summary>Smart: tools and folders by keyword category, everything else (and unmatched) into the inbox. Inbox: always the inbox.</summary>
    public static IReadOnlyList<IntakeDecision> Plan(IEnumerable<string> newPaths, IntakeStrategy strategy, IReadOnlySet<string> known)
    {
        var list = new List<IntakeDecision>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in newPaths)
        {
            if (!seen.Add(p) || ShouldIgnore(p, known)) continue;
            list.Add(new IntakeDecision(p, strategy == IntakeStrategy.Inbox ? AutoCategorizer.Inbox : CategoryFor(p)));
        }
        return list;
    }

    public static string CategoryFor(string path)
    {
        var name = Path.GetFileName(path.TrimEnd('\\', '/'));
        var isDirectory = Directory.Exists(path);
        if (!isDirectory && !AutoCategorizer.IsToolPath(path)) return AutoCategorizer.Inbox;
        return AutoCategorizer.MatchCategory(name) ?? AutoCategorizer.Inbox;
    }

    /// <summary>The first tab named after the category in any of the three languages (box order is the caller's).</summary>
    public static ShelfTab? FindCategoryTab(IEnumerable<ShelfTab> tabs, string categoryKey)
    {
        var names = CoreText.AllTranslations(categoryKey).ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        if (names.Count == 0) names.Add(categoryKey);
        return tabs.FirstOrDefault(t => names.Contains(t.Name.Trim()));
    }

    /// <summary>
    /// A reference whose file is gone may be removed automatically only when it pointed directly into the local
    /// user desktop on a fixed drive. Network paths, removable or external drives, sub-folders and every other
    /// location keep the greyed "offline" protection.
    /// </summary>
    public static bool MayRemoveVanished(string path, string userDesktop, Func<string?, bool>? isLocalFixedDrive = null)
    {
        if (VirtualItems.IsVirtual(path) || string.IsNullOrWhiteSpace(path) || string.IsNullOrWhiteSpace(userDesktop)) return false;
        if (IsUncOrDevicePath(path) || IsUncOrDevicePath(userDesktop)) return false;
        string full;
        try
        {
            full = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
        var parent = Path.GetDirectoryName(full.TrimEnd('\\', '/'));
        if (!DataPaths.PathEquals(parent, userDesktop)) return false;
        return (isLocalFixedDrive ?? IsLocalFixedDrive)(Path.GetPathRoot(full));
    }

    /// <summary>The references of <paramref name="candidates"/> that are gone and may be removed (see <see cref="MayRemoveVanished"/>).</summary>
    public static IReadOnlyList<string> VanishedToRemove(IEnumerable<string> candidates, string userDesktop, Func<string, bool> exists,
        Func<string?, bool>? isLocalFixedDrive = null) =>
        candidates.Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(p => MayRemoveVanished(p, userDesktop, isLocalFixedDrive) && !exists(p))
            .ToList();

    private static bool IsUncOrDevicePath(string path) =>
        path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal);

    public static bool IsLocalFixedDrive(string? root)
    {
        if (string.IsNullOrEmpty(root) || IsUncOrDevicePath(root)) return false;
        try
        {
            return new DriveInfo(root).DriveType == DriveType.Fixed;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
