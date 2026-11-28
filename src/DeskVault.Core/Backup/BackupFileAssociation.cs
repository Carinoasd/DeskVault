namespace DeskVault.Core.Backup;

/// <summary>
/// The optional per-user ".deskvault" file association: the values written under HKCU\Software\Classes (no
/// administrator rights, nothing machine-wide) and how a launch argument is recognised as a backup to restore.
/// DeskVault.Win32 applies the values; opening a file only ever shows the usual restore confirmation.
/// </summary>
public static class BackupFileAssociation
{
    public const string ProgId = "DeskVault.Backup";

    /// <summary>The only registry branch the association touches, under HKEY_CURRENT_USER.</summary>
    public const string ClassesKey = @"Software\Classes";

    /// <summary>One value below <see cref="ClassesKey"/>; an empty <paramref name="Name"/> is the key's default value.</summary>
    public sealed record RegistryValue(string SubKey, string Name, string Value);

    /// <summary>Options that take the next argument as their value (never a backup file).</summary>
    private static readonly string[] OptionsWithValue = { "--lang", "--theme", "--capture" };

    /// <summary>Everything written for <paramref name="exePath"/> (a full path; quoted in the command).</summary>
    public static IReadOnlyList<RegistryValue> Values(string exePath, string description)
    {
        if (!IsUsableExePath(exePath)) throw new ArgumentException("A full path to DeskVault.exe is required.", nameof(exePath));
        return new[]
        {
            new RegistryValue(FullBackup.Extension, "", ProgId),
            new RegistryValue(FullBackup.Extension + @"\OpenWithProgids", ProgId, ""),
            new RegistryValue(ProgId, "", string.IsNullOrWhiteSpace(description) ? "DeskVault" : description.Trim()),
            new RegistryValue(ProgId + @"\DefaultIcon", "", $"\"{exePath}\",0"),
            new RegistryValue(ProgId + @"\shell\open\command", "", OpenCommand(exePath)),
        };
    }

    /// <summary>The open command: the quoted executable and the quoted file ("%1"), nothing else.</summary>
    public static string OpenCommand(string exePath) => $"\"{exePath}\" \"%1\"";

    public static bool IsUsableExePath(string? exePath) =>
        !string.IsNullOrWhiteSpace(exePath) && Path.IsPathFullyQualified(exePath) && exePath.IndexOfAny(new[] { '"', '%', '\r', '\n' }) < 0
        && exePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The .deskvault file in <paramref name="args"/> (an association launch or a file dropped on the exe), as a full
    /// path; null when there is none. Options and their values are skipped; relative paths, other extensions and
    /// paths with invalid characters never count. The file itself is checked later, like any backup.
    /// </summary>
    public static string? BackupArgument(IReadOnlyList<string> args)
    {
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            if (OptionsWithValue.Contains(a, StringComparer.OrdinalIgnoreCase))
            {
                i++;
                continue;
            }
            if (string.IsNullOrWhiteSpace(a) || a.StartsWith("--", StringComparison.Ordinal)) continue;
            var path = a.Trim().Trim('"');
            if (path.Length > 4096 || !path.EndsWith(FullBackup.Extension, StringComparison.OrdinalIgnoreCase)) continue;
            if (path.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || path.Any(char.IsControl) || !Path.IsPathFullyQualified(path)) continue;
            try
            {
                return Path.GetFullPath(path);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                // Not a usable path: keep looking.
            }
        }
        return null;
    }
}
