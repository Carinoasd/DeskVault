using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace DeskVault.Core.Tests;

/// <summary>
/// 1.2 dock in the WPF app: colours meet WCAG AA in every style and theme, the wave does no per-frame allocation or
/// effect work, the transparent headroom lets clicks through, and the dock is wired into start-up, quiet mode and exit.
/// </summary>
public class DockAppAuditTests
{
    private static string RepoRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    internal static string AppPath() => Path.Combine(RepoRoot(), "src", "DeskVault.App");

    internal static string App(params string[] parts) =>
        File.ReadAllText(Path.Combine(new[] { RepoRoot(), "src", "DeskVault.App" }.Concat(parts).ToArray())).Replace("\r\n", "\n");

    internal static string MethodBody(string text, string signature)
    {
        var start = text.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature + " is missing");
        var end = text.IndexOf("\n    }\n", start, StringComparison.Ordinal);
        return text[start..end];
    }

    internal static Dictionary<string, (string Light, string Dark)> Palette()
    {
        var theme = App("Services", "DockTheme.cs");
        return Regex.Matches(theme, @"P\(""([\w.]+)"", ""(#[0-9A-F]{6}(?:[0-9A-F]{2})?)"", ""(#[0-9A-F]{6}(?:[0-9A-F]{2})?)""\)")
            .ToDictionary(m => m.Groups[1].Value, m => (m.Groups[2].Value, m.Groups[3].Value));
    }

    private static (double A, double R, double G, double B) Parse(string hex)
    {
        var argb = hex.Length == 9 ? hex[1..] : "FF" + hex[1..];
        double Byte(int i) => Convert.ToInt32(argb.Substring(i * 2, 2), 16) / 255.0;
        return (Byte(0), Byte(1), Byte(2), Byte(3));
    }

    private static double Luminance((double R, double G, double B) c)
    {
        static double Channel(double v) => v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    private static (double R, double G, double B) Over(string hex, double backdrop)
    {
        var c = Parse(hex);
        return (c.R * c.A + backdrop * (1 - c.A), c.G * c.A + backdrop * (1 - c.A), c.B * c.A + backdrop * (1 - c.A));
    }

    /// <summary>Worst contrast of opaque text on a (possibly translucent) surface over a black and a white desktop.</summary>
    internal static double WorstContrast(string text, string surface)
    {
        Assert.Equal(1.0, Parse(text).A);
        var worst = double.MaxValue;
        foreach (var backdrop in new[] { 0.0, 1.0 })
        {
            var (l1, l2) = (Luminance(Over(text, 0)), Luminance(Over(surface, backdrop)));
            worst = Math.Min(worst, (Math.Max(l1, l2) + 0.05) / (Math.Min(l1, l2) + 0.05));
        }
        return worst;
    }

    [Fact]
    public void DockColours_MeetWcagAA_InBothThemes()
    {
        var p = Palette();
        var failures = new List<string>();
        void Pair(string text, string surface)
        {
            Assert.True(p.ContainsKey(text) && p.ContainsKey(surface), $"{text} / {surface} missing from the dock palette");
            foreach (var (t, s, theme) in new[] { (p[text].Light, p[surface].Light, "light"), (p[text].Dark, p[surface].Dark, "dark") })
            {
                var ratio = WorstContrast(t, s);
                if (ratio < 4.5) failures.Add($"{theme} {text} on {surface}: {ratio:0.00}:1");
            }
        }
        Pair("Dock.Label.Text", "Dock.Label.Background");
        Pair("Dock.Badge.Text", "Dock.Badge.Background");
        Pair("Dock.Calendar.StripText", "Dock.Calendar.Strip");
        Pair("Dock.Calendar.Day", "Dock.Calendar.Tile");
        foreach (var tile in new[] { "Dock.Tile.Launchpad", "Dock.Tile.Search", "Dock.Tile.Stack" }) Pair("Dock.Tile.Glyph", tile);
        foreach (var surface in new[] { "Launchpad.Scrim", "Launchpad.Search", "Launchpad.Pill" })
        {
            Pair("Launchpad.Text", surface);
            Pair("Launchpad.SubText", surface);
        }
        Pair("Launchpad.PillSelectedText", "Launchpad.PillSelected");
        foreach (var surface in new[] { "Preview.Background", "Preview.Card", "Preview.CardHover" })
        {
            Pair("Preview.Text", surface);
            Pair("Preview.Close", surface);
        }
        // 1.2 add-on: fan stack capsules and the round button on top.
        Pair("Fan.Label.Text", "Fan.Label.Background");
        Pair("Fan.Label.SelectedText", "Fan.Label.Selected");
        Pair("Fan.Button.Glyph", "Fan.Button.Background");
        Assert.True(failures.Count == 0, string.Join("\n", failures));
        // The preview window is not layered: its colours must be opaque.
        foreach (var key in p.Keys.Where(k => k.StartsWith("Preview.", StringComparison.Ordinal)))
            Assert.True(Parse(p[key].Light).A == 1 && Parse(p[key].Dark).A == 1, key + " must be opaque");
    }

    [Fact]
    public void DockWindow_IsTransparentAboveTheCapsule_AndLetsClicksThrough()
    {
        var w = App("Views", "DockWindow.cs");
        Assert.Contains("AllowsTransparency = true;", w);
        Assert.Contains("Background = Brushes.Transparent;", w);
        Assert.Contains("ShowActivated = false;", w);
        Assert.Contains("DesktopLayerHelper.ApplyToolWindowStyle(_hwnd, noActivate: true);", w);
        Assert.Contains("DockHitTestHelper.HandleNcHitTest(msg, lParam, IsSolidAt, ref handled)", w);
        Assert.Contains("HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);", w);
        var geometry = File.ReadAllText(Path.Combine(RepoRoot(), "src", "DeskVault.Core", "Dock", "DockGeometry.cs"));
        Assert.Contains("public const double Headroom = 135;", geometry);
        Assert.Contains("public const double EdgeMargin = 8;", geometry);
        Assert.Contains("CornerRadius = new CornerRadius(18)", w);
    }

    [Fact]
    public void TheWave_RunsOnlyWhileMoving_AndAllocatesNothingPerFrame()
    {
        var w = App("Views", "DockWindow.cs");
        Assert.Contains("CompositionTarget.Rendering += OnRendering;", w);
        Assert.Contains("CompositionTarget.Rendering -= OnRendering;", w);
        Assert.Contains("if (!moving) StopRendering();", w);
        Assert.Contains("StopRendering();", MethodBody(w, "protected override void OnClosed(EventArgs e)"));
        foreach (var body in new[] { MethodBody(w, "private void OnRendering("), MethodBody(w, "private void Render()") })
        {
            Assert.DoesNotMatch(@"\bnew\b", body);
            Assert.DoesNotMatch(@"\.Select\(|\.Where\(|\.ToList\(|\.ToArray\(|=>\s", body);
            Assert.DoesNotMatch(@"GetCursorPos|GetWindowRect|DesktopLayerHelper|WindowEnumerator", body);
        }
        // No live blur or shadow effect anywhere in the dock.
        foreach (var file in new[] { App("Views", "DockWindow.cs"), App("Views", "DockIcons.cs"), App("Views", "DockEdgeTrigger.cs") })
            Assert.DoesNotMatch(@"DropShadowEffect|BlurEffect|\.Effect\s*=", file);
    }

    [Fact]
    public void DockService_IsWiredIntoStartQuietAndExit()
    {
        var host = App("Services", "AppHost.cs");
        Assert.Contains("Dock = new DockService();", host);
        Assert.Contains("Dock.Start();", host);
        Assert.Contains("Dock?.Dispose();", MethodBody(host, "public void Dispose()"));
        var svc = App("Services", "DockService.cs");
        Assert.Contains("new WindowLifecycleWatcher(", svc);
        Assert.Contains("_watcher?.Dispose();", MethodBody(svc, "private void Stop()"));
        Assert.Contains("_window.Close();", MethodBody(svc, "private void Stop()"));
        Assert.Contains("AppHost.Current.Quiet!.Changed += OnQuietChanged;", svc);
        Assert.Contains("if (quiet) _window.HideNow();", svc);
        Assert.Contains("t.Arm(!quiet &&", svc);
        // Off until turned on, and never before the welcome wizard is done.
        Assert.Contains("if (!s.DockEnabled || !s.OnboardingCompleted)", svc);
        // Windows are closed politely; screenshots never list the real open windows.
        Assert.Contains("DockHitTestHelper.GentleClose(w.Handle)", svc);
        var demo = App("Services", "DockDemoSteps.cs");
        Assert.Contains("if (!DataPaths.IsSandboxed) return;", demo);
        Assert.Contains("DockService.DemoWindows = ", demo);
        // Files dropped on the dock's Recycle Bin go through the guarded, undoable path.
        Assert.Contains("ShelfCommands.RecycleDropped(files, Array.Empty<long>());", svc);
        // The edge strip spans only the dock, needs a 120 ms rest and has no global mouse hook.
        var edge = App("Views", "DockEdgeTrigger.cs");
        Assert.Contains("TimeSpan.FromMilliseconds(120)", edge);
        Assert.DoesNotContain("SetWindowsHookEx", edge);
    }
}
