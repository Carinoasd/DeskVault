using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;

namespace DeskVault.Core.Rules;

/// <summary>Global protections that outrank every rule: whitelist, pinned items, temp/download-in-progress files.</summary>
public static class FileGuards
{
    public static readonly IReadOnlyList<string> TemporaryExtensions = new[] { ".crdownload", ".part", ".tmp", ".download", ".partial", ".opdownload", ".!ut" };

    public static bool IsTemporary(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        if (name.StartsWith("~$", StringComparison.Ordinal)) return true;
        var ext = Path.GetExtension(name).ToLowerInvariant();
        return TemporaryExtensions.Contains(ext);
    }

    public static bool IsHiddenOrSystem(FileAttributes attributes) =>
        (attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0;

    public static string NormalizeExtension(string ext)
    {
        var e = ext.Trim().ToLowerInvariant();
        if (e.Length == 0) return e;
        return e.StartsWith('.') ? e : "." + e;
    }

    public static bool IsNameWhitelisted(string name, AppSettings settings) =>
        settings.WhitelistNames.Any(n => string.Equals(n.Trim(), name, StringComparison.OrdinalIgnoreCase));

    public static bool IsExtensionWhitelisted(string extension, AppSettings settings)
    {
        if (string.IsNullOrEmpty(extension)) return false;
        var ext = NormalizeExtension(extension);
        return settings.WhitelistExtensions.Any(e => NormalizeExtension(e) == ext);
    }

    public static bool IsPinned(string fullPath, AppSettings settings) =>
        settings.PinnedPaths.Any(p => DataPaths.PathEquals(p, fullPath));

    /// <summary>True when the entry must never be moved or deleted automatically.</summary>
    public static bool IsProtected(FileCandidate candidate, AppSettings settings, bool ignoreExtensionWhitelist = false)
    {
        if (IsTemporary(candidate.Name)) return true;
        if (IsNameWhitelisted(candidate.Name, settings)) return true;
        if (IsPinned(candidate.FullPath, settings)) return true;
        if (!candidate.IsDirectory && !ignoreExtensionWhitelist && IsExtensionWhitelisted(candidate.Extension, settings)) return true;
        return false;
    }

    /// <summary>Cooldown is satisfied when both creation and last-write time are older than the given days.</summary>
    public static bool IsPastCooldown(FileCandidate candidate, int cooldownDays, DateTime now)
    {
        if (cooldownDays <= 0) return true;
        var threshold = now.AddDays(-cooldownDays);
        return candidate.Created <= threshold && candidate.Modified <= threshold;
    }
}
