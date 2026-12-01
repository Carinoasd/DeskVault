using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DeskVault.Core.Dock;
using DeskVault.Core.Models;

namespace DeskVault.Core.Tests;

/// <summary>
/// 1.2.1 polish: UWP apps in the dock (found read-only, empty frames skipped), the reversed effect when the program icon
/// restores a minimised window, the top bar staying for quiet mode turned on by hand, the winget manifests with an
/// en-US default locale, and the public files.
/// </summary>
public class PolishAuditTests
{
    private static string RepoRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    private static string Win32(string file) => File.ReadAllText(Path.Combine(RepoRoot(), "src", "DeskVault.Win32", file)).Replace("\r\n", "\n");

    [Theory]
    // automatic quiet reason, Windows reports a full-screen program → the bar steps aside
    [InlineData(QuietReason.None, false, false)]
    [InlineData(QuietReason.Manual, false, false)]
    [InlineData(QuietReason.FullScreen, false, true)]
    [InlineData(QuietReason.Presentation, false, true)]
    [InlineData(QuietReason.None, true, true)]
    [InlineData(QuietReason.Manual, true, true)]
    public void TheTopBar_StepsAsideForFullScreen_ButNotForQuietTurnedOnByHand(QuietReason automatic, bool fullScreenApp, bool stepsAside)
    {
        Assert.Equal(stepsAside, TopBarLayout.StepsAsideForQuiet(automatic, fullScreenApp));
        Assert.Equal(!stepsAside, TopBarLayout.IsShown(TopBarVisibility.AlwaysShow, TopBarLayout.StepsAsideForQuiet(automatic, fullScreenApp), false, false));
    }

    /// <summary>
    /// The bar reads what automatic quiet sees even while quiet mode is on by hand, and its moon follows quiet mode
    /// however it was switched (the bar, the tray, Alt+Q, --cmd or the hour running out).
    /// </summary>
    [Fact]
    public void Audit_TheTopBar_ReadsTheAutomaticReason_AndLightsTheMoon()
    {
        var service = DockAppAuditTests.App("Services", "TopBarService.cs");
        var evaluate = DockAppAuditTests.MethodBody(service, "private void Evaluate()");
        Assert.Contains("var quiet = TopBarLayout.StepsAsideForQuiet(AppHost.Current.Quiet?.AutomaticReason ?? QuietReason.None, _fullScreenApp);", evaluate);
        Assert.DoesNotContain("IsQuiet", evaluate);
        Assert.Contains("ApplyContent();", DockAppAuditTests.MethodBody(service, "private void OnQuietChanged(object? sender, EventArgs e)"));
        Assert.Contains("var quietOn = AppHost.Current.Quiet?.IsManual == true;", DockAppAuditTests.MethodBody(service, "private void ApplyContent()"));
        var quiet = DockAppAuditTests.App("Services", "QuietModeService.cs");
        Assert.Contains("var automatic = QuietMode.Decide(now, null, s.QuietOnFullScreen, state, covers);", quiet);
        Assert.Contains("if (reason == Reason && automatic == AutomaticReason) return;", quiet);
    }

    /// <summary>
    /// UWP apps: a visible, uncloaked ApplicationFrameWindow is named after the app found inside it with a read-only
    /// EnumChildWindows (a child window of another process than ApplicationFrameHost); an empty frame is skipped and
    /// nothing is sent to or changed on another program's window. A UWP app cannot be started from its file, so the
    /// dock only brings it forward and workspaces still capture programs that can be started.
    /// </summary>
    [Fact]
    public void Audit_UwpWindows_AreFoundReadOnly_AndEmptyFramesSkipped()
    {
        var e = Win32("WindowEnumerator.cs");
        Assert.DoesNotContain("ApplicationFrameWindow", Regex.Match(e, @"ShellClasses = new\(StringComparer\.Ordinal\)\s*\{([^}]+)\}").Groups[1].Value);
        Assert.Contains("private const string FrameClass = \"ApplicationFrameWindow\";", e);
        var describe = DockAppAuditTests.MethodBody(e, "private static AppWindowInfo? Describe(");
        Assert.True(describe.IndexOf("IsWindowVisible(hwnd)", StringComparison.Ordinal) < describe.IndexOf("HostedApp(", StringComparison.Ordinal));
        Assert.True(describe.IndexOf("DWMWA_CLOAKED", StringComparison.Ordinal) < describe.IndexOf("HostedApp(", StringComparison.Ordinal));
        Assert.Contains("pid = HostedApp(hwnd, pid, minimized, frames);\n            if (pid == 0 || pid == (uint)excludeProcessId) return null;", describe);
        var inside = DockAppAuditTests.MethodBody(e, "private static uint AppInsideFrame(IntPtr frame, uint hostPid)");
        Assert.Contains("EnumChildWindows(frame,", inside);
        Assert.Contains("if (childPid == 0 || childPid == hostPid) return true;", inside);
        Assert.DoesNotMatch(@"SendMessage|PostMessage|SetParent|SetWindowLong|SetWindowText|SetProp\(|AttachThreadInput", e);
        // The one move is still Place(), used for workspaces.
        Assert.Single(Regex.Matches(e, @"SetWindowPos\("));

        Assert.Contains("WindowEnumerator.GetAppWindows(Environment.ProcessId, includeFrameHosted: false)", DockAppAuditTests.App("Views", "WorkspaceCaptureDialog.xaml.cs"));
        Assert.Contains("NameOf(WindowEnumerator.ProgramProcessOf(hwnd))", DockAppAuditTests.App("Services", "TopBarService.cs"));

        var dock = DockAppAuditTests.App("Services", "DockService.cs");
        Assert.Contains("var offline = IsFrameHosted(entry) || (!File.Exists(path) && !Directory.Exists(path));", DockAppAuditTests.MethodBody(dock, "private void BuildMenu(MenuBuilder m, DockSlotData slot)"));
        Assert.Contains("case DockSlotKind.App when target.Entry is { } hosted && IsFrameHosted(hosted):\n                return;", dock);
        Assert.Contains("if (IsFrameHosted(entry))", DockAppAuditTests.MethodBody(dock, "private void LaunchNew(DockSlotData slot, DockEntry entry, bool admin)"));
    }

    /// <summary>A minimised window comes back out of its program's icon with the same reversed effect as from its tile.</summary>
    [Fact]
    public void Audit_TheProgramIcon_RestoresAMinimisedWindowWithTheReversedEffect()
    {
        var dock = DockAppAuditTests.App("Services", "DockService.cs");
        var invoke = DockAppAuditTests.MethodBody(dock, "private void Invoke(DockSlotData slot, MouseButton button)");
        Assert.Contains("if (DockHitTestHelper.IsMinimized(entry.Windows[0].Handle)) RestoreWithEffect(slot, entry.Windows[0].Handle);\n"
                        + "                        else DockHitTestHelper.Activate(entry.Windows[0].Handle);", invoke);
        var restore = DockAppAuditTests.MethodBody(dock, "private void RestoreWithEffect(DockSlotData origin, IntPtr hwnd)");
        Assert.Contains("if (s.DockMinimizeEffect == DockMinimizeEffect.None ||", restore);
        Assert.Contains("var rect = w.ScreenRectOf(origin);", restore);
        Assert.Contains("GenieOverlayWindow.Play(picture, bounds, from, s.DockEdge, restore: true, s.DockMinimizeEffect, () => DockHitTestHelper.Activate(hwnd));", restore);
    }

    [Fact]
    public void WingetManifests_DefaultToEnUs_WithTheSharedFieldsThere()
    {
        var dir = Path.Combine(RepoRoot(), "packaging", "winget", "templates");
        string Read(string name) => File.ReadAllText(Path.Combine(dir, name)).Replace("\r\n", "\n");
        Assert.Contains("\nDefaultLocale: en-US\n", Read("Carinoasd.DeskVault.yaml"));
        var en = Read("Carinoasd.DeskVault.locale.en-US.yaml");
        Assert.StartsWith("# yaml-language-server: $schema=https://aka.ms/winget-manifest.defaultLocale.1.28.0.schema.json", en);
        Assert.Contains("\nManifestType: defaultLocale\n", en);
        foreach (var field in new[] { "PublisherUrl", "PublisherSupportUrl", "Author", "PackageUrl", "License", "LicenseUrl", "Copyright", "CopyrightUrl", "Moniker", "ShortDescription" })
            Assert.Matches(new Regex("^" + field + @": \S", RegexOptions.Multiline), en);
        foreach (var locale in new[] { "zh-TW", "zh-CN" })
        {
            var text = Read($"Carinoasd.DeskVault.locale.{locale}.yaml");
            Assert.StartsWith("# yaml-language-server: $schema=https://aka.ms/winget-manifest.locale.1.28.0.schema.json", text);
            Assert.Contains($"\nPackageLocale: {locale}\n", text);
            Assert.Contains("\nManifestType: locale\n", text);
            Assert.DoesNotMatch(new Regex("^(?:Moniker|PublisherUrl|PackageUrl|LicenseUrl|Copyright):", RegexOptions.Multiline), text);
        }
        Assert.Single(Directory.GetFiles(dir, "*.yaml"), f => File.ReadAllText(f).Contains("ManifestType: defaultLocale"));
        // The schema winget-pkgs recommends, the same in every file.
        foreach (var file in Directory.GetFiles(dir, "*.yaml"))
        {
            var text = File.ReadAllText(file).Replace("\r\n", "\n");
            Assert.Contains(".1.28.0.schema.json\n", text);
            Assert.EndsWith("\nManifestVersion: 1.28.0\n", text);
        }
    }

    [Fact]
    public void ThePublicFiles_LeaveOutInternalDocs_AndUseNeutralWording()
    {
        var root = RepoRoot();
        Assert.False(File.Exists(Path.Combine(root, "DELIVERY_REPORT.md")));
        Assert.False(File.Exists(Path.Combine(root, "SPEC.md")));
        foreach (var file in new[] { "CHANGELOG.md", "README.md", "README.zh-CN.md", "README.en.md" })
            Assert.DoesNotMatch(@"macOS[ -]?(?:式|風|风|style|like)", File.ReadAllText(Path.Combine(root, file)));
    }
}
