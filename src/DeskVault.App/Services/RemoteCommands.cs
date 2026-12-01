using DeskVault.App.Views;
using DeskVault.Core.Infrastructure;

namespace DeskVault.App.Services;

/// <summary>
/// Runs a <c>--cmd</c> command in the running DeskVault: exactly what its hotkey, tray item or Alt+Q command does,
/// nothing else. A workspace starts through <see cref="WorkspaceLauncher"/> (its safety checks, and the review of one
/// restored from a backup); a name that matches no workspace only shows a short hint.
/// </summary>
public static class RemoteCommands
{
    public static void Run(RemoteCommand command)
    {
        if (!AppHost.IsInitialized) return;
        var host = AppHost.Current;
        var s = host.Settings;
        AppLogger.Info("Command line: " + command.Name);
        switch (command.Verb)
        {
            case RemoteVerb.ToggleDesktop:
                host.ToggleDesktopWindows();
                break;
            case RemoteVerb.ToggleDock:
                s.DockEnabled = !s.DockEnabled;
                host.SaveSettings();
                break;
            case RemoteVerb.ToggleTopBar:
                s.TopBarEnabled = !s.TopBarEnabled;
                host.SaveSettings();
                break;
            case RemoteVerb.ToggleQuiet:
                host.Quiet?.ToggleManual();
                break;
            case RemoteVerb.ToggleTheme:
                ThemeService.ToggleLightDark();
                break;
            case RemoteVerb.Search:
                host.Search?.Toggle();
                break;
            case RemoteVerb.Launchpad:
                LaunchpadWindow.Toggle();
                break;
            case RemoteVerb.DropShelf:
                host.DropShelf?.ToggleAtCursor();
                break;
            case RemoteVerb.Dashboard:
                DashboardLauncher.Show(command.Argument != null && Enum.TryParse<DashboardPage>(command.Argument, true, out var page) ? page : DashboardPage.Shelves);
                break;
            case RemoteVerb.TidyPreview:
                DryRunPreviewDialog.ShowSuggested();
                break;
            case RemoteVerb.Workspace:
                LaunchWorkspace(command.Argument ?? "");
                break;
        }
    }

    /// <summary>By name: an exact match first, then ignoring case.</summary>
    private static void LaunchWorkspace(string name)
    {
        var workspaces = AppHost.Current.Repository.GetWorkspaces();
        var match = workspaces.FirstOrDefault(w => string.Equals(w.Name.Trim(), name, StringComparison.Ordinal))
                    ?? workspaces.FirstOrDefault(w => string.Equals(w.Name.Trim(), name, StringComparison.OrdinalIgnoreCase));
        if (match == null)
        {
            ToastService.ShowInfo(Loc.F("S.Cmd.WorkspaceMissing", name), "");
            return;
        }
        WorkspaceLauncher.Launch(match.Id);
    }
}
