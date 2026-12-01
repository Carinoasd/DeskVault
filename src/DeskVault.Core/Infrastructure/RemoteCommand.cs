using System.Diagnostics.CodeAnalysis;

namespace DeskVault.Core.Infrastructure;

/// <summary>What <c>DeskVault.exe --cmd</c> can ask the running DeskVault to do; nothing outside this list ever runs.</summary>
public enum RemoteVerb
{
    ToggleDesktop,
    ToggleDock,
    ToggleTopBar,
    ToggleQuiet,
    ToggleTheme,
    Search,
    Launchpad,
    DropShelf,
    Dashboard,
    TidyPreview,
    Workspace,
}

/// <summary>
/// Command-line remote control: <c>DeskVault.exe --cmd &lt;command&gt; [argument]</c> hands one whitelisted command to
/// the running DeskVault over its per-user named pipe and ends at once; it never starts DeskVault. The same whitelist
/// is checked twice: by the sending process (an invalid command never leaves it) and by the running one (anything
/// else arriving on the pipe is dropped). Exit codes: 0 handed over, 1 not a valid command, 2 DeskVault is not running.
/// </summary>
public sealed record RemoteCommand(RemoteVerb Verb, string? Argument = null)
{
    public const string Switch = "--cmd";

    public const int ExitOk = 0;
    public const int ExitInvalid = 1;
    public const int ExitNotRunning = 2;

    /// <summary>Longest workspace name accepted.</summary>
    public const int MaxArgumentLength = 100;

    /// <summary>Starts every command on the pipe. A file path cannot contain '|', so a .deskvault path never looks like one.</summary>
    public const string MessagePrefix = "|cmd|";

    private static readonly (string Name, RemoteVerb Verb)[] Verbs =
    {
        ("toggle-desktop", RemoteVerb.ToggleDesktop),
        ("toggle-dock", RemoteVerb.ToggleDock),
        ("toggle-topbar", RemoteVerb.ToggleTopBar),
        ("toggle-quiet", RemoteVerb.ToggleQuiet),
        ("toggle-theme", RemoteVerb.ToggleTheme),
        ("search", RemoteVerb.Search),
        ("launchpad", RemoteVerb.Launchpad),
        ("dropshelf", RemoteVerb.DropShelf),
        ("dashboard", RemoteVerb.Dashboard),
        ("tidy-preview", RemoteVerb.TidyPreview),
        ("workspace", RemoteVerb.Workspace),
    };

    /// <summary>Every command name, in the order the README lists them.</summary>
    public static IReadOnlyList<string> Names { get; } = Verbs.Select(v => v.Name).ToArray();

    /// <summary>The dashboard pages <c>dashboard &lt;page&gt;</c> accepts.</summary>
    public static IReadOnlyList<string> DashboardPages { get; } =
        new[] { "shelves", "tidy", "notes", "workspaces", "duplicates", "radar", "history", "settings", "dock" };

    public string Name => Verbs.First(v => v.Verb == Verb).Name;

    public static bool IsRequested(IReadOnlyList<string> args) =>
        args.Any(a => string.Equals(a, Switch, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The words after <c>--cmd</c>: a command name (any case), then its argument. A workspace name may arrive split over
    /// several words (no quotes); every other command takes nothing more, except an optional dashboard page.
    /// </summary>
    public static bool TryParse(IReadOnlyList<string> args, [NotNullWhen(true)] out RemoteCommand? command)
    {
        command = null;
        var at = -1;
        for (var i = 0; i < args.Count; i++)
        {
            if (!string.Equals(args[i], Switch, StringComparison.OrdinalIgnoreCase)) continue;
            at = i;
            break;
        }
        if (at < 0 || at + 1 >= args.Count) return false;
        return TryCreate(args[at + 1], args.Skip(at + 2).ToList(), out command);
    }

    /// <summary>What goes over the pipe: the prefix, the command name and its argument.</summary>
    public string ToMessage() => MessagePrefix + Name + (Argument is null ? "" : " " + Argument);

    public static bool IsMessage([NotNullWhen(true)] string? text) => text != null && text.StartsWith(MessagePrefix, StringComparison.Ordinal);

    /// <summary>The running DeskVault's side: a message from the pipe, checked against the whitelist again.</summary>
    public static bool TryParseMessage(string? text, [NotNullWhen(true)] out RemoteCommand? command)
    {
        command = null;
        if (!IsMessage(text)) return false;
        var body = text[MessagePrefix.Length..];
        var space = body.IndexOf(' ');
        return space < 0
            ? TryCreate(body, Array.Empty<string>(), out command)
            : TryCreate(body[..space], new[] { body[(space + 1)..] }, out command);
    }

    private static bool TryCreate(string name, IReadOnlyList<string> rest, [NotNullWhen(true)] out RemoteCommand? command)
    {
        command = null;
        var match = Verbs.FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));
        if (match.Name == null) return false;
        switch (match.Verb)
        {
            case RemoteVerb.Dashboard:
                if (rest.Count > 1) return false;
                if (rest.Count == 0)
                {
                    command = new RemoteCommand(RemoteVerb.Dashboard);
                    return true;
                }
                var page = DashboardPages.FirstOrDefault(p => string.Equals(p, rest[0].Trim(), StringComparison.OrdinalIgnoreCase));
                if (page == null) return false;
                command = new RemoteCommand(RemoteVerb.Dashboard, page);
                return true;
            case RemoteVerb.Workspace:
                var workspace = string.Join(" ", rest).Trim();
                if (workspace.Length is 0 or > MaxArgumentLength || workspace.Any(char.IsControl)) return false;
                command = new RemoteCommand(RemoteVerb.Workspace, workspace);
                return true;
            default:
                if (rest.Count > 0) return false;
                command = new RemoteCommand(match.Verb);
                return true;
        }
    }
}
