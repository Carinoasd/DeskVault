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
}
