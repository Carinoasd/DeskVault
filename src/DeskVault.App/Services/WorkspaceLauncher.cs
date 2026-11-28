using System.Diagnostics;
using System.IO;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Core.Workspaces;
using DeskVault.Win32;

namespace DeskVault.App.Services;

/// <summary>
/// One-click workspaces: opens every entry in order (programs, folders, http(s) sites), brings an already running
/// program forward instead of starting a second copy when asked to, and moves new program windows back to their
/// captured place (kept on a connected monitor). Every entry is checked by <see cref="WorkspaceSafety"/> first.
/// </summary>
public static class WorkspaceLauncher
{
    private static readonly int OwnProcessId = Environment.ProcessId;
    private static readonly HashSet<long> Running = new();

    public static async Task LaunchAsync(WorkspaceProfile profile)
    {
        if (!ConfirmIfImported(profile)) return;
        if (!Running.Add(profile.Id)) return;
        try
        {
            AppHost.Current.RecordUsage(Core.Search.WorkspaceSearchSource.PathFor(profile.Id));
            var monitors = DesktopLayerHelper.GetMonitors();
            var problems = new List<string>();
            var placements = new List<Task>();
            foreach (var entry in profile.Entries.OrderBy(e => e.SortOrder))
            {
                var invalid = WorkspaceSafety.Validate(entry);
                if (invalid != null)
                {
                    problems.Add($"{Loc.T(invalid)}: {entry.Target}");
                    continue;
                }
                var problem = entry.Kind switch
                {
                    WorkspaceEntryKind.Url => OpenUrl(entry.Target),
                    WorkspaceEntryKind.Folder => OpenFolder(entry.Target),
                    _ => StartProgram(entry, monitors, placements),
                };
                if (problem != null) problems.Add(problem);
                // A short pause keeps the start order and lets each program create its window.
                await Task.Delay(250);
            }
            ToastService.ShowInfo(Loc.F("S.Ws.Launched", profile.Name),
                problems.Count == 0 ? Loc.F("S.Ws.LaunchedDetail", profile.Entries.Count) : string.Join("\n", problems.Take(4)));
            await Task.WhenAll(placements);
        }
        finally
        {
            Running.Remove(profile.Id);
        }
    }

    /// <summary>
    /// A workspace restored from a backup lists every program (with its arguments and admin flag), folder and site
    /// once before it may start; confirming (or saving it in the editor) marks it as reviewed.
    /// </summary>
    private static bool ConfirmIfImported(WorkspaceProfile profile)
    {
        var s = AppHost.Current.Settings;
        if (!s.UnreviewedWorkspaces.Contains(profile.Id)) return true;
        // Only what would actually start is listed; anything refused by the safety check never runs anyway.
        var lines = profile.Entries.Where(e => WorkspaceSafety.Validate(e) == null).OrderBy(e => e.SortOrder)
            .Select(e => "- " + WorkspaceSafety.Describe(e, Loc.T("S.Ws.AdminMark")));
        if (!Views.InputDialog.Confirm(Loc.F("S.Ws.ReviewConfirm", profile.Name), string.Join("\n", lines), Loc.T("S.Ws.Launch"), danger: true)) return false;
        MarkReviewed(profile.Id);
        return true;
    }

    public static void MarkReviewed(long workspaceId)
    {
        var s = AppHost.Current.Settings;
        if (s.UnreviewedWorkspaces.Remove(workspaceId)) AppHost.Current.SaveSettings();
    }

    private static string? OpenUrl(string target)
    {
        if (!WorkspaceSafety.IsAllowedUrl(target, out var uri) || uri == null) return Loc.T("S.Ws.Invalid.Url") + ": " + target;
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
            return null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AppLogger.Warn("Workspace URL failed", ex);
            return ex.Message;
        }
    }

    private static string? OpenFolder(string folder)
    {
        if (!Directory.Exists(folder)) return Loc.T("S.Toast.OfflineTitle") + ": " + folder;
        var r = ProcessLauncher.OpenFolder(folder);
        return r.Success ? null : r.Error;
    }

    private static string? StartProgram(WorkspaceEntry entry, IReadOnlyList<MonitorDescriptor> monitors, List<Task> placements)
    {
        if (!File.Exists(entry.Target)) return Loc.T("S.Toast.OfflineTitle") + ": " + entry.Target;
        // Shortcuts are matched to windows through the program they start.
        var exe = entry.Target.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? ShortcutResolver.TryGetTarget(entry.Target) ?? entry.Target : entry.Target;
        var bounds = entry.Bounds is { } b ? WorkspaceSafety.Place(b, entry.Monitor, monitors) : (PixelRect?)null;
        var existing = WindowEnumerator.WindowsOf(exe, OwnProcessId);
        if (entry.FocusExisting && existing.Count > 0)
        {
            WindowEnumerator.Place(existing[0].Handle, bounds, activate: true);
            return null;
        }
        var before = existing.Select(w => w.Handle).ToHashSet();
        var result = ProcessLauncher.Open(entry.Target, entry.RunAsAdmin, string.IsNullOrWhiteSpace(entry.Arguments) ? null : entry.Arguments);
        if (result.Cancelled) return null;
        if (!result.Success) return $"{Path.GetFileName(entry.Target)}: {result.Error}";
        if (bounds is { } target) placements.Add(PlaceWhenShownAsync(exe, before, target));
        return null;
    }

    /// <summary>Waits (up to 15 s) for the program's new window and moves it to its place.</summary>
    private static async Task PlaceWhenShownAsync(string exe, HashSet<IntPtr> before, PixelRect bounds)
    {
        for (var i = 0; i < 60; i++)
        {
            await Task.Delay(250);
            var window = WindowEnumerator.WindowsOf(exe, OwnProcessId).FirstOrDefault(w => !before.Contains(w.Handle));
            if (window == null) continue;
            // Give the program a moment to finish its own first layout before moving it.
            await Task.Delay(300);
            WindowEnumerator.Place(window.Handle, bounds, activate: false);
            return;
        }
    }

    /// <summary>Launches by id (tray menu, search bar, box menu).</summary>
    public static void Launch(long id)
    {
        var profile = AppHost.Current.Repository.GetWorkspace(id);
        if (profile != null) _ = LaunchAsync(profile);
    }
}
