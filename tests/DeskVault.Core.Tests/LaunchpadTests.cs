using DeskVault.Core.Dock;
using DeskVault.Core.Models;

namespace DeskVault.Core.Tests;

/// <summary>1.2 full-screen launchpad: its catalogue, categories and search, and the dashboard's dock page.</summary>
public class LaunchpadTests
{
    private static readonly ShelfTab[] Tabs =
    {
        new() { Id = 1, BoxId = 1, Name = "常用", SortOrder = 1 },
        new() { Id = 2, BoxId = 1, Name = "遠端 & 網管", SortOrder = 2 },
        new() { Id = 3, BoxId = 2, Name = "硬體 & 系統工具", SortOrder = 1 },
    };

    private static readonly ShelfItem[] Items =
    {
        new() { Id = 10, TabId = 2, Path = @"C:\Tools\putty.exe", SortOrder = 1 },
        new() { Id = 11, TabId = 1, Path = @"C:\Apps\WeChat\微信.lnk", SortOrder = 2 },
        new() { Id = 12, TabId = 1, Path = @"C:\Apps\Code.exe", Alias = "VS Code", SortOrder = 1 },
        new() { Id = 13, TabId = 3, Path = @"C:\Tools\PUTTY.EXE", SortOrder = 1 },
        new() { Id = 14, TabId = 3, Path = VirtualItems.RecycleBin, SortOrder = 2 },
        new() { Id = 15, TabId = 99, Path = @"D:\Orphan\tool.exe", SortOrder = 1 },
    };

    private static readonly DockItem[] Dock =
    {
        new() { Kind = DockItemKind.App, Path = @"C:\Apps\Code.exe" },
        new() { Kind = DockItemKind.App, Path = @"C:\Windows\notepad.exe", RunAsAdmin = true },
        new() { Kind = DockItemKind.FolderStack, Path = @"C:\Downloads" },
    };

    [Fact]
    public void Catalogue_FollowsTabOrder_MergesDuplicates_AndAddsPinnedPrograms()
    {
        var all = LaunchpadCatalog.Build(Tabs, Items, Dock);
        Assert.Equal(new[] { "VS Code", "微信", "putty", "tool", "notepad" }, all.Select(e => e.Name));
        var putty = all.Single(e => e.Name == "putty");
        Assert.Equal(new[] { "遠端 & 網管", "硬體 & 系統工具" }, putty.Categories);
        Assert.DoesNotContain(all, e => VirtualItems.IsVirtual(e.Path));
        Assert.DoesNotContain(all, e => e.Path == @"C:\Downloads");
        var notepad = all.Single(e => e.Name == "notepad");
        Assert.True(notepad.RunAsAdmin);
        Assert.Null(notepad.ShelfItem);
        Assert.Empty(notepad.Categories);
        Assert.Equal(12, all[0].ShelfItem!.Id);
        Assert.Equal(new[] { "常用", "遠端 & 網管", "硬體 & 系統工具" }, LaunchpadCatalog.Categories(all));
    }

    [Fact]
    public void Filter_ByCategory_AndByPinyinInitialsOrAlias()
    {
        var all = LaunchpadCatalog.Build(Tabs, Items, Dock);
        Assert.Equal(new[] { "VS Code", "微信" }, LaunchpadCatalog.Filter(all, "常用", null).Select(e => e.Name));
        Assert.Equal(all.Count, LaunchpadCatalog.Filter(all, null, "  ").Count);
        Assert.Equal("微信", LaunchpadCatalog.Filter(all, null, "wx").First().Name);
        Assert.Equal("微信", LaunchpadCatalog.Filter(all, null, "weixin").First().Name);
        Assert.Equal("VS Code", LaunchpadCatalog.Filter(all, null, "vs").First().Name);
        Assert.Equal("putty", LaunchpadCatalog.Filter(all, "硬體 & 系統工具", "PUT").Single().Name);
        Assert.Empty(LaunchpadCatalog.Filter(all, "常用", "putty"));
        Assert.Empty(LaunchpadCatalog.Filter(all, null, "zzzzqqq"));
    }

    [Fact]
    public void Names_UseTheAlias_OrTheFileName()
    {
        Assert.Equal("Alias", LaunchpadCatalog.NameOf(@"C:\a\b.exe", "Alias"));
        Assert.Equal("b", LaunchpadCatalog.NameOf(@"C:\a\b.exe", " "));
        Assert.Equal("Projects", LaunchpadCatalog.NameOf(@"D:\Projects\", null));
        Assert.Equal(@"D:", LaunchpadCatalog.NameOf(@"D:\", null));
    }

    [Fact]
    public void LaunchpadWindow_OpensOnTheMouseMonitor_FocusesSearch_AndClosesOnEscOrBackground()
    {
        var w = DockAppAuditTests.App("Views", "LaunchpadWindow.cs");
        Assert.Contains("DesktopLayerHelper.MonitorFromPhysicalPoint(x, y)", w);
        Assert.Contains("Topmost = true;", w);
        Assert.Contains("TimeSpan.FromMilliseconds(140)", w);
        Assert.Contains("Keyboard.Focus(_search);", w);
        Assert.Contains("LaunchpadCatalog.Filter(_catalog, _category, _search.Text)", w);
        Assert.Contains("case Key.Escape:", w);
        // Space and Left / Right type into the search box until the arrows pick icons.
        Assert.Contains("case Key.Space when _selected >= 0 && (_navigating || _search.Text.Length == 0):", w);
        Assert.Contains("case Key.Left or Key.Right when _tiles.Count > 0 && (_navigating || _search.Text.Length == 0):", w);
        Assert.Contains("QuickPreviewWindow.ShowFor(", w);
        Assert.Contains("Width = 64, Height = 64", w);
        // Its own full-screen overlay never puts DeskVault into quiet mode, and the dock stays usable above it.
        Assert.Contains("!Views.LaunchpadWindow.IsOpen && !FullScreenDetector.ForegroundIsOwnProcess()", DockAppAuditTests.App("Services", "QuietModeService.cs"));
        Assert.Contains("dock.BringToFront();", w);
        // A click on the empty background closes it; the root must be hit-testable for that.
        Assert.Contains("_root.Background = Brushes.Transparent;", w);
    }

    [Fact]
    public void AltL_IsRegisteredOnlyWhileTheDockIsOn_AndShowsInTrayAndSettings()
    {
        var services = DockAppAuditTests.App("Services", "DesktopServices.cs");
        Assert.Contains("Launchpad = 4", services);
        Assert.Contains("Register(HotkeyKind.Launchpad, s.DockEnabled ? s.HotkeyLaunchpad : \"\", failed);", services);
        var host = DockAppAuditTests.App("Services", "AppHost.cs");
        Assert.Contains("Hotkeys.SetHandler(HotkeyKind.Launchpad, Views.LaunchpadWindow.Toggle);", host);
        Assert.Contains("Dock.LaunchpadRequested += (_, _) => Views.LaunchpadWindow.Toggle();", host);
        Assert.Contains("AppHost.Current.Hotkeys?.RegisterFromSettings();", DockAppAuditTests.App("Services", "DockService.cs"));
        Assert.Contains("\"S.Tray.Launchpad\"", DockAppAuditTests.App("Services", "TrayService.cs"));
        Assert.Contains("\"S.Tray.Dock\"", DockAppAuditTests.App("Services", "TrayService.cs"));
        Assert.Contains("HotkeyLaunchpad", DockAppAuditTests.App("Views", "Pages", "SettingsPage.xaml"));
        Assert.Contains("s.HotkeyLaunchpad = Normalize(HotkeyLaunchpad);", DockAppAuditTests.App("ViewModels", "Dashboard", "HistorySettingsViewModels.cs"));
    }

    [Fact]
    public void DockPage_SitsUnderTheShelves_WithEverySetting()
    {
        var nav = DockAppAuditTests.App("Views", "DashboardWindow.xaml");
        var shelves = nav.IndexOf("pages:ShelvesPage", StringComparison.Ordinal);
        var dock = nav.IndexOf("pages:DockPage", StringComparison.Ordinal);
        var tidy = nav.IndexOf("pages:TidyPage", StringComparison.Ordinal);
        Assert.True(shelves >= 0 && shelves < dock && dock < tidy, "The dock page belongs right under the desktop shelves.");
        Assert.Contains("DashboardPage.Dock => typeof(DockPage),", DockAppAuditTests.App("Views", "DashboardWindow.xaml.cs"));

        var page = DockAppAuditTests.App("Views", "Pages", "DockPage.xaml");
        Assert.Contains("ShowSwitch=\"True\" IsOn=\"{Binding DockEnabled}\"", page);
        Assert.Contains("OpenTaskbarSettingsCommand", page);
        foreach (var style in new[] { "Glass", "DeepDark", "Flat" })
        {
            Assert.Contains("Preview=\"{StaticResource WF.Dock." + style + "}\"", page);
            Assert.Contains("x:Key=\"WF.Dock." + style + "\"", DockAppAuditTests.App("Themes", "Wireframes.xaml"));
        }
        foreach (var binding in new[] { "EdgeIndex", "VisibilityIndex", "MonitorIndex", "IconSize", "Magnification", "OpacityPercent",
                     "ShowThisPc", "ShowLaunchpad", "ShowCalendar", "ShowDashboard", "ShowSearch", "ShowRecycleBin", "ShowRunning",
                     "AddFolderStackCommand", "AddTabStackCommand", "MoveUpCommand", "MoveDownCommand", "RemoveCommand" })
            Assert.Contains(binding, page);
        Assert.Contains("Minimum=\"36\" Maximum=\"64\"", page);
        Assert.Contains("Minimum=\"1\" Maximum=\"1.7\"", page);
        Assert.Contains("ms-settings:taskbar", DockAppAuditTests.App("ViewModels", "Dashboard", "DockPageViewModel.cs"));

        // New installs choose in the welcome wizard; upgrades keep the stored (missing = off) value.
        Assert.Contains("s.DockEnabled = EnableDock;", DockAppAuditTests.App("ViewModels", "OnboardingViewModel.cs"));
        Assert.Contains("{Binding EnableDock}", DockAppAuditTests.App("Views", "OnboardingWizard.xaml"));
        Assert.False(new AppSettings().DockEnabled);
    }
}
