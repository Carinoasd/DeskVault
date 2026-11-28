using System.Buffers;
using System.Globalization;
using System.Text;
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

    /// <summary>
    /// Invisible and direction-changing characters (bidi overrides and isolates, zero-width characters, line and
    /// paragraph separators, control characters, broken surrogates) have no place in anything DeskVault starts: they
    /// can make the confirmation read differently from what actually runs.
    /// </summary>
    public static bool HasDeceptiveCharacters(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        for (var i = 0; i < text.Length;)
        {
            if (Rune.DecodeFromUtf16(text.AsSpan(i), out var rune, out var used) != OperationStatus.Done) return true;
            if (Rune.GetUnicodeCategory(rune) is UnicodeCategory.Format or UnicodeCategory.Control or UnicodeCategory.LineSeparator
                or UnicodeCategory.ParagraphSeparator) return true;
            i += used;
        }
        return false;
    }

    /// <summary>Only absolute http:// and https:// addresses with a host and no embedded credentials.</summary>
    public static bool IsAllowedUrl(string? text, out Uri? uri)
    {
        uri = null;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim();
        if (t.Length > MaxUrlLength || HasDeceptiveCharacters(t) || t.Any(c => char.IsWhiteSpace(c) || c == '"')) return false;
        if (!Uri.TryCreate(t, UriKind.Absolute, out var u)) return false;
        if (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps) return false;
        // A percent-escaped host reads as something other than where a browser goes.
        if (string.IsNullOrEmpty(u.Host) || u.Host.Contains('%') || !string.IsNullOrEmpty(u.UserInfo)) return false;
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
        if (arguments.Length > MaxArgumentsLength || HasDeceptiveCharacters(arguments)) return false;
        if (CommandLine.IsCmdInterpreted(target)) return arguments.IndexOfAny(CmdUnsafe) < 0;
        return true;
    }

    /// <summary>A fully qualified local or UNC path (never a URL, a shell: or ms-settings: moniker, or a relative path).</summary>
    public static bool IsPlainPath(string? target)
    {
        if (string.IsNullOrWhiteSpace(target) || target.Length > 32767 || HasDeceptiveCharacters(target)) return false;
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
    /// One line per entry for the confirmation shown before an imported workspace starts. A web address whose host, as
    /// written, is not exactly the host it reaches (a look-alike Unicode host, a numeric shorthand) also shows that host
    /// in its ASCII (punycode) form. Only the host part is compared, so the real name placed in the path or query
    /// cannot hide the hint.
    /// </summary>
    public static string Describe(WorkspaceEntry entry, string adminMark)
    {
        if (entry.Kind == WorkspaceEntryKind.Url)
        {
            if (!IsAllowedUrl(entry.Target, out var uri) || uri == null) return entry.Target;
            var ascii = uri.IdnHost.Trim('[', ']');
            return string.Equals(HostAsWritten(entry.Target.Trim()), ascii, StringComparison.OrdinalIgnoreCase)
                ? entry.Target
                : $"{entry.Target} ({ascii})";
        }
        var line = entry.Kind == WorkspaceEntryKind.Program && !string.IsNullOrWhiteSpace(entry.Arguments)
            ? $"{entry.Target} {entry.Arguments}"
            : entry.Target;
        return entry.Kind == WorkspaceEntryKind.Program && entry.RunAsAdmin ? line + " " + adminMark : line;
    }

    /// <summary>The host exactly as it appears in an absolute address: after "://", before the port, path, query or fragment.</summary>
    internal static string HostAsWritten(string url)
    {
        var start = url.IndexOf("://", StringComparison.Ordinal);
        if (start < 0) return "";
        var rest = url[(start + 3)..];
        var end = rest.IndexOfAny(new[] { '/', '\\', '?', '#' });
        var authority = end >= 0 ? rest[..end] : rest;
        if (authority.StartsWith('['))
        {
            var close = authority.IndexOf(']');
            return close > 0 ? authority[1..close] : authority;
        }
        var colon = authority.LastIndexOf(':');
        return colon >= 0 ? authority[..colon] : authority;
    }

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
