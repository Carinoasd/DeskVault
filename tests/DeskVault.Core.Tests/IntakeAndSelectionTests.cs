using DeskVault.Core.Infrastructure;
using DeskVault.Core.Layout;
using DeskVault.Core.Models;
using DeskVault.Core.Rules;
using DeskVault.Core.Shelves;
using DeskVault.Core.Storage;

namespace DeskVault.Core.Tests;

/// <summary>Desktop auto-intake decisions, the unread badges and the safe removal of vanished desktop files.</summary>
public class IntakeTests : IDisposable
{
    private readonly Sandbox _sb = new();
    private readonly SqliteRepository _repo;

    public IntakeTests() => _repo = new SqliteRepository(Path.Combine(_sb.Root, "i.db"));

    public void Dispose() => _sb.Dispose();

    [Fact]
    public void SmartPlan_SortsToolsByKeyword_AndEverythingElseIntoTheInbox()
    {
        var desk = _sb.Dir("Desktop");
        var putty = _sb.File(@"Desktop\PuTTY.lnk");
        var vscode = _sb.File(@"Desktop\Visual Studio Code.lnk");
        var unknownTool = _sb.File(@"Desktop\mytool.exe");
        var pdf = _sb.File(@"Desktop\報價單.pdf");
        var arduino = _sb.Dir("Desktop", "Arduino projects");
        var misc = _sb.Dir("Desktop", "Misc");
        var ignored = new[]
        {
            _sb.File(@"Desktop\setup.exe.crdownload"), _sb.File(@"Desktop\~$報告.docx"), _sb.File(@"Desktop\desktop.ini"), _sb.File(@"Desktop\x.tmp"),
        };
        var known = _sb.File(@"Desktop\already.lnk");

        var plan = DesktopIntake.Plan(new[] { putty, vscode, unknownTool, pdf, arduino, misc, putty, known }.Concat(ignored), IntakeStrategy.Smart,
            new HashSet<string>(new[] { known.ToUpperInvariant() }, StringComparer.OrdinalIgnoreCase));

        Assert.Equal(new[]
        {
            (putty, AutoCategorizer.Remote), (vscode, AutoCategorizer.Dev), (unknownTool, AutoCategorizer.Inbox), (pdf, AutoCategorizer.Inbox),
            (arduino, AutoCategorizer.Dev), (misc, AutoCategorizer.Inbox),
        }, plan.Select(d => (d.Path, d.CategoryKey)));
        Assert.True(Directory.Exists(desk));
    }

    [Fact]
    public void InboxPlan_SendsEverythingToTheInbox()
    {
        var plan = DesktopIntake.Plan(new[] { _sb.File(@"D\PuTTY.lnk"), _sb.File(@"D\a.txt") }, IntakeStrategy.Inbox, new HashSet<string>());
        Assert.All(plan, d => Assert.Equal(AutoCategorizer.Inbox, d.CategoryKey));
        Assert.Equal(2, plan.Count);
    }

    [Fact]
    public void CategoryTab_IsFoundInAnyLanguage()
    {
        var tabs = new[] { new ShelfTab { Id = 1, Name = "Favorites" }, new ShelfTab { Id = 2, Name = "Remote & Network" }, new ShelfTab { Id = 3, Name = "暫存收件匣" } };
        Assert.Equal(2, DesktopIntake.FindCategoryTab(tabs, AutoCategorizer.Remote)!.Id);
        Assert.Equal(3, DesktopIntake.FindCategoryTab(tabs, AutoCategorizer.Inbox)!.Id);
        Assert.Equal(1, DesktopIntake.FindCategoryTab(tabs, AutoCategorizer.Common)!.Id);
        Assert.Null(DesktopIntake.FindCategoryTab(tabs, AutoCategorizer.Dev));
    }

    private (ShelfBox Box, ShelfTab Tab) Box(string name, string tabName)
    {
        var box = new ShelfBox { Name = name };
        _repo.InsertBox(box);
        var tab = new ShelfTab { BoxId = box.Id, Name = tabName };
        _repo.InsertTab(tab);
        box.ActiveTabId = tab.Id;
        _repo.UpdateBox(box);
        return (box, tab);
    }

    [Fact]
    public void Intake_CreatesCategoryTabs_AddsItems_AndRaisesTheirBadges()
    {
        var (box, common) = Box("Desk", "常用");
        var decisions = new[] { new IntakeDecision(@"C:\D\PuTTY.lnk", AutoCategorizer.Remote), new IntakeDecision(@"C:\D\a.pdf", AutoCategorizer.Inbox),
            new IntakeDecision(@"C:\D\b.pdf", AutoCategorizer.Inbox) };

        var added = _repo.IntakeIntoShelves(decisions);

        var tabs = _repo.GetTabs(box.Id);
        Assert.Equal(new[] { "常用", "遠端 & 網管", "暫存收件匣" }, tabs.Select(t => t.Name));
        Assert.Equal((0, 1, 2), (tabs[0].UnreadCount, tabs[1].UnreadCount, tabs[2].UnreadCount));
        Assert.Equal(new[] { @"C:\D\a.pdf", @"C:\D\b.pdf" }, _repo.GetItems(tabs[2].Id).Select(i => i.Path));
        Assert.Equal(3, added.Values.Sum());
        Assert.Empty(_repo.GetItems(common.Id));

        // The same files again (another watcher event): nothing new, badges unchanged.
        Assert.Empty(_repo.IntakeIntoShelves(decisions));
        Assert.Equal(2, _repo.GetTabs(box.Id)[2].UnreadCount);

        // Opening the tab clears its badge.
        Assert.True(_repo.ClearTabUnread(tabs[2].Id));
        Assert.Equal(0, _repo.GetTabs(box.Id)[2].UnreadCount);
    }

    [Fact]
    public void Intake_UsesTheMatchingTabOfAnyBox_AndCreatesNewTabsInTheInboxBox()
    {
        var (_, common) = Box("A", "常用");
        var (inboxBox, inbox) = Box("B", "暫存收件匣");
        var (_, dev) = Box("C", "開發 & 設計");

        _repo.IntakeIntoShelves(new[]
        {
            new IntakeDecision(@"C:\D\code.lnk", AutoCategorizer.Dev), new IntakeDecision(@"C:\D\x.txt", AutoCategorizer.Inbox),
            new IntakeDecision(@"C:\D\PuTTY.lnk", AutoCategorizer.Remote),
        });

        Assert.Single(_repo.GetItems(dev.Id));
        Assert.Single(_repo.GetItems(inbox.Id));
        Assert.Empty(_repo.GetItems(common.Id));
        var remote = _repo.GetTabs(inboxBox.Id).Single(t => t.Name == "遠端 & 網管");
        Assert.Equal(1, remote.UnreadCount);
    }

    [Fact]
    public void Intake_SkipsPathsAlreadyInAnyBox_AndNeedsAVirtualBox()
    {
        Assert.Empty(_repo.IntakeIntoShelves(new[] { new IntakeDecision(@"C:\D\a.txt", AutoCategorizer.Inbox) }));
        var portal = new ShelfBox { Name = "Portal", Mode = BoxMode.FolderPortal, PortalPath = @"C:\P" };
        _repo.InsertBox(portal);
        Assert.Empty(_repo.IntakeIntoShelves(new[] { new IntakeDecision(@"C:\D\a.txt", AutoCategorizer.Inbox) }));

        var (_, tab) = Box("Desk", "常用");
        _repo.InsertItem(new ShelfItem { TabId = tab.Id, Path = @"C:\D\A.TXT" });
        Assert.Empty(_repo.IntakeIntoShelves(new[] { new IntakeDecision(@"C:\D\a.txt", AutoCategorizer.Inbox) }));
        Assert.Contains(@"c:\d\a.txt", _repo.GetAllItemPaths());
    }

    [Fact]
    public void VanishedReferences_AreRemovedOnlyForTheLocalUserDesktop()
    {
        var desktop = @"C:\Users\me\Desktop";
        bool Fixed(string? root) => string.Equals(root, @"C:\", StringComparison.OrdinalIgnoreCase);
        Assert.True(DesktopIntake.MayRemoveVanished(@"C:\Users\me\Desktop\old.txt", desktop, Fixed));
        Assert.True(DesktopIntake.MayRemoveVanished(@"c:\users\ME\desktop\Old.lnk", desktop + "\\", Fixed));
        Assert.False(DesktopIntake.MayRemoveVanished(@"C:\Users\me\Desktop\Sub\old.txt", desktop, Fixed));
        Assert.False(DesktopIntake.MayRemoveVanished(@"C:\Tools\putty.exe", desktop, Fixed));
        Assert.False(DesktopIntake.MayRemoveVanished(@"\\nas\share\Desktop\old.txt", @"\\nas\share\Desktop", Fixed));
        Assert.False(DesktopIntake.MayRemoveVanished(@"E:\Desktop\old.txt", @"E:\Desktop", Fixed));
        Assert.False(DesktopIntake.MayRemoveVanished(VirtualItems.RecycleBin, desktop, Fixed));
        Assert.False(DesktopIntake.MayRemoveVanished(@"C:\Users\me\Desktop", desktop, Fixed));

        var exists = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { @"C:\Users\me\Desktop\still-here.txt" };
        var remove = DesktopIntake.VanishedToRemove(new[]
        {
            @"C:\Users\me\Desktop\gone.txt", @"C:\Users\me\Desktop\still-here.txt", @"E:\Desktop\gone.txt", @"C:\Users\me\Desktop\gone.txt",
        }, desktop, exists.Contains, Fixed);
        Assert.Equal(new[] { @"C:\Users\me\Desktop\gone.txt" }, remove);

        // Removing a reference removes it from every box, and only the reference.
        var (_, a) = Box("A", "常用");
        var (_, b) = Box("B", "常用");
        var gone = _sb.File(@"Desktop\gone.txt");
        _repo.InsertItem(new ShelfItem { TabId = a.Id, Path = gone });
        _repo.InsertItem(new ShelfItem { TabId = b.Id, Path = gone.ToUpperInvariant() });
        Assert.Equal(2, _repo.RemoveReferencesEverywhere(gone));
        Assert.True(File.Exists(gone));
        Assert.Equal(0, _repo.RemoveReferencesEverywhere(gone));
    }

    [Fact]
    public void OfficeSafeSave_RenameChain_KeepsTheReference()
    {
        var d = @"C:\Users\me\Desktop\";
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { d + "Report.docx" };
        // Word: Report.docx -> ~WRL0001.tmp, ~WRD0000.tmp -> Report.docx, then ~WRL0001.tmp is deleted.
        var word = new[] { (d + "Report.docx", d + "~WRL0001.tmp"), (d + "~WRD0000.tmp", d + "Report.docx") };
        var exists = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { d + "Report.docx" };
        Assert.Empty(DesktopIntake.ResolveRenames(word, known, exists.Contains));

        // A flush in the middle of the save: the original is not back yet, but a temporary name never takes over.
        Assert.Empty(DesktopIntake.ResolveRenames(new[] { word[0] }, known, new HashSet<string> { d + "~WRL0001.tmp" }.Contains));
    }

    [Fact]
    public void RenameChains_Collapse_AndOnlyRealMovesRelink()
    {
        var d = @"C:\Users\me\Desktop\";
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { d + "A.txt", d + @"Folder\inner.txt", d + "Same.txt", d + "case.txt", d + "Moved.txt" };
        var exists = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { d + "C.txt", d + "Renamed", d + "Same.txt", d + "CASE.txt" };
        var relinks = DesktopIntake.ResolveRenames(new[]
        {
            (d + "A.txt", d + "B.txt"), (d + "B.txt", d + "C.txt"),
            (d + "Folder", d + "Renamed"),
            (d + "Same.txt", d + "x.txt"), (d + "x.txt", d + "Same.txt"),
            (d + "case.txt", d + "CASE.txt"),
            (d + "Moved.txt", d + "Vanished.txt"),
            (d + "Unknown.txt", d + "Other.txt"),
        }, known, exists.Contains);
        Assert.Equal(new[] { (d + "A.txt", d + "C.txt"), (d + "Folder", d + "Renamed"), (d + "case.txt", d + "CASE.txt") }, relinks);
    }

    [Fact]
    public void RecycleDrop_RefusesRootsSystemFoldersAndTheirAncestors()
    {
        var protectedFolders = new[] { @"C:\Users\me", @"C:\Users\me\Desktop", @"D:\Archive" };
        Assert.True(RecycleDropGuard.IsProtected(@"C:\", protectedFolders));
        Assert.True(RecycleDropGuard.IsProtected(@"D:\", protectedFolders));
        Assert.True(RecycleDropGuard.IsProtected(@"C:\Users\me\Desktop", protectedFolders));
        Assert.True(RecycleDropGuard.IsProtected(@"C:\Users\me\Desktop\", protectedFolders));
        Assert.True(RecycleDropGuard.IsProtected(@"C:\Users", protectedFolders));
        Assert.True(RecycleDropGuard.IsProtected(@"D:\Archive", protectedFolders));
        Assert.True(RecycleDropGuard.IsProtected(VirtualItems.RecycleBin, protectedFolders));
        Assert.True(RecycleDropGuard.IsProtected("", protectedFolders));
        Assert.False(RecycleDropGuard.IsProtected(@"C:\Users\me\Desktop\old.txt", protectedFolders));
        Assert.False(RecycleDropGuard.IsProtected(@"D:\Archive\2026\a.pdf", protectedFolders));
        Assert.False(RecycleDropGuard.IsProtected(@"C:\Users\me\Desktop\Folder", protectedFolders));
        Assert.Contains(RecycleDropGuard.SystemFolders(), p => DataPaths.PathEquals(p, DataPaths.UserDesktop));
        Assert.True(RecycleDropGuard.IsProtected(DataPaths.UserDesktop, RecycleDropGuard.SystemFolders()));
    }

    [Fact]
    public void RealDriveCheck_RejectsNetworkRoots()
    {
        Assert.False(DesktopIntake.IsLocalFixedDrive(@"\\server\share\"));
        Assert.False(DesktopIntake.IsLocalFixedDrive(null));
        Assert.True(DesktopIntake.IsLocalFixedDrive(Path.GetPathRoot(_sb.Root)));
    }
}

/// <summary>Ctrl / Shift / Ctrl+A selection and moving a whole selection.</summary>
public class SelectionTests : IDisposable
{
    private readonly Sandbox _sb = new();

    public void Dispose() => _sb.Dispose();

    private static readonly string[] Order = { "a", "b", "c", "d", "e", "f" };

    [Fact]
    public void Click_CtrlClick_ShiftClick_SelectAll_Escape()
    {
        var s = new ShelfSelection();
        var changes = 0;
        s.Changed += (_, _) => changes++;

        s.Select("b");
        Assert.Equal(new[] { "b" }, s.InOrder(Order));
        s.Toggle("e");
        Assert.Equal(new[] { "b", "e" }, s.InOrder(Order));
        // Ctrl+click moves the anchor to the clicked entry, also when it deselects it (as in Explorer).
        s.Toggle("b");
        Assert.Equal(new[] { "e" }, s.InOrder(Order));
        Assert.Equal("b", s.Anchor);

        // Shift+click selects from the anchor to the clicked entry, replacing the selection.
        s.SelectRange(Order, "d");
        Assert.Equal(new[] { "b", "c", "d" }, s.InOrder(Order));
        // Another Shift+click re-ranges from the same anchor.
        s.SelectRange(Order, "a");
        Assert.Equal(new[] { "a", "b" }, s.InOrder(Order));
        // Ctrl+Shift adds a range to the selection.
        s.Select("f");
        s.Toggle("c");
        s.SelectRange(Order, "d", additive: true);
        Assert.Equal(new[] { "c", "d", "f" }, s.InOrder(Order));

        s.SelectAll(Order);
        Assert.Equal(6, s.Count);
        s.Retain(new[] { "a", "c" });
        Assert.Equal(new[] { "a", "c" }, s.InOrder(Order));
        s.Clear();
        Assert.True(s.IsEmpty);
        Assert.True(changes >= 8);
    }

    [Fact]
    public void ShiftClick_WithoutAnchor_SelectsJustThatEntry()
    {
        var s = new ShelfSelection();
        s.SelectRange(Order, "d");
        Assert.Equal(new[] { "d" }, s.InOrder(Order));
        Assert.Equal("d", s.Anchor);
        Assert.True(s.Contains("D"));
    }

    [Fact]
    public void MoveBlock_KeepsDisplayOrder_WhateverTheClickOrder()
    {
        var current = new long[] { 1, 2, 3, 4, 5, 6 };
        Assert.Equal(new long[] { 2, 5, 1, 3, 4, 6 }, ItemOrdering.MoveBlock(current, new long[] { 5, 2 }, 0));
        Assert.Equal(new long[] { 1, 3, 4, 6, 2, 5 }, ItemOrdering.MoveBlock(current, new long[] { 5, 2 }, 6));
        Assert.Equal(new long[] { 1, 3, 2, 5, 4, 6 }, ItemOrdering.MoveBlock(current, new long[] { 5, 2 }, 3));
        // Ids from another tab follow the moved block in the order given.
        Assert.Equal(new long[] { 1, 2, 9, 8, 3, 4, 5, 6 }, ItemOrdering.MoveBlock(current, new long[] { 9, 8 }, 2));
        // Dropping a selection inside itself leaves the order unchanged.
        Assert.Equal(current, ItemOrdering.MoveBlock(current, new long[] { 3, 2 }, 2));
        Assert.Equal(new long[] { 2, 3 }, ItemOrdering.InCurrentOrder(current, new long[] { 3, 2, 3 }));
    }

    [Fact]
    public void PlaceItems_MovesASelectionWithinATab_AndAcrossTabs()
    {
        var repo = new SqliteRepository(Path.Combine(_sb.Root, "s.db"));
        var box = new ShelfBox { Name = "B" };
        repo.InsertBox(box);
        var t1 = new ShelfTab { BoxId = box.Id, Name = "One" };
        var t2 = new ShelfTab { BoxId = box.Id, Name = "Two" };
        repo.InsertTab(t1);
        repo.InsertTab(t2);
        var ids = Enumerable.Range(1, 5).Select(i => repo.InsertItem(new ShelfItem { TabId = t1.Id, Path = $@"C:\{i}.exe" })).ToList();
        var other = repo.InsertItem(new ShelfItem { TabId = t2.Id, Path = @"C:\x.exe" });

        // Selection clicked as 4, 2 dropped at the front: they stay 2, 4.
        repo.PlaceItems(t1.Id, new[] { ids[3], ids[1] }, 0);
        Assert.Equal(new[] { 2, 4, 1, 3, 5 }, repo.GetItems(t1.Id).Select(i => int.Parse(Path.GetFileNameWithoutExtension(i.Path))));

        // The same two moved into the other tab after its item: still 2, 4 (their order in the source tab).
        repo.PlaceItems(t2.Id, new[] { ids[3], ids[1] }, 1);
        Assert.Equal(new[] { @"C:\x.exe", @"C:\2.exe", @"C:\4.exe" }, repo.GetItems(t2.Id).Select(i => i.Path));
        Assert.Equal(new[] { @"C:\1.exe", @"C:\3.exe", @"C:\5.exe" }, repo.GetItems(t1.Id).Select(i => i.Path));

        // Copy (Ctrl): the source keeps its items.
        repo.PlaceItems(t1.Id, new[] { other }, 0, copy: true);
        Assert.Equal(@"C:\x.exe", repo.GetItems(t1.Id)[0].Path);
        Assert.Equal(3, repo.GetItems(t2.Id).Count);
    }
}
