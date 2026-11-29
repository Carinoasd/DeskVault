using System.Runtime.CompilerServices;
using DeskVault.Core.Dock;

namespace DeskVault.Core.Tests;

/// <summary>
/// 1.2 fixes from the PR review (what a real mouse and a real start-up would hit), each kept fixed.
/// </summary>
public class DockFieldFixTests
{
    private static string RepoRoot([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    /// <summary>
    /// The hover band above the capsule is solid while visible (alpha 1, and IsSolidAt counts it): it must start
    /// collapsed and go back to collapsed at rest, or clicks above a freshly started dock never reach the window below.
    /// </summary>
    [Fact]
    public void HoverBand_StartsCollapsed_AndIsCollapsedAtRest()
    {
        var w = DockAppAuditTests.App("Views", "DockWindow.cs");
        Assert.Contains("private readonly Rectangle _hoverBand = new() { IsHitTestVisible = true, Visibility = Visibility.Collapsed };", w);
        Assert.Contains("if (!IsPointerInside) _hoverBand.Visibility = Visibility.Collapsed;", DockAppAuditTests.MethodBody(w, "private void ResetToRest()"));
        // Only a visible band counts as solid; the capsule always does.
        Assert.Contains("return _hoverBand.Visibility == Visibility.Visible && Contains(_hoverBand, px, py);", DockAppAuditTests.MethodBody(w, "private bool IsSolidAt(int x, int y)"));
        // Entering shows it, leaving hides it.
        var pointer = DockAppAuditTests.MethodBody(w, "private void SetPointer(");
        Assert.Contains("_hoverBand.Visibility = inside ? Visibility.Visible : Visibility.Collapsed;", pointer);
    }

    /// <summary>The rocket is part of the very first icons: the launchpad is wired before the dock starts, with no late flag.</summary>
    [Fact]
    public void LaunchpadTile_IsThereFromTheFirstIcons()
    {
        var host = DockAppAuditTests.App("Services", "AppHost.cs");
        var start = DockAppAuditTests.MethodBody(host, "public void StartServices()");
        var wired = start.IndexOf("Dock.LaunchpadRequested += (_, _) => Views.LaunchpadWindow.Toggle();", StringComparison.Ordinal);
        var started = start.IndexOf("Dock.Start();", StringComparison.Ordinal);
        Assert.True(wired >= 0 && started >= 0 && wired < started, "The launchpad must be wired before the dock builds its first icons.");
        var service = DockAppAuditTests.App("Services", "DockService.cs");
        Assert.DoesNotContain("LaunchpadAvailable", service);
        Assert.DoesNotContain("LaunchpadAvailable", host);
        Assert.Contains("if (s.DockShowLaunchpad)", DockAppAuditTests.MethodBody(service, "private List<DockSlotData> BuildSlots()"));
    }

    /// <summary>
    /// The preview and the stack pop-up are reused (hidden and shown) and placed with SetWindowPos, which leaves WPF's
    /// SizeToContent at Manual: every show (and every closed card) measures the content again and sizes the window
    /// from it, so more cards or entries than last time are never cut off.
    /// </summary>
    [Fact]
    public void ReusedPopups_AreMeasuredAfresh_OnEveryShow()
    {
        foreach (var (file, content) in new[] { ("DockPreviewWindow.cs", "_frame"), ("DockStackPopup.cs", "_card") })
        {
            var text = DockAppAuditTests.App("Views", file);
            var relayout = DockAppAuditTests.MethodBody(text, "private void Relayout()");
            Assert.Contains("SizeToContent = SizeToContent.WidthAndHeight;", relayout);
            Assert.Contains(content + ".Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));", relayout);
            Assert.Contains(content + ".DesiredSize", relayout);
            Assert.Contains("Relayout();", DockAppAuditTests.MethodBody(text, "public void ShowFor("));
            // The size comes from the measured content, never from the (possibly stale) window size.
            var position = DockAppAuditTests.MethodBody(text, "private void Position(Size content");
            Assert.DoesNotContain("ActualWidth", position);
            Assert.DoesNotContain("ActualHeight", position);
            Assert.Contains("Math.Ceiling(content.Width * dpi)", position);
            // After a move to a monitor with another scale it is measured and placed again.
            var dpi = DockAppAuditTests.MethodBody(text, "protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)");
            Assert.Contains("Dispatcher.BeginInvoke(Relayout", dpi);
        }

        var preview = DockAppAuditTests.App("Views", "DockPreviewWindow.cs");
        // A closed card: the narrower row is centred over the icon again and the thumbnails follow their cards.
        var remove = DockAppAuditTests.MethodBody(preview, "private void RemoveCard(Card card)");
        Assert.Contains("ApplyCardGaps();", remove);
        Assert.Contains("Relayout();", remove);
        Assert.Contains("foreach (var c in _list) c.UpdateThumbnail(CurrentDpi());", DockAppAuditTests.MethodBody(preview, "private void Relayout()"));
        Assert.Contains("VisualTreeHelper.GetDpi(this).DpiScaleX", preview);
        // A gap only between cards: none after the last one.
        Assert.Contains("i < _list.Count - 1 ? DockPreviewLayout.Gap : 0", DockAppAuditTests.MethodBody(preview, "private void ApplyCardGaps()"));
        Assert.DoesNotContain("private double _dpi", preview);
    }

    /// <summary>The row the measured cards make: padding on both ends and a gap between cards only.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    public void PreviewRow_HasGapsBetweenCardsOnly(int cards)
    {
        const double width = 200;
        Assert.Equal(2 * DockPreviewLayout.Padding + cards * width + (cards - 1) * DockPreviewLayout.Gap, DockPreviewLayout.RowWidth(cards, width));
    }

    /// <summary>A restored backup shows its pins and stacks in an open dock right away.</summary>
    [Fact]
    public void Restore_ReloadsTheOpenDock()
    {
        var host = DockAppAuditTests.App("Services", "AppHost.cs");
        Assert.Contains("Dock?.ReloadAfterRestore();", DockAppAuditTests.MethodBody(host, "public void ReloadAfterRestore(AppSettings previous)"));
        var reload = DockAppAuditTests.MethodBody(DockAppAuditTests.App("Services", "DockService.cs"), "public void ReloadAfterRestore()");
        Assert.Contains("_shortcutTargets.Clear();", reload);
        Assert.True(reload.IndexOf("ReloadData();", StringComparison.Ordinal) < reload.IndexOf("Refresh();", StringComparison.Ordinal));
        // The repository also tells every listener after a restore (DockStorageTests.DockItems_TravelWithABackup).
        var repo = File.ReadAllText(Path.Combine(RepoRoot(), "src", "DeskVault.Core", "Storage", "SqliteRepository.cs"));
        Assert.Contains("DockChanged?.Invoke(this, EventArgs.Empty);", DockAppAuditTests.MethodBody(repo.Replace("\r\n", "\n"), "public void RestoreFrom(string sourceFile)"));
    }

    /// <summary>The 1.2 development spec (local paths, internal prompts) is not part of the public repository.</summary>
    [Fact]
    public void RepositoryRoot_HoldsNoDevelopmentSpec()
    {
        var root = RepoRoot();
        Assert.False(File.Exists(Path.Combine(root, "SPEC_V1_2_DOCK.md")));
        Assert.DoesNotContain(Directory.EnumerateFiles(root, "*.md"), f => File.ReadAllText(f).Contains("SPEC_V1_2_DOCK", StringComparison.Ordinal));
    }
}
