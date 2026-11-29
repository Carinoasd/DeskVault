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

    /// <summary>Findings of the independent review, each kept fixed.</summary>
    [Fact]
    public void ReviewFindings_StayFixed()
    {
        // 1. A preview, stack, menu or drag ending lets an edge-revealed dock tuck itself away again.
        var engagement = DockAppAuditTests.MethodBody(Service, "public void EngagementEnded()");
        Assert.Contains("_leaveGrace.Start();", engagement);
        var popups = DockAppAuditTests.App("Services", "DockPopups.cs");
        Assert.Contains("_dock.EngagementEnded();", popups);
        Assert.Contains("_stack.Dismissed += (_, _) => _dock.EngagementEnded();", popups);
        Assert.Contains("else EngagementEnded();", Service);

        // 2. The taskbar moving or switching auto-hide (SPI_SETWORKAREA) moves the dock and its strips.
        var window = DockAppAuditTests.App("Views", "DockWindow.cs");
        Assert.Contains("case WM_SETTINGCHANGE when wParam.ToInt64() == SPI_SETWORKAREA:", window);
        Assert.Contains("_window.WorkAreaChanged += OnWorkAreaChanged;", Service);
        Assert.Contains("RebuildTriggers();", DockAppAuditTests.MethodBody(Service, "private void OnWorkAreaChanged()"));

        // 3. A click decides with the foreground window of that moment; DeskVault's own focus changes refresh the dots.
        Assert.Contains("entry.IsActive = entry.Windows.Any(w => w.Handle == foreground);", Service);
        Assert.Contains("Application.Current.Activated += OnOwnActivation;", Service);
        Assert.Contains("app.Activated -= OnOwnActivation;", DockAppAuditTests.MethodBody(Service, "private void Stop()"));

        // 5. Reorder and insert positions count the icons shown, not stored rows without an icon; no duplicate pins.
        Assert.Contains("var visible = VisibleSection(moved.IsStack);", DockAppAuditTests.MethodBody(Service, "private void OnReordered("));
        Assert.Contains("StoredIndex(", DockAppAuditTests.MethodBody(Service, "private void OnFilesDropped("));
        Assert.Contains("if (!repo.IsPinnedToDock(path)) repo.InsertDockItem(", Service);

        // 6. After a DPI change the dock, its strips and the launchpad put themselves back where they belong.
        Assert.Contains("case WM_DPICHANGED:", window);
        Assert.Contains("if (msg == 0x02E0)", DockAppAuditTests.App("Views", "DockEdgeTrigger.cs"));
        Assert.Contains("if (msg == 0x02E0 && _bounds is { } b)", DockAppAuditTests.App("Views", "LaunchpadWindow.cs"));

        // A press that started before the icons were rebuilt can no longer point past the end.
        Assert.Contains("_pressed = -1;", DockAppAuditTests.MethodBody(window, "private void Rebuild("));
        Assert.Contains("pressed >= _slots.Count", window);
        // Leaving the dock always takes the name bubble away, even when the wave was already at rest.
        Assert.Contains("if (!inside) UpdateHover(-1);", DockAppAuditTests.MethodBody(window, "private void SetPointer("));
        Assert.DoesNotContain("if (rest.Equals(_pointer)) return;", window);
    }

    /// <summary>
    /// Screenshot pixels come from DeskVault's own windows only (PrintWindow of one window, never the screen), and only
    /// the sandbox walkthrough uses them.
    /// </summary>
    [Fact]
    public void WindowSnapshots_AreOwnWindowsOnly_AndSandboxOnly()
    {
        var snapshot = File.ReadAllText(Path.Combine(Path.GetDirectoryName(DockAppAuditTests.AppPath())!, "DeskVault.Win32", "WindowSnapshot.cs"));
        Assert.Contains("if (processId != (uint)Environment.ProcessId) return null;", snapshot);
        Assert.DoesNotMatch(@"GetDesktopWindow|CopyFromScreen|BitBlt", snapshot);
        var capture = DockAppAuditTests.App("Services", "DiagnosticsCapture.cs");
        Assert.Contains("Win32.WindowSnapshot.Capture(", capture);
        Assert.Contains("if (TargetFolder == null) return;", DockAppAuditTests.MethodBody(capture, "public static void CaptureComposite(string name)"));
        var users = Directory.EnumerateFiles(DockAppAuditTests.AppPath(), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .Where(f => File.ReadAllText(f).Contains("WindowSnapshot.Capture(", StringComparison.Ordinal))
            .Select(Path.GetFileName);
        Assert.Equal(new[] { "DiagnosticsCapture.cs" }, users);
    }

    [Fact]
    public void SandboxResourceCheck_CyclesTheDock()
    {
        var probe = DockAppAuditTests.App("Services", "LeakProbe.cs");
        Assert.Contains("await DockRound(closed);", probe);
        Assert.Contains("host.Settings.DockEnabled = false;", probe);
        Assert.Contains("dock.Popups.DemoOpen(slot.Key, preview: true);", probe);
        Assert.Contains("Views.LaunchpadWindow.Toggle();", probe);
        Assert.Contains("dwm={Win32.DwmThumbnail.LiveCount}, genie={Views.GenieOverlayWindow.LiveCount}, thumbnails={MinimizedThumbnails.Count}, ", probe);
        Assert.Contains("exitList={ExitResources.Shared.Count}", probe);
        Assert.Contains("DockDemoSteps.SampleTopBar(true);", probe);
        Assert.Contains("DockDemoSteps.SampleWeather(true);", probe);
        Assert.Contains("topBars={AppHost.Current.TopBar?.Bars.Count ?? 0}, weatherClient={AppHost.Current.Weather?.HasClient == true}", probe);
        // 1.2 add-on: the fan, the minimised-window tiles and the genie take part in every round.
        Assert.Contains("foreach (var style in new[] { DockStackStyle.Fan, DockStackStyle.Grid })", probe);
        Assert.Contains("DockDemoSteps.ShowSampleMinimized();", probe);
        Assert.Contains("DockDemoSteps.PlayGenieOnOwnWindow(restore: false);", probe);
        Assert.Contains("DockDemoSteps.PlayGenieOnOwnWindow(restore: true);", probe);
        Assert.Contains("MinimizedThumbnails.Clear();", probe);
    }
}
