namespace DeskVault.Core.Tests;

/// <summary>
/// 1.2 add-on, phase 7 in the WPF app: small dialogs size to their content without WPF-UI's minimum height, and
/// every recycle-bin icon follows the bin. (The red danger buttons are audited in <see cref="SourceAuditTests"/>.)
/// </summary>
public class AddonAuditTests
{
    private static string App(params string[] parts) => DockAppAuditTests.App(parts);

    /// <summary>
    /// FluentWindow sets a minimum height of its own, which stops SizeToContent="Height" from shrinking a small dialog
    /// (the recycle-bin confirmation had a large empty band under its buttons). Every dialog that sizes to its content
    /// clears it.
    /// </summary>
    [Fact]
    public void ContentSizedFluentDialogs_ClearTheMinimumHeight_AndKeepATidyBottomMargin()
    {
        var views = Path.Combine(DockAppAuditTests.AppPath(), "Views");
        var sized = 0;
        foreach (var file in Directory.EnumerateFiles(views, "*.xaml", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            var open = text.IndexOf("<ui:FluentWindow", StringComparison.Ordinal);
            if (open < 0) continue;
            var root = text[open..text.IndexOf('>', open)];
            if (!root.Contains("SizeToContent=\"Height\"", StringComparison.Ordinal)) continue;
            sized++;
            Assert.True(root.Contains("MinHeight=\"0\"", StringComparison.Ordinal), Path.GetFileName(file) + " sizes to its content but keeps FluentWindow's minimum height");
        }
        Assert.True(sized >= 3, "InputDialog, CountdownEditDialog and UpdateDialog size to their content");
        // About 20 DIP under the buttons, like the sides.
        Assert.Contains("<StackPanel Margin=\"24,4,24,20\">", App("Views", "InputDialog.xaml"));
    }

    /// <summary>
    /// Emptying the bin or recycling from a shelf or the dock refreshes every recycle-bin icon (shelf tiles and the
    /// dock), and the dock bin's "empty" command is greyed out while the bin is already empty.
    /// </summary>
    [Fact]
    public void EveryRecycleBinIcon_FollowsTheBin()
    {
        var shelf = App("Services", "ShelfCommands.cs");
        var changed = DockAppAuditTests.MethodBody(shelf, "public static void RecycleBinChanged()");
        Assert.Contains("AppHost.Current.Shelves?.RefreshRecycleBinState();", changed);
        Assert.Contains("AppHost.Current.Dock?.RefreshRecycleBin();", changed);
        foreach (var method in new[]
                 {
                     "public static void RecycleDropped(", "public static void EmptyRecycleBin(", "public static void RecycleEntries(",
                 })
            Assert.Contains("RecycleBinChanged();", DockAppAuditTests.MethodBody(shelf, method));

        var dock = App("Services", "DockService.cs");
        Assert.Contains("m.Item(\"S.Virtual.EmptyRecycleBin\", \"\\uE74D\", () => ShelfCommands.EmptyRecycleBin(null), IconService.RecycleBinFull);", dock);
        Assert.Contains("public void RefreshRecycleBin()", dock);
    }

    /// <summary>
    /// Phase 8: a stack opens as a fan (Auto up to 8 entries, Fan always, bottom dock only) or as the grid; the fan
    /// unfolds in 200 ms and folds back in 120 ms, keeps the keyboard and quick preview of the grid, is transparent
    /// between its entries, and is closed with the other pop-ups.
    /// </summary>
    [Fact]
    public void Stacks_OpenAsAFanOrAGrid_AndTheFanIsReleasedLikeTheOtherPopups()
    {
        var c = App("Services", "DockPopups.cs");
        var show = DockAppAuditTests.MethodBody(c, "private void ShowStack(");
        Assert.Contains("var entries = DockStackPopup.EntriesOf(item);", show);
        Assert.Contains("entries.Count > 0 && DockFanLayout.UseFan(settings.DockStackStyle, entries.Count, settings.DockEdge)", show);
        Assert.Contains("if (_fan.TryShowFor(slot, entries, rect, monitor, settings.DockEdge))", show);
        // The grid gets the entries already read: the folder is read once per click.
        Assert.Contains("_stack.ShowFor(slot, rect, monitor, settings.DockEdge, entries);", show);
        // A second click on the open stack folds it away.
        Assert.Contains("if (_fan?.IsOpen == true && _fan.SlotKey == slot.Key)", show);
        Assert.Contains("_fan.Dismissed += (_, _) => _dock.EngagementEnded();", show);
        var closeAll = DockAppAuditTests.MethodBody(c, "public void CloseAll()");
        Assert.Contains("_fan?.Close();", closeAll);
        Assert.Contains("_fan = null;", closeAll);
        Assert.Contains("_fan?.Dismiss();", DockAppAuditTests.MethodBody(c, "internal void DemoDismissStack()"));
        // No live preview pops up over an open fan.
        Assert.Contains("_stack?.IsOpen == true || _fan?.IsOpen == true) return;", DockAppAuditTests.MethodBody(c, "private void ShowPreview("));

        var fan = App("Views", "DockFanPopup.cs");
        Assert.Contains("AllowsTransparency = true;", fan);
        Assert.Contains("Background = Brushes.Transparent;", fan);
        Assert.Contains("TimeSpan.FromMilliseconds(200)", fan);
        Assert.Contains("TimeSpan.FromMilliseconds(120)", fan);
        Assert.Contains("EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }", DockAppAuditTests.MethodBody(fan, "private void Unfold()"));
        Assert.Contains("entry.Root.BeginAnimation(OpacityProperty, To(1));", DockAppAuditTests.MethodBody(fan, "private void Unfold()"));
        Assert.Contains("fade.Completed += (_, _) => Finish(generation);", DockAppAuditTests.MethodBody(fan, "public void Dismiss()"));
        Assert.Contains("entries.Take(DockFanLayout.MaxItems)", fan);
        Assert.Contains("if (!layout.Fits) return false;", fan);
        Assert.Contains("edge != DockEdge.Bottom", fan);
        foreach (var key in new[] { "case Key.Escape:", "case Key.Enter:", "case Key.Space when _selected >= 0 && _selected < _paths.Count:", "case Key.Up:", "case Key.Down:" })
            Assert.Contains(key, fan);
        Assert.Contains("QuickPreviewWindow.ShowFor(_paths, _selected,", fan);
        Assert.Contains("if (!QuickPreviewWindow.IsOpen) Dismiss();", fan);
        Assert.Contains("DockService.OpenStackFolder(slot);", fan);
        Assert.Contains("\"S.Dock.OpenFolder\" : \"S.Dock.OpenShelf\"", fan);
        Assert.Contains("Text = \"\\uE8A7\",", fan);
        // Released: the theme subscription, the running animations and the entries (their icons).
        var closed = DockAppAuditTests.MethodBody(fan, "protected override void OnClosed(EventArgs e)");
        foreach (var expected in new[] { "ThemeService.ThemeChanged -= OnThemeChanged;", "StopAnimations();", "_canvas.Children.Clear();" })
            Assert.Contains(expected, closed);
        var finish = DockAppAuditTests.MethodBody(fan, "private void Finish(int generation)");
        Assert.Contains("if (generation != _generation) return;", finish);
        Assert.Contains("_canvas.Children.Clear();", finish);
        Assert.Contains("Dismissed?.Invoke(this, EventArgs.Empty);", finish);
        // Smooth: transforms and opacity only, no live shadow or blur.
        Assert.DoesNotMatch(@"DropShadowEffect|BlurEffect|\.Effect\s*=", fan);
    }
}
