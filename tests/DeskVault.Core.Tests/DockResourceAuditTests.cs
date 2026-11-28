namespace DeskVault.Core.Tests;

/// <summary>
/// 1.2 phase 6 self-review: everything the dock creates is released on every exit path, window events never reach
/// SQLite, the smart auto-hide stays cheap, the context menu can close, and the sandbox resource check covers the dock.
/// </summary>
public class DockResourceAuditTests
{
    private static readonly string Service = DockAppAuditTests.App("Services", "DockService.cs");

    [Fact]
    public void DockWindowsTimersAndAnimation_AreOnTheExitList()
    {
        Assert.Contains("_exitToken = ExitResources.Shared.Register(\"Dock windows, edge strips, timers and wave animation\", ReleaseOnExit);", Service);
        var release = DockAppAuditTests.MethodBody(Service, "private void ReleaseOnExit()");
        // The exit list may run on the watchdog thread: the UI work is handed to the dispatcher.
        Assert.Contains("dispatcher.CheckAccess()", release);
        Assert.Contains("dispatcher.BeginInvoke(Stop)", release);
        var stop = DockAppAuditTests.MethodBody(Service, "private void Stop()");
        foreach (var expected in new[] { "_midnight.Stop();", "_leaveGrace.Stop();", "_smartPoll.Stop();", "_watcher?.Dispose();", "_window.Close();", "t.Close();", "token?.Dispose();", "Stopped?.Invoke(" })
            Assert.Contains(expected, stop);
        // The token goes last, after the window is gone, so its release finds nothing left.
        Assert.True(stop.IndexOf("_window = null;", StringComparison.Ordinal) < stop.IndexOf("token?.Dispose();", StringComparison.Ordinal));

        var popups = DockAppAuditTests.App("Services", "DockPopups.cs");
        Assert.Contains("_open.Stop();", DockAppAuditTests.MethodBody(popups, "public void CloseAll()"));
        Assert.Contains("_close.Stop();", DockAppAuditTests.MethodBody(popups, "public void CloseAll()"));
        var edge = DockAppAuditTests.App("Views", "DockEdgeTrigger.cs");
        Assert.Contains("_dwell.Stop();", DockAppAuditTests.MethodBody(edge, "protected override void OnClosed(EventArgs e)"));
        Assert.Contains("_stepAside.Stop();", DockAppAuditTests.MethodBody(edge, "protected override void OnClosed(EventArgs e)"));
        var launchpad = DockAppAuditTests.App("Views", "LaunchpadWindow.cs");
        Assert.Contains("ThemeService.ThemeChanged -= OnThemeChanged;", DockAppAuditTests.MethodBody(launchpad, "protected override void OnClosed(EventArgs e)"));
        Assert.Contains("ThemeService.ThemeChanged -= OnThemeChanged;", DockAppAuditTests.MethodBody(DockAppAuditTests.App("Views", "DockStackPopup.cs"), "protected override void OnClosed(EventArgs e)"));
    }

    [Fact]
    public void WindowEvents_NeverReadSqlite_AndSmartHideStaysCheap()
    {
        foreach (var signature in new[] { "public void Refresh(", "private List<DockSlotData> BuildSlots()", "public void EvaluateVisibility()", "private void CheckForeground()" })
            Assert.DoesNotContain("Repository", DockAppAuditTests.MethodBody(Service, signature));
        Assert.Contains("_watcher?.Track(_windows.Select(w => w.Handle));", Service);
        Assert.Contains("Interval = TimeSpan.FromMilliseconds(400)", Service);
        var poll = DockAppAuditTests.MethodBody(Service, "private void CheckForeground()");
        Assert.DoesNotContain("WindowEnumerator", poll);
        Assert.Contains("if (_foregroundCovers == covers) return;", poll);
        Assert.Contains("var poll = !quiet && s.DockVisibility == DockVisibility.SmartHide;", Service);
    }

    [Fact]
    public void ContextMenu_HasAForegroundOwner()
    {
        var menu = DockAppAuditTests.MethodBody(Service, "private void OnContextMenu(DockSlotData? slot)");
        Assert.Contains("anchor.Activate();", menu);
        Assert.Contains("m.Menu.PlacementTarget = anchor;", menu);
        Assert.Contains("_menuAnchor?.Close();", DockAppAuditTests.MethodBody(Service, "private void Stop()"));
    }

    [Fact]
    public void SandboxResourceCheck_CyclesTheDock()
    {
        var probe = DockAppAuditTests.App("Services", "LeakProbe.cs");
        Assert.Contains("await DockRound(closed);", probe);
        Assert.Contains("host.Settings.DockEnabled = false;", probe);
        Assert.Contains("dock.Popups.DemoOpen(slot.Key, preview: true);", probe);
        Assert.Contains("Views.LaunchpadWindow.Toggle();", probe);
        Assert.Contains("dwm={Win32.DwmThumbnail.LiveCount}, exitList={ExitResources.Shared.Count}", probe);
    }
}
