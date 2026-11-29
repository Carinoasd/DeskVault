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

    private static string Win32(string file) =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(DockAppAuditTests.AppPath())!, "DeskVault.Win32", file)).Replace("\r\n", "\n");

    private static readonly System.Text.RegularExpressions.Regex DiskOrClipboard = new(
        @"System\.IO|\bFile\.|FileStream|\bStream\b|\.Save\(|Encoder|Clipboard|Directory\.|Path\.|WriteAllBytes|Isolated");

    /// <summary>
    /// Phase 9: the genie's picture of a window lives in memory only. The capture reads the one window being
    /// minimised (PrintWindow into its own DIB, never the screen), releases every GDI object, and writes nothing
    /// anywhere; the sandbox-only WindowSnapshot keeps its own-process lock; the pictures, cards and thumbnails are
    /// built in memory, and the thumbnails go when their window is restored or closed, the dock stops, or DeskVault exits.
    /// </summary>
    [Fact]
    public void GeniePictures_NeverTouchTheDisk_AndAreReleased()
    {
        var capture = Win32("GenieFrameCapture.cs");
        Assert.DoesNotMatch(DiskOrClipboard, capture);
        Assert.DoesNotMatch(@"GetDesktopWindow|CopyFromScreen|\bBitBlt\(|GetWindowDC", capture);
        Assert.Contains("PrintWindow(hwnd, fullDc, PW_RENDERFULLCONTENT)", capture);
        Assert.Contains("IsHungAppWindow(hwnd)", capture);
        Assert.Contains("if (GenieFrameCheck.IsNearlyBlack(pixels)) return null;", capture);
        var release = capture[capture.IndexOf("finally", StringComparison.Ordinal)..];
        foreach (var expected in new[] { "NativeMethods.DeleteObject(full);", "NativeMethods.DeleteObject(small);", "DeleteDC(fullDc);", "DeleteDC(smallDc);", "ReleaseDC(IntPtr.Zero, screen);" })
            Assert.Contains(expected, release);
        Assert.Contains("work.WaitAsync(timeout)", capture);
        // The diagnostics snapshot is untouched: DeskVault's own windows only.
        Assert.Contains("if (processId != (uint)Environment.ProcessId) return null;", Win32("WindowSnapshot.cs"));

        var effects = App("Services", "GenieEffects.cs");
        Assert.DoesNotMatch(DiskOrClipboard, effects);
        Assert.Contains("ExitResources.Shared.Register(\"Dock minimised-window thumbnails\", ReleaseOnExit);", effects);
        Assert.Contains("public const int ThumbnailSize = 400;", effects);
        Assert.Contains("new WriteableBitmap(source)", effects);
        var service = App("Services", "DockService.cs");
        Assert.Contains("MinimizedThumbnails.Prune(minimized.Select(w => w.Handle));", DockAppAuditTests.MethodBody(service, "private List<DockSlotData> BuildSlots()"));
        Assert.Contains("MinimizedThumbnails.Clear();", DockAppAuditTests.MethodBody(service, "private void Stop()"));
        Assert.Contains("MinimizedThumbnails.Remove(hwnd);", DockAppAuditTests.MethodBody(service, "private void RestoreMinimized(DockSlotData slot)"));
        Assert.DoesNotMatch(DiskOrClipboard, App("Views", "GenieOverlayWindow.cs"));
    }

    /// <summary>
    /// The genie overlay: never activated, clicks go through, only as large as the path of the picture, frame loop
    /// only while animating (vertex positions and opacity, nothing allocated but value types), everything released and
    /// closed at the end, after a safety timeout, or by the exit list.
    /// </summary>
    [Fact]
    public void GenieOverlay_IsClickThrough_AndGoneWhenTheAnimationEnds()
    {
        var w = App("Views", "GenieOverlayWindow.cs");
        foreach (var expected in new[]
                 {
                     "AllowsTransparency = true;", "ShowActivated = false;", "Topmost = true;", "ShowInTaskbar = false;",
                     "DesktopLayerHelper.ApplyClickThroughStyle(_hwnd);", "TimeSpan.FromMilliseconds(280)", "TimeSpan.FromMilliseconds(240)",
                     "new OrthographicCamera(", "_model.BackMaterial = material;", "CompositionTarget.Rendering += OnRendering;",
                     "ExitResources.Shared.Register(\"Genie animation overlay\"",
                 })
            Assert.Contains(expected, w);
        var layer = Win32("DesktopLayerHelper.cs");
        Assert.Contains("ex |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_LAYERED;", DockAppAuditTests.MethodBody(layer, "public static void ApplyClickThroughStyle(IntPtr hwnd)"));
        var draw = DockAppAuditTests.MethodBody(w, "private void Draw(double t)");
        Assert.DoesNotMatch(@"new (?!Point3D\()|\.Select\(|\.ToList\(|\.ToArray\(|=>", draw);
        Assert.Contains("_mesh.Positions = next;", draw);
        Assert.Contains("CompositionTarget.Rendering -= OnRendering;", DockAppAuditTests.MethodBody(w, "private void StopRendering()"));
        var closed = DockAppAuditTests.MethodBody(w, "protected override void OnClosed(EventArgs e)");
        foreach (var expected in new[] { "StopRendering();", "_mesh.Positions = null;", "_model.Material = null;", "_viewport.Children.Clear();", "_exitToken?.Dispose();", "Interlocked.Decrement(ref _live);" })
            Assert.Contains(expected, closed);
        Assert.Contains("Close();", DockAppAuditTests.MethodBody(w, "private void Finish()"));
        Assert.Contains("_safety.Tick += (_, _) => Finish();", w);
    }

    /// <summary>
    /// Clicking the foreground program's icon minimises it with the chosen effect (Genie / Scale / None); a minimised
    /// window's tile restores it with the reverse animation and then activates it; its menu restores or asks it to close.
    /// </summary>
    [Fact]
    public void MinimiseAndRestore_FromTheDock()
    {
        var service = App("Services", "DockService.cs");
        Assert.Contains("MinimizeWithEffect(slot, entry.Windows[0].Handle);", service);
        var minimise = DockAppAuditTests.MethodBody(service, "private async void MinimizeWithEffect(DockSlotData slot, IntPtr hwnd)");
        Assert.Contains("s.DockMinimizeEffect == DockMinimizeEffect.None", minimise);
        Assert.Contains("GenieFrameCapture.CaptureAsync(hwnd, GenieEffects.AnimationSize, CaptureTimeout)", minimise);
        Assert.Contains("GenieEffects.GlassCard(", minimise);
        // The picture covers the window first, then the window is minimised underneath it.
        Assert.True(minimise.IndexOf("GenieOverlayWindow.Play(", StringComparison.Ordinal) < minimise.LastIndexOf("DockHitTestHelper.Minimize(hwnd);", StringComparison.Ordinal));
        var restore = DockAppAuditTests.MethodBody(service, "private void RestoreMinimized(DockSlotData slot)");
        Assert.Contains("restore: true, s.DockMinimizeEffect, () => DockHitTestHelper.Activate(hwnd));", restore);
        Assert.Contains("DockHitTestHelper.RestoredBounds(hwnd)", restore);
        Assert.Contains("case DockSlotKind.MinimizedWindow:\n                RestoreMinimized(slot);", service);
        var menu = DockAppAuditTests.MethodBody(service, "private void BuildMenu(MenuBuilder m, DockSlotData slot)");
        Assert.Contains("m.Item(\"S.Dock.RestoreWindow\"", menu);
        Assert.Contains("DockHitTestHelper.GentleClose(slot.WindowHandle)", menu);
        var slots = DockAppAuditTests.MethodBody(service, "private List<DockSlotData> BuildSlots()");
        Assert.Contains("if (s.DockShowMinimized)", slots);
        Assert.Contains("Kind = DockSlotKind.MinimizedWindow", slots);
        // Between the stacks and the Recycle Bin.
        Assert.True(slots.IndexOf("Kind = DockSlotKind.Stack", StringComparison.Ordinal) < slots.IndexOf("Kind = DockSlotKind.MinimizedWindow", StringComparison.Ordinal));
        Assert.True(slots.IndexOf("Kind = DockSlotKind.MinimizedWindow", StringComparison.Ordinal) < slots.IndexOf("Kind = DockSlotKind.RecycleBin", StringComparison.Ordinal));
        var window = App("Views", "DockWindow.cs");
        Assert.Contains("if (data.Kind == DockSlotKind.MinimizedWindow) return CreateMinimizedTile(owner, data);", window);
        Assert.Contains("Width = 18,", DockAppAuditTests.MethodBody(window, "        private FrameworkElement CreateMinimizedTile(DockWindow owner, DockSlotData data)"));
    }
}
