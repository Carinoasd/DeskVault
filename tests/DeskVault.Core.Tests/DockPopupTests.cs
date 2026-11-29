using DeskVault.Core.Dock;
using DeskVault.Core.Layout;

namespace DeskVault.Core.Tests;

/// <summary>1.2 live window previews and folder stacks.</summary>
public class DockPopupTests
{
    [Fact]
    public void PreviewWindow_IsNotLayered_SoDwmCanDrawIntoIt()
    {
        var w = DockAppAuditTests.App("Views", "DockPreviewWindow.cs");
        Assert.Contains("AllowsTransparency = false;", w);
        Assert.DoesNotContain("AllowsTransparency = true", w);
        Assert.Contains("WindowStyle = WindowStyle.None;", w);
        Assert.Contains("GlassFrameThickness = new Thickness(0)", w);
        Assert.Contains("WindowChrome.SetWindowChrome(this,", w);
        // Opacity animations need a layered window: none on the preview.
        Assert.DoesNotContain("OpacityProperty", w);
        Assert.Contains("DwmThumbnail.Register(_hwnd, card.Window.Handle)", w);
        // Only the preview registers thumbnails.
        var registering = Directory.EnumerateFiles(AppDirectory(), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !f.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar))
            .Where(f => File.ReadAllText(f).Contains("DwmThumbnail.Register("))
            .Select(Path.GetFileName);
        Assert.Equal(new[] { "DockPreviewWindow.cs" }, registering);
    }

    private static string AppDirectory([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "DeskVault.App"));

    [Fact]
    public void Thumbnails_AreReleasedOnEveryWayOut()
    {
        var w = DockAppAuditTests.App("Views", "DockPreviewWindow.cs");
        Assert.Contains("ReleaseThumbnails();", DockAppAuditTests.MethodBody(w, "public void Dismiss()"));
        Assert.Contains("ReleaseThumbnails();", DockAppAuditTests.MethodBody(w, "protected override void OnClosed(EventArgs e)"));
        Assert.Contains("ReleaseThumbnails();", DockAppAuditTests.MethodBody(w, "public void ShowFor("));
        Assert.Contains("card.Thumbnail?.Dispose();", DockAppAuditTests.MethodBody(w, "private void RemoveCard(Card card)"));
        // The close button asks the window to close (WM_CLOSE), never ends its program.
        Assert.Contains("DockHitTestHelper.GentleClose(Window.Handle);", w);

        var c = DockAppAuditTests.App("Services", "DockPopups.cs");
        Assert.Contains("TimeSpan.FromMilliseconds(260)", c);
        Assert.Contains("TimeSpan.FromMilliseconds(350)", c);
        Assert.Contains("_preview?.ReleaseThumbnails();", DockAppAuditTests.MethodBody(c, "public void CloseAll()"));
        Assert.Contains("dock.Stopped += (_, _) => CloseAll();", c);
        Assert.Contains("dock.ExtraEngagement = () => _preview?.IsVisible == true || _stack?.IsOpen == true || _fan?.IsOpen == true || _weather?.IsOpen == true;", c);
        Assert.Contains("Popups.Dispose();", DockAppAuditTests.App("Services", "DockService.cs"));
    }

    [Fact]
    public void StackPopup_ListsTheNewest24_AndPreviewsWithSpace()
    {
        var s = DockAppAuditTests.App("Views", "DockStackPopup.cs");
        Assert.Contains("DockStack.ReadFolder(item.Path)", s);
        Assert.Contains(".Take(DockStack.MaxEntries)", s);
        Assert.Contains("case Key.Space when _selected >= 0:", s);
        Assert.Contains("QuickPreviewWindow.ShowFor(", s);
        Assert.Contains("if (!QuickPreviewWindow.IsOpen) Dismiss();", s);
        Assert.Contains("DockService.OpenStackFolder(_slot)", s);
        Assert.Equal(24, DockStack.MaxEntries);
    }

    [Fact]
    public void StackGrid_ArrowKeys()
    {
        // 10 tiles in 4 columns: 0 1 2 3 / 4 5 6 7 / 8 9
        Assert.Equal(1, DockStack.MoveInGrid(0, 10, 4, NavDirection.Right));
        Assert.Equal(0, DockStack.MoveInGrid(0, 10, 4, NavDirection.Left));
        Assert.Equal(5, DockStack.MoveInGrid(1, 10, 4, NavDirection.Down));
        Assert.Equal(1, DockStack.MoveInGrid(5, 10, 4, NavDirection.Up));
        // Down from the second row into a shorter last row lands on its last tile.
        Assert.Equal(9, DockStack.MoveInGrid(6, 10, 4, NavDirection.Down));
        Assert.Equal(8, DockStack.MoveInGrid(8, 10, 4, NavDirection.Down));
        Assert.Equal(9, DockStack.MoveInGrid(9, 10, 4, NavDirection.Right));
        Assert.Equal(0, DockStack.MoveInGrid(-1, 10, 4, NavDirection.Down));
        Assert.Equal(-1, DockStack.MoveInGrid(0, 0, 4, NavDirection.Down));
        Assert.Equal(9, DockStack.MoveInGrid(3, 10, 4, NavDirection.End));
        Assert.Equal(0, DockStack.MoveInGrid(7, 10, 4, NavDirection.Home));
    }
}
