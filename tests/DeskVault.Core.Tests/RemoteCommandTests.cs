using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DeskVault.Core.Infrastructure;

namespace DeskVault.Core.Tests;

/// <summary>
/// 1.2.1 <c>DeskVault.exe --cmd</c>: a fixed list of eleven commands, checked by the sending process and again by the
/// running one; the pipe stays per user, a command never reaches the backup-file path, and the sending process never
/// starts DeskVault (exit 0 handed over, 1 not a valid command, 2 DeskVault is not running).
/// </summary>
public class RemoteCommandTests
{
    private static string RepoRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    [Theory]
    [InlineData("toggle-desktop", RemoteVerb.ToggleDesktop)]
    [InlineData("toggle-dock", RemoteVerb.ToggleDock)]
    [InlineData("toggle-topbar", RemoteVerb.ToggleTopBar)]
    [InlineData("toggle-quiet", RemoteVerb.ToggleQuiet)]
    [InlineData("toggle-theme", RemoteVerb.ToggleTheme)]
    [InlineData("search", RemoteVerb.Search)]
    [InlineData("launchpad", RemoteVerb.Launchpad)]
    [InlineData("dropshelf", RemoteVerb.DropShelf)]
    [InlineData("dashboard", RemoteVerb.Dashboard)]
    [InlineData("tidy-preview", RemoteVerb.TidyPreview)]
    public void EachCommand_Parses_WithoutAnArgument(string name, RemoteVerb verb)
    {
        Assert.True(RemoteCommand.TryParse(new[] { "--cmd", name }, out var command));
        Assert.Equal(verb, command.Verb);
        Assert.Null(command.Argument);
        Assert.Equal(name, command.Name);
    }

    [Fact]
    public void TheList_IsExactlyElevenCommands_WithFixedExitCodes()
    {
        Assert.Equal(new[]
        {
            "toggle-desktop", "toggle-dock", "toggle-topbar", "toggle-quiet", "toggle-theme", "search", "launchpad", "dropshelf", "dashboard",
            "tidy-preview", "workspace",
        }, RemoteCommand.Names);
        Assert.Equal(Enum.GetValues<RemoteVerb>().Length, RemoteCommand.Names.Count);
        Assert.Equal((0, 1, 2), (RemoteCommand.ExitOk, RemoteCommand.ExitInvalid, RemoteCommand.ExitNotRunning));
    }

    [Fact]
    public void TheSwitchAndNames_IgnoreCase_AndWordsBeforeTheSwitchDoNotCount()
    {
        Assert.True(RemoteCommand.TryParse(new[] { "--lang", "en", "--CMD", "Toggle-Dock" }, out var command));
        Assert.Equal(RemoteVerb.ToggleDock, command.Verb);
        Assert.True(RemoteCommand.IsRequested(new[] { "--Cmd" }));
        Assert.False(RemoteCommand.IsRequested(new[] { "--startup", @"C:\Users\使用者\Documents\backup.deskvault" }));
    }

    [Fact]
    public void AnythingElse_IsRefused()
    {
        string[][] refused =
        {
            new[] { "--cmd" },
            new[] { "--cmd", "" },
            new[] { "--cmd", "format" },
            new[] { "--cmd", "toggle_dock" },
            new[] { "--cmd", "toggle-dock", "now" },
            new[] { "--cmd", "search", "--startup" },
            new[] { "--cmd", "dashboard", "control-panel" },
            new[] { "--cmd", "dashboard", "settings", "dock" },
            new[] { "--cmd", "workspace" },
            new[] { "--cmd", "workspace", "   " },
            new[] { "--cmd", "workspace", "a\nb" },
            new[] { "--cmd", "workspace", "tab\there" },
            new[] { "--cmd", "workspace", new string('x', RemoteCommand.MaxArgumentLength + 1) },
            new[] { "toggle-dock" },
        };
        foreach (var args in refused)
            Assert.False(RemoteCommand.TryParse(args, out _), string.Join(" | ", args));
    }

    [Fact]
    public void Dashboard_TakesAnOptionalPage_FromTheDashboardsOwnPages()
    {
        foreach (var page in RemoteCommand.DashboardPages)
        {
            Assert.True(RemoteCommand.TryParse(new[] { "--cmd", "dashboard", page.ToUpperInvariant() }, out var command));
            Assert.Equal(page, command.Argument);
        }
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "src", "DeskVault.App", "Views", "DashboardWindow.xaml.cs"));
        var pages = Regex.Match(source, @"public enum DashboardPage \{ ([^}]+) \}").Groups[1].Value.Split(',').Select(p => p.Trim().ToLowerInvariant());
        Assert.Equal(pages, RemoteCommand.DashboardPages);
    }

    [Fact]
    public void Workspace_TakesItsName_QuotedOrSplitOverWords()
    {
        Assert.True(RemoteCommand.TryParse(new[] { "--cmd", "workspace", "  晨間 寫程式  " }, out var quoted));
        Assert.Equal("晨間 寫程式", quoted.Argument);
        Assert.True(RemoteCommand.TryParse(new[] { "--cmd", "workspace", "Morning", "coding" }, out var split));
        Assert.Equal("Morning coding", split.Argument);
        Assert.True(RemoteCommand.TryParse(new[] { "--cmd", "workspace", new string('x', RemoteCommand.MaxArgumentLength) }, out _));
    }

    [Fact]
    public void Messages_RoundTrip_AndTheRunningSideChecksTheListAgain()
    {
        var sent = RemoteCommand.Names.Where(n => n != "workspace").Select(n => new[] { "--cmd", n })
            .Append(new[] { "--cmd", "dashboard", "radar" })
            .Append(new[] { "--cmd", "workspace", "Morning | coding" });
        foreach (var args in sent)
        {
            Assert.True(RemoteCommand.TryParse(args, out var command));
            var message = command.ToMessage();
            Assert.True(RemoteCommand.IsMessage(message));
            Assert.True(RemoteCommand.TryParseMessage(message, out var received));
            Assert.Equal(command, received);
        }
        // Forged or damaged messages are dropped: never run, never read as a path.
        foreach (var forged in new[]
                 {
                     "|cmd|", "|cmd|format c:", "|cmd|toggle-dock now", "|cmd|workspace ", "|cmd|workspace a\u0007b", "|cmd|dashboard nowhere",
                     "|CMD|toggle-dock", "cmd|toggle-dock", "toggle-dock",
                 })
            Assert.False(RemoteCommand.TryParseMessage(forged, out _), forged);
        Assert.False(RemoteCommand.IsMessage(@"C:\Users\使用者\Documents\backup.deskvault"));
        Assert.False(RemoteCommand.IsMessage(null));
        // '|' can never be part of a Windows path, so a backup file never starts like a command.
        Assert.Contains('|', Path.GetInvalidPathChars());
    }

    /// <summary>
    /// The sending process checks the list first, only asks whether DeskVault runs (its mutex, then the pipe), never
    /// takes the single-instance mutex or starts DeskVault; the pipe stays current-user-only on both ends, lets the
    /// running DeskVault come forward once, and a command never reaches the backup-file path.
    /// </summary>
    [Fact]
    public void Audit_TheSendingProcess_NeverStartsDeskVault_AndThePipeStaysPerUser()
    {
        var app = DockAppAuditTests.App("App.xaml.cs");
        var startup = DockAppAuditTests.MethodBody(app, "protected override void OnStartup(StartupEventArgs e)");
        var cmd = startup.IndexOf("if (RemoteCommand.IsRequested(e.Args))", StringComparison.Ordinal);
        Assert.True(cmd > 0);
        Assert.True(cmd < startup.IndexOf("_mutex = new Mutex(", StringComparison.Ordinal));
        Assert.True(cmd < startup.IndexOf("AppHost.Create()", StringComparison.Ordinal));
        Assert.Contains("Shutdown(SendRemoteCommand(e.Args, suffix));\n            return;", startup);
        var send = DockAppAuditTests.MethodBody(app, "private static int SendRemoteCommand(string[] args, string suffix)");
        Assert.True(send.IndexOf("RemoteCommand.TryParse(args, out var command)", StringComparison.Ordinal) < send.IndexOf("Mutex.TryOpenExisting(", StringComparison.Ordinal));
        Assert.Contains("return RemoteCommand.ExitInvalid;", send);
        Assert.Contains("return RemoteCommand.ExitNotRunning;", send);
        Assert.Contains("OpenRequestListener.TrySend(OpenRequestListener.PipeName(suffix), command.ToMessage())", send);
        Assert.DoesNotContain("new Mutex(", send);

        var pipe = DockAppAuditTests.App("Services", "OpenRequestListener.cs");
        Assert.Contains("PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly", pipe);
        Assert.Contains("new NamedPipeClientStream(\".\", name, PipeDirection.Out, PipeOptions.CurrentUserOnly)", pipe);
        Assert.Contains("ExitResources.Shared.Register(", pipe);
        var trySend = DockAppAuditTests.MethodBody(pipe, "public static bool TrySend(string name, string message)");
        Assert.True(trySend.IndexOf("Win32.ForegroundRights.AllowNextActivation();", StringComparison.Ordinal) < trySend.IndexOf("client.Write(", StringComparison.Ordinal));
        var listen = DockAppAuditTests.MethodBody(pipe, "private async Task ListenAsync()");
        Assert.Contains("if (RemoteCommand.TryParseMessage(text, out var command)) _onCommand(command);", listen);
        Assert.True(listen.IndexOf("if (RemoteCommand.IsMessage(text))", StringComparison.Ordinal) < listen.IndexOf("BackupFileAssociation.BackupArgument(", StringComparison.Ordinal));
        Assert.Contains("else if (text != null && BackupFileAssociation.BackupArgument(new[] { text }) is { } path) _onBackupFile(path);", listen);
    }

    /// <summary>
    /// The running side does what the hotkey, tray item or Alt+Q command does and nothing else: every command is
    /// handled, nothing is started from a path, and a workspace goes through the launcher (its safety checks and the
    /// review of one restored from a backup) or, when no name matches, only shows a short hint.
    /// </summary>
    [Fact]
    public void Audit_TheRunningSide_OnlyRunsTheListedActions()
    {
        var run = DockAppAuditTests.App("Services", "RemoteCommands.cs");
        foreach (var verb in Enum.GetNames<RemoteVerb>())
            Assert.Contains("case RemoteVerb." + verb + ":", run);
        Assert.DoesNotMatch(@"Process\.Start|ProcessLauncher|ShellActions|LaunchToolWithFiles|Repository\.(?:Insert|Update|Delete)", run);
        Assert.Contains("WorkspaceLauncher.Launch(match.Id);", run);
        Assert.Contains("ToastService.ShowInfo(Loc.F(\"S.Cmd.WorkspaceMissing\", name), \"\");", run);
        Assert.Contains("command => Dispatcher.BeginInvoke(() => RemoteCommands.Run(command))", DockAppAuditTests.App("App.xaml.cs"));
        var launcher = DockAppAuditTests.App("Services", "WorkspaceLauncher.cs");
        Assert.Contains("if (!ConfirmIfImported(profile)) return;", launcher);
        Assert.Contains("var invalid = WorkspaceSafety.Validate(entry);", launcher);
        // Alt+Q "> theme" and --cmd share one switch.
        Assert.Contains("ThemeService.ToggleLightDark", DockAppAuditTests.App("Services", "QuickRows.cs"));
        foreach (var lang in new[] { "zh-TW", "zh-CN", "en" })
            Assert.Contains("x:Key=\"S.Cmd.WorkspaceMissing\"", DockAppAuditTests.App("Strings", $"Strings.{lang}.xaml"));
    }

    [Fact]
    public void TheReadmes_ListEveryCommand_AndTheExitCodes()
    {
        foreach (var readme in new[] { "README.md", "README.zh-CN.md", "README.en.md" })
        {
            var text = File.ReadAllText(Path.Combine(RepoRoot(), readme));
            Assert.Contains("| `--cmd <", text);
            foreach (var name in RemoteCommand.Names)
                Assert.Contains("| `" + name, text);
            foreach (var code in new[] { "`0`", "`1`", "`2`" })
                Assert.Contains(code, text);
        }
    }
}
