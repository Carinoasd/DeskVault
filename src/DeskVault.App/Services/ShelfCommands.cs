using System.IO;
using DeskVault.App.Views;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Layout;
using DeskVault.Core.Models;

namespace DeskVault.App.Services;

/// <summary>Box / tab / item operations shared by the shelf windows and the dashboard.</summary>
public static class ShelfCommands
{
    private static Core.Storage.SqliteRepository Repo => AppHost.Current.Repository;

    public static ShelfBox CreateBox(string? name = null, BoxMode mode = BoxMode.Virtual, string? portal = null)
    {
        var svc = new ShelfArrangementService(Repo);
        var box = svc.CreateBox(name ?? CoreText.Get("Box.New"), CoreText.Get("Cat.Common"), mode, portal);
        // Cascade new boxes so they don't stack exactly on top of each other.
        var layout = AppHost.Current.Layout;
        var work = layout?.PrimaryWorkArea ?? new PixelRect(0, 0, 1920, 1040);
        var scale = layout?.PrimaryScale ?? 1;
        var n = Repo.GetBoxes().Count;
        box.Bounds = new PixelRect(work.Left + (40 + n * 36) * scale, work.Top + (40 + n * 36) * scale, 340 * scale, 400 * scale);
        ShelfWindowManager.RequestHeightFit(new[] { box.Id }, restack: false);
        Repo.UpdateBox(box);
        return box;
    }

    /// <summary>The "hide Windows desktop icons while DeskVault runs" switch (wizard, dashboard, box and tray menus).</summary>
    public static void SetHideNativeIcons(bool hide)
    {
        if (!AppHost.Current.NativeIcons.SetHideWhileRunning(hide)) ToastService.ShowInfo(Loc.T("S.Dash.NativeIconsUnavailable"), "");
    }

    public static ShelfBox? CreateBoxInteractive()
    {
        var name = InputDialog.Ask(Loc.T("S.Shelf.NewBoxPrompt"), CoreText.Get("Box.New"));
        return name == null ? null : CreateBox(name);
    }

    public static ShelfBox? CreatePortalBoxInteractive()
    {
        var folder = InputDialog.PickFolder();
        if (folder == null) return null;
        return CreateBox(Path.GetFileName(folder.TrimEnd('\\')) is { Length: > 0 } n ? n : folder, BoxMode.FolderPortal, folder);
    }

    public static void RenameBox(ShelfBox box)
    {
        var name = InputDialog.Ask(Loc.T("S.Shelf.RenameBoxPrompt"), box.Name);
        if (name == null) return;
        box.Name = name;
        Repo.UpdateBox(box);
    }

    public static void DeleteBox(ShelfBox box)
    {
        if (!InputDialog.Confirm(Loc.F("S.Shelf.DeleteBoxConfirm", box.Name), Loc.T("S.Shelf.DeleteBoxDetail"), Loc.T("S.Common.Delete"), danger: true)) return;
        Repo.DeleteBox(box.Id);
    }

    public static void AddTab(ShelfBox box)
    {
        var name = InputDialog.Ask(Loc.T("S.Shelf.NewTabPrompt"), CoreText.Get("Tab.New"));
        if (name == null) return;
        var tab = new ShelfTab { BoxId = box.Id, Name = name };
        Repo.InsertTab(tab);
        box.ActiveTabId = tab.Id;
        Repo.UpdateBox(box);
    }

    public static void RenameTab(ShelfTab tab)
    {
        var name = InputDialog.Ask(Loc.T("S.Shelf.RenameTabPrompt"), tab.Name);
        if (name == null) return;
        tab.Name = name;
        Repo.UpdateTab(tab);
    }

    public static void DeleteTab(ShelfBox box, ShelfTab tab)
    {
        var tabs = Repo.GetTabs(box.Id);
        if (tabs.Count <= 1) return;
        var count = Repo.GetItems(tab.Id).Count;
        if (count > 0 && !InputDialog.Confirm(Loc.F("S.Shelf.DeleteTabConfirm", tab.Name), Loc.F("S.Shelf.DeleteTabDetail", count),
                Loc.T("S.Common.Delete"), danger: true)) return;
        Repo.DeleteTab(tab.Id);
        if (box.ActiveTabId == tab.Id)
        {
            box.ActiveTabId = tabs.First(t => t.Id != tab.Id).Id;
            Repo.UpdateBox(box);
        }
    }

    public static void MoveTab(ShelfBox box, ShelfTab tab, int direction)
    {
        var ids = Repo.GetTabs(box.Id).Select(t => t.Id).ToList();
        var i = ids.IndexOf(tab.Id);
        var j = i + direction;
        if (i < 0 || j < 0 || j >= ids.Count) return;
        (ids[i], ids[j]) = (ids[j], ids[i]);
        Repo.ReorderTabs(ids);
    }

    public static void ConvertToPortal(ShelfBox box)
    {
        var folder = InputDialog.PickFolder(box.PortalPath);
        if (folder == null) return;
        box.Mode = BoxMode.FolderPortal;
        box.PortalPath = folder;
        Repo.UpdateBox(box);
    }

    public static void ConvertToVirtual(ShelfBox box)
    {
        box.Mode = BoxMode.Virtual;
        if (Repo.GetTabs(box.Id).Count == 0)
        {
            var tab = new ShelfTab { BoxId = box.Id, Name = CoreText.Get("Cat.Common") };
            Repo.InsertTab(tab);
            box.ActiveTabId = tab.Id;
        }
        Repo.UpdateBox(box);
    }

    public static void SetLocked(ShelfBox box, bool locked)
    {
        box.IsLocked = locked;
        Repo.UpdateBox(box);
    }

    public static void SetAutoCollapse(ShelfBox box, bool auto)
    {
        box.AutoCollapse = auto;
        if (auto) box.IsCollapsed = true;
        Repo.UpdateBox(box);
    }

    public static void SetMaterial(BoxMaterial material)
    {
        var s = AppHost.Current.Settings;
        s.Material = material;
        ThemeService.ApplyMaterial(material, s.BoxOpacity);
        AppHost.Current.SaveSettings();
    }

    public static void RenameItem(ShelfItem item)
    {
        var name = InputDialog.Ask(Loc.T("S.Shelf.RenameItemPrompt"), item.DisplayName);
        if (name == null) return;
        item.Alias = string.Equals(name, ShelfItem.DisplayNameFor(item.Path), StringComparison.CurrentCulture) ? null : name;
        Repo.UpdateItem(item);
    }

    public static void ToggleAlwaysAdmin(ShelfItem item)
    {
        item.RunAsAdmin = !item.RunAsAdmin;
        Repo.UpdateItem(item);
    }

    public static void SetCustomOpener(ShelfItem item, bool asAdmin)
    {
        var program = InputDialog.PickProgram();
        if (program == null) return;
        item.CustomOpener = program;
        item.CustomOpenerAsAdmin = asAdmin;
        Repo.UpdateItem(item);
    }

    public static void ClearCustomOpener(ShelfItem item)
    {
        item.CustomOpener = null;
        item.CustomOpenerAsAdmin = false;
        Repo.UpdateItem(item);
    }

    public static bool IsPinnedExempt(string path) => AppHost.Current.Settings.PinnedPaths.Any(p => DataPaths.PathEquals(p, path));

    public static void TogglePinnedExempt(string path)
    {
        var s = AppHost.Current.Settings;
        var existing = s.PinnedPaths.FirstOrDefault(p => DataPaths.PathEquals(p, path));
        if (existing != null) s.PinnedPaths.Remove(existing);
        else s.PinnedPaths.Add(path);
        AppHost.Current.SaveSettings();
    }

    /// <summary>Sends real files to the Recycle Bin with history (only for folder entries, never stored tool references).</summary>
    public static void RecycleEntries(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        var name = paths.Count == 1 ? Path.GetFileName(paths[0].TrimEnd('\\')) : Loc.F("S.Common.ItemsCount", paths.Count);
        if (!InputDialog.Confirm(Loc.F("S.Shelf.RecycleConfirm", name), Loc.T("S.Shelf.RecycleDetail"), Loc.T("S.Common.Recycle"), danger: true)) return;
        var batch = AppHost.Current.Executor.RecyclePaths(paths, HistorySource.Shelf, CoreText.Get("Batch.ShelfRecycle"));
        UndoToasts.ShowBatch(batch, Loc.T("S.Toast.Recycled"));
    }
}
