using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DeskVault.Core.Dock;
using DeskVault.Core.Models;

namespace DeskVault.Core.Tests;

/// <summary>
/// 1.2 Win32 layer for the dock: live DWM thumbnails and the window lifecycle hooks are released on every exit path,
/// nothing touches the Windows taskbar or injects into Explorer, windows are closed politely, and the dock's empty
/// headroom lets clicks through.
/// </summary>
public class DockWin32AuditTests
{
    private static string RepoRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static string Win32(string file) => File.ReadAllText(Path.Combine(RepoRoot(), "src", "DeskVault.Win32", file)).Replace("\r\n", "\n");

    private static IEnumerable<string> Shipping() =>
        Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)
                        && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar));

    [Fact]
    public void DwmThumbnails_AreRegisteredWithTheExitList_AndUnregistered()
    {
        var dwm = Win32("DwmThumbnailHelper.cs");
        Assert.Contains("ExitResources.Shared.Register(\"DwmRegisterThumbnail\", Release)", dwm);
        Assert.Contains("DwmUnregisterThumbnail(h);", dwm);
        Assert.Contains("Interlocked.Exchange(ref _handle, IntPtr.Zero)", dwm);
        // Every DwmRegisterThumbnail call in the product goes through this wrapper.
        foreach (var file in Shipping().Where(f => !f.EndsWith("DwmThumbnailHelper.cs")))
            Assert.DoesNotContain("DwmRegisterThumbnail(", File.ReadAllText(file));
    }

    [Fact]
    public void WindowLifecycleWatcher_IsOutOfContext_Debounced_AndReleasedOnExit()
    {
        var w = Win32("WindowLifecycleWatcher.cs");
        Assert.Equal(4, Regex.Matches(w, @"_hooks\[\d\] = SetWinEventHook\(EVENT_[A-Z_]+, EVENT_[A-Z_]+, IntPtr\.Zero, _proc, 0, 0, WINEVENT_OUTOFCONTEXT \| WINEVENT_SKIPOWNPROCESS\);").Count);
        Assert.Contains("ExitResources.Shared.Register(\"SetWinEventHook (dock window lifecycle)\", Unhook)", w);
        Assert.Contains("UnhookWinEvent(h)", w);
        Assert.Contains("_debouncer.Trigger()", w);
        Assert.Contains("idObject != OBJID_WINDOW", w);
        // No system-wide high-frequency events: LOCATIONCHANGE also fires for every mouse movement (the cursor object).
        Assert.DoesNotContain("SetWinEventHook(EVENT_OBJECT_LOCATIONCHANGE", w);
        Assert.DoesNotContain("EVENT_OBJECT_NAMECHANGE", w);
        Assert.Contains("SetWinEventHook(EVENT_SYSTEM_MOVESIZEEND, EVENT_SYSTEM_MOVESIZEEND,", w);
        Assert.Contains("if (!_tracked.Contains(hwnd)) return;", w);
    }

    [Fact]
    public void Dock_NeverTouchesTheTaskbar_NorKillsAProcess()
    {
        var forbidden = new Regex(@"SHAppBarMessage|ABM_SETSTATE|ABM_SETAUTOHIDEBAR|FindWindow(?:Ex)?\([^)]*Shell_(?:Secondary)?TrayWnd|TerminateProcess|\.Kill\(");
        foreach (var file in Shipping())
        {
            var text = File.ReadAllText(file);
            // The top bar's own reserved strip is the one use of the docked-toolbar API (four messages only, see below).
            if (Path.GetFileName(file) == "TopBarReservation.cs") text = text.Replace("SHAppBarMessage", "");
            Assert.False(forbidden.IsMatch(text), Path.GetFileName(file) + " touches the taskbar or ends a process");
        }
        // Shell_TrayWnd is only ever compared against (to leave the taskbar out of lists), never looked up or changed.
        var mentions = Shipping().Where(f => File.ReadAllText(f).Contains("Shell_TrayWnd")).Select(Path.GetFileName).OrderBy(n => n).ToList();
        Assert.Equal(new[] { "FullScreenDetector.cs", "WindowEnumerator.cs" }, mentions);
    }

    /// <summary>
    /// 1.2 add-on: the top bar reserves its own strip like any docked toolbar (ABM_NEW, ABM_QUERYPOS, ABM_SETPOS,
    /// ABM_REMOVE on its own window) and nothing more: it never looks up, hides or changes the taskbar, never sets the
    /// taskbar's state or auto-hide, and gives the space back on close, when turned off and on every exit path.
    /// </summary>
    [Fact]
    public void TopBar_ReservesOnlyItsOwnStrip_AndGivesItBack()
    {
        var reservation = Win32("TopBarReservation.cs");
        var messages = Regex.Matches(reservation, @"\bABM_[A-Z]+\b").Select(m => m.Value).Distinct().OrderBy(m => m, StringComparer.Ordinal).ToList();
        Assert.Equal(new[] { "ABM_NEW", "ABM_QUERYPOS", "ABM_REMOVE", "ABM_SETPOS" }, messages);
        Assert.DoesNotMatch(@"Shell_(?:Secondary)?TrayWnd|FindWindow|ABM_SETSTATE|ABM_SETAUTOHIDEBAR|ShowWindow|SetWindowPos|SetWindowLong", reservation);
        Assert.Contains("hWnd = _hwnd", reservation);
        Assert.Contains("data.uEdge = ABE_TOP;", reservation);
        Assert.Contains("if (Interlocked.Exchange(ref _registered, 0) != 1) return;", reservation);
        Assert.Contains("SHAppBarMessage(ABM_REMOVE, ref data);", reservation);
        Assert.Equal(new[] { "TopBarReservation.cs" },
            Shipping().Where(f => File.ReadAllText(f).Contains("SHAppBarMessage", StringComparison.Ordinal)).Select(Path.GetFileName).ToArray());

        var window = DockAppAuditTests.App("Views", "TopBarWindow.cs");
        Assert.Contains("if (Reserves && !NoReservation) _reservation = new TopBarReservation(_hwnd);", window);
        Assert.Contains("_reservation?.Dispose();", DockAppAuditTests.MethodBody(window, "protected override void OnClosed(EventArgs e)"));
        Assert.Contains("case TopBarReservation.ABN_FULLSCREENAPP:", window);
        var service = DockAppAuditTests.App("Services", "TopBarService.cs");
        Assert.Contains("foreach (var bar in _bars.ToList()) bar.ReleaseReservation();", DockAppAuditTests.MethodBody(service, "private void ReleaseOnExit()"));
        Assert.Contains("var reserve = TopBarLayout.ReservesSpace(s.TopBarVisibility);", service);
        Assert.True(TopBarLayout.ReservesSpace(TopBarVisibility.AlwaysShow));
        Assert.False(TopBarLayout.ReservesSpace(TopBarVisibility.AutoHide));
        Assert.False(TopBarLayout.ReservesSpace(TopBarVisibility.HideWhenMaximized));
    }

    [Fact]
    public void Windows_AreClosedWithWmClose_AndEmptyHeadroomIsTransparentToClicks()
    {
        var h = Win32("DockHitTestHelper.cs");
        Assert.Contains("PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero)", h);
        Assert.Contains("public const int HTTRANSPARENT = -1;", h);
        Assert.Contains("if (msg != WM_NCHITTEST) return IntPtr.Zero;", h);
        Assert.Contains("return new IntPtr(HTTRANSPARENT);", h);
        // Negative coordinates on monitors left of / above the primary survive (signed 16-bit words).
        Assert.Contains("(short)(v & 0xFFFF), (short)((v >> 16) & 0xFFFF)", h);
        Assert.Contains("ShowWindowAsync(hwnd, SW_MINIMIZE)", h);
    }

    [Fact]
    public void PreviewCards_FitTheSourceAspect_AndTheScreen()
    {
        var box = new PixelRect(10, 20, 200, 100);
        Assert.Equal(new PixelRect(60, 20, 100, 100), DockPreviewLayout.Fit(box, 500, 500));
        Assert.Equal(new PixelRect(10, 45, 200, 50), DockPreviewLayout.Fit(box, 1600, 400));
        Assert.Equal(0, DockPreviewLayout.Fit(box, 0, 400).Width);
        Assert.Equal(0, DockPreviewLayout.Fit(box, double.NaN, 400).Width);

        Assert.Equal(DockPreviewLayout.CardWidth, DockPreviewLayout.CardWidthFor(2, 1920));
        var narrow = DockPreviewLayout.CardWidthFor(8, 1280);
        Assert.True(narrow < DockPreviewLayout.CardWidth && DockPreviewLayout.RowWidth(8, narrow) <= 1280);
        Assert.Equal(DockPreviewLayout.MinCardWidth, DockPreviewLayout.CardWidthFor(40, 800));
        Assert.Equal(0, DockPreviewLayout.RowWidth(0, 200));

        Assert.Equal(400, DockPreviewLayout.CentredOver(500, 200, 0, 1920));
        Assert.Equal(0, DockPreviewLayout.CentredOver(30, 200, 0, 1920));
        Assert.Equal(1720, DockPreviewLayout.CentredOver(1900, 200, 0, 1920));
    }
}
