namespace DeskVault.Core.Shelves;

/// <summary>
/// Names typed for a new folder or file in a folder box, or for renaming a file there: only a plain name inside the
/// listed folder, never a path, a device name or something that would replace an existing file.
/// </summary>
public static class NewItemNames
{
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>
    /// A plain file or folder name: not empty, at most 200 characters, no path separators or other characters Windows
    /// refuses, no control characters, not "." or "..", no trailing dot or space, and not a reserved device name.
    /// </summary>
    public static bool IsValidName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 200) return false;
        if (name != name.TrimStart() || name.EndsWith('.') || name.EndsWith(' ')) return false;
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || name.Any(char.IsControl)) return false;
        var stem = name.Split('.')[0].TrimEnd();
        return !Reserved.Contains(stem);
    }

    /// <summary>
    /// The path a new item called <paramref name="name"/> gets inside <paramref name="folder"/>: the name itself, or
    /// "name (2).ext", "name (3).ext", ... when it is taken. Null when the name is not valid.
    /// </summary>
    public static string? FreePath(string folder, string name, Func<string, bool> exists)
    {
        if (!IsValidName(name)) return null;
        var first = Path.Combine(folder, name);
        if (!exists(first)) return first;
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        for (var i = 2; i < 10000; i++)
        {
            var candidate = Path.Combine(folder, $"{stem} ({i}){ext}");
            if (!exists(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>
    /// Where renaming <paramref name="path"/> to <paramref name="name"/> leads: the same folder, a valid name, and not
    /// another existing file or folder (a change of letter case only is allowed). Null when the rename must not happen.
    /// </summary>
    public static string? RenameTarget(string path, string name, Func<string, bool> exists)
    {
        if (!IsValidName(name)) return null;
        var folder = Path.GetDirectoryName(path.TrimEnd('\\', '/'));
        if (string.IsNullOrEmpty(folder)) return null;
        var target = Path.Combine(folder, name);
        if (string.Equals(target, path, StringComparison.Ordinal)) return null;
        var caseOnly = string.Equals(target, path, StringComparison.OrdinalIgnoreCase);
        return !caseOnly && exists(target) ? null : target;
    }
}
