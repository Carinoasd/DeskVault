using DeskVault.Core.Infrastructure;
using DeskVault.Core.Layout;
using DeskVault.Core.Models;

namespace DeskVault.Core.Workspaces;

/// <summary>Checks every workspace entry before anything is started: only http(s) sites, local paths and safe arguments.</summary>
public static class WorkspaceSafety
{
    public const int MaxUrlLength = 2048;
    public const int MaxArgumentsLength = 2000;

    /// <summary>
    /// Characters cmd.exe still interprets in an argument string for batch files and shortcuts (which may point to one):
    /// expansion (% ! ^), quoting, command chaining and redirection.
    /// </summary>
    private static readonly char[] CmdUnsafe = { '%', '!', '^', '"', '&', '|', '<', '>', '(', ')', '\r', '\n', '\0' };

    /// <summary>Only absolute http:// and https:// addresses with a host and no embedded credentials.</summary>
    public static bool IsAllowedUrl(string? text, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim();
        if (t.Length > MaxUrlLength || t.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c == '"')) return false;
        if (!Uri.TryCreate(t, UriKind.Absolute, out var u)) return false;
        if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) return false;
        if (string.IsNullOrEmpty(u.Host) || !string.IsNullOrEmpty(u.UserInfo)) return false;
        uri = u;
        return true;
    }

    /// <summary>
    /// Free-text arguments typed for a program. Batch files and shortcuts refuse every character cmd.exe would act on;
    /// other programs refuse only line breaks and NUL (which could start a second command line).
    /// </summary>
    public static bool AreArgumentsSafe(string target, string? arguments)
    {
        if (string.IsNullOrEmpty(arguments)) return true;
        if (arguments.Length > MaxArgumentsLength) return false;
        if (CommandLine.IsCmdInterpreted(target)) return arguments.IndexOfAny(CmdUnsafe) < 0;
        return arguments.IndexOfAny(new[] { '\r', '\n', '\0' }) < 0;
    }

    /// <summary>A fully qualified local or UNC path (never a URL, a shell: or ms-settings: moniker, or a relative path).</summary>
    public static bool IsPlainPath(string? target)
    {
        if (string.IsNullOrWhiteSpace(target) || target.Length > 32767) return false;
        if (target.Contains("://", StringComparison.Ordinal) || VirtualItems.IsVirtual(target)) return false;
        if (target.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || target.Contains('"')) return false;
        // Device namespaces (\\?\, \\.\) are not something a workspace opens.
        if (target.StartsWith(@"\\?\", StringComparison.Ordinal) || target.StartsWith(@"\\.\", StringComparison.Ordinal)) return false;
        try
        {
            return Path.IsPathFullyQualified(target) && !(target.Length > 2 && target[1] == ':' && target.IndexOf(':', 2) >= 0);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Null when the entry may be started, otherwise the string key of the reason ("S.Ws.Invalid.*").</summary>
    public static string? Validate(WorkspaceEntry entry) => entry.Kind switch
    {
        WorkspaceEntryKind.Url => IsAllowedUrl(entry.Target, out _) ? null : "S.Ws.Invalid.Url",
        WorkspaceEntryKind.Folder => IsPlainPath(entry.Target) ? null : "S.Ws.Invalid.Path",
        WorkspaceEntryKind.Program when !IsPlainPath(entry.Target) => "S.Ws.Invalid.Path",
        WorkspaceEntryKind.Program when !AreArgumentsSafe(entry.Target, entry.Arguments) => "S.Ws.Invalid.Args",
        WorkspaceEntryKind.Program => null,
        _ => "S.Ws.Invalid.Path",
    };

    /// <summary>
    /// Where a captured window goes back to: the monitor it was captured on when that monitor is still connected,
    /// otherwise the monitor showing most of it (never off-screen).
    /// </summary>
    public static PixelRect Place(PixelRect saved, string? monitor, IReadOnlyList<MonitorDescriptor> monitors)
    {
        if (monitors.Count == 0) return saved;
        var same = monitor == null ? null : monitors.FirstOrDefault(m => string.Equals(m.DeviceName, monitor, StringComparison.OrdinalIgnoreCase));
        if (same != null && saved.Intersect(same.WorkArea).Area > 0) return ScreenClamp.FitInto(saved, same.WorkArea);
        return ScreenClamp.Clamp(saved, monitors);
    }
}
