using DeskVault.Core.Infrastructure;

namespace DeskVault.Core.Engine;

/// <summary>Never overwrite: finds "name (2).ext" style free paths.</summary>
public static class PathConflictResolver
{
    public static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    public static string GetUniquePath(string desiredPath, ISet<string>? reserved = null)
    {
        if (!Taken(desiredPath, reserved)) return desiredPath;
        var (dir, stem, ext) = Split(desiredPath);
        for (var i = 2; i < 100000; i++)
        {
            var candidate = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!Taken(candidate, reserved)) return candidate;
        }
        throw new IOException("No free file name available for " + desiredPath);
    }

    /// <summary>Path used when the original location of an undone entry is occupied: "name (restored).ext".</summary>
    public static string GetRestorePath(string originalPath)
    {
        if (!Exists(originalPath)) return originalPath;
        var (dir, stem, ext) = Split(originalPath);
        var suffix = CoreText.Get("Suffix.Restored");
        var candidate = Path.Combine(dir, $"{stem} ({suffix}){ext}");
        for (var i = 2; Exists(candidate); i++)
            candidate = Path.Combine(dir, $"{stem} ({suffix} {i}){ext}");
        return candidate;
    }

    private static bool Taken(string path, ISet<string>? reserved) =>
        Exists(path) || (reserved != null && reserved.Contains(path));

    private static (string Dir, string Stem, string Ext) Split(string path)
    {
        var trimmed = path.TrimEnd('\\', '/');
        var dir = Path.GetDirectoryName(trimmed) ?? "";
        var isDir = Directory.Exists(trimmed);
        var name = Path.GetFileName(trimmed);
        if (isDir) return (dir, name, "");
        var ext = Path.GetExtension(name);
        var stem = string.IsNullOrEmpty(ext) ? name : name[..^ext.Length];
        return (dir, stem, ext);
    }
}
