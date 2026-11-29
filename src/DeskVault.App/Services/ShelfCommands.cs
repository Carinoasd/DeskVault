using System.IO;
using DeskVault.App.Views;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Layout;
using DeskVault.Core.Models;

namespace DeskVault.App.Services;

public enum NewItemKind { Folder, Text, Markdown }

/// <summary>Box / tab / item operations shared by the shelf windows and the dashboard.</summary>
public static class ShelfCommands
{
    private static Core.Storage.SqliteRepository Repo => AppHost.Current.Repository;

    public static ShelfBox CreateBox(string? name = null, BoxMode mode = BoxMode.Virtual, string? portal = null)
    {
        var layout = AppHost.Current.Layout;
        var work = layout?.PrimaryWorkArea ?? new PixelRect(0, 0, 1920, 1040);
        var scale = layout?.PrimaryScale ?? 1;
        // The box, its first tab and its position: one transaction, so its window opens once, already in place.
        var box = Repo.RunInTransaction(() =>
        {
            var created = new ShelfArrangementService(Repo).CreateBox(name ?? CoreText.Get("Box.New"), CoreText.Get("Cat.Common"), mode, portal);
            // Cascade new boxes so they don't stack exactly on top of each other.
            var n = Repo.GetBoxes().Count;
            created.Bounds = new PixelRect(work.Left + (40 + n * 36) * scale, work.Top + (40 + n * 36) * scale, 340 * scale, 400 * scale);
            Repo.UpdateBox(created);
            return created;
        });
        ShelfWindowManager.RequestHeightFit(new[] { box.Id }, restack: false);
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
        Repo.RunInTransaction(() =>
        {
            var tab = new ShelfTab { BoxId = box.Id, Name = name };
            Repo.InsertTab(tab);
            box.ActiveTabId = tab.Id;
            Repo.UpdateBox(box);
        });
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
        Repo.RunInTransaction(() =>
        {
            Repo.DeleteTab(tab.Id);
            if (box.ActiveTabId == tab.Id)
            {
                box.ActiveTabId = tabs.First(t => t.Id != tab.Id).Id;
                Repo.UpdateBox(box);
            }
        });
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
        Repo.RunInTransaction(() =>
        {
            if (Repo.GetTabs(box.Id).Count == 0)
            {
                var tab = new ShelfTab { BoxId = box.Id, Name = CoreText.Get("Cat.Common") };
                Repo.InsertTab(tab);
                box.ActiveTabId = tab.Id;
            }
            Repo.UpdateBox(box);
        });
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

    // ------------------------------------------------------------------ 1.1: system items, view mode, batches

    public static bool IsVirtualItemShown(ShelfItemKind kind)
    {
        var path = VirtualItems.PathOf(kind);
        return Repo.GetAllItems().Any(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Adds the Recycle Bin / This PC to <paramref name="preferred"/> (its active tab) or the first visible virtual box,
    /// or removes it from every box.
    /// </summary>
    public static void SetVirtualItem(ShelfItemKind kind, bool show, ShelfBox? preferred = null)
    {
        var path = VirtualItems.PathOf(kind);
        if (!show)
        {
            Repo.RemoveReferencesEverywhere(path);
            return;
        }
        if (IsVirtualItemShown(kind)) return;
        Repo.RunInTransaction(() =>
        {
            var box = preferred is { Mode: BoxMode.Virtual } ? preferred : Repo.GetBoxes().FirstOrDefault(b => b.IsVisible && b.Mode == BoxMode.Virtual);
            box ??= CreateBox(CoreText.Get("Box.Default"));
            var tabs = Repo.GetTabs(box.Id);
            var tab = tabs.FirstOrDefault(t => t.Id == box.ActiveTabId) ?? tabs.FirstOrDefault();
            if (tab == null)
            {
                tab = new ShelfTab { BoxId = box.Id, Name = CoreText.Get("Cat.Common") };
                Repo.InsertTab(tab);
            }
            Repo.AddPathsToTab(tab.Id, new[] { path });
        });
        AppHost.Current.Shelves?.RefreshRecycleBinState();
    }

    public static void SetViewMode(ShelfBox box, BoxViewMode mode)
    {
        if (box.ViewMode == mode) return;
        box.ViewMode = mode;
        ShelfWindowManager.RequestHeightFit(new[] { box.Id }, restack: false);
        Repo.SetBoxViewMode(box.Id, mode);
    }

    /// <summary>"Remove from box" for a selection: only the references go, the files stay where they are.</summary>
    public static void RemoveItems(IReadOnlyCollection<long> itemIds)
    {
        if (itemIds.Count == 0) return;
        Repo.DeleteItems(itemIds);
    }

    /// <summary>
    /// A new folder or empty text file in the folder a box lists. The name is asked first (a .txt / .md extension is
    /// added when none is typed); an item of that name already there is never replaced: "name (2)" is used instead.
    /// </summary>
    public static void CreateInFolder(string folder, NewItemKind kind)
    {
        var (titleKey, suggestion, extension) = kind switch
        {
            NewItemKind.Folder => ("S.Shelf.NewFolder", Loc.T("S.Shelf.NewFolderName"), ""),
            NewItemKind.Text => ("S.Shelf.NewTextFile", Loc.T("S.Shelf.NewTextName") + ".txt", ".txt"),
            _ => ("S.Shelf.NewMarkdown", Loc.T("S.Shelf.NewTextName") + ".md", ".md"),
        };
        var name = InputDialog.Ask(Loc.T(titleKey), suggestion)?.Trim();
        if (string.IsNullOrEmpty(name)) return;
        if (extension.Length > 0 && Path.GetExtension(name).Length == 0) name += extension;
        var path = Core.Shelves.NewItemNames.FreePath(folder, name, Core.Engine.PathConflictResolver.Exists);
        if (path == null)
        {
            ToastService.ShowInfo(Loc.T("S.Shelf.NameInvalid"), name);
            return;
        }
        try
        {
            if (kind == NewItemKind.Folder) Directory.CreateDirectory(path);
            else using (new FileStream(path, FileMode.CreateNew, FileAccess.Write)) { }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            AppLogger.Warn("Creating a new item failed: " + path, ex);
            ToastService.ShowInfo(Loc.T("S.Shelf.CreateFailed"), ex.Message);
        }
    }

    /// <summary>
    /// F2 on a file or folder listed from a folder: renames it in place (never onto another existing item; a change of
    /// letter case is allowed) and points every box reference at the new name.
    /// </summary>
    public static void RenameFile(string path)
    {
        var current = Path.GetFileName(path.TrimEnd('\\', '/'));
        var name = InputDialog.Ask(Loc.T("S.Shelf.RenameFilePrompt"), current)?.Trim();
        if (string.IsNullOrEmpty(name) || string.Equals(name, current, StringComparison.Ordinal)) return;
        var target = Core.Shelves.NewItemNames.RenameTarget(path, name, Core.Engine.PathConflictResolver.Exists);
        if (target == null)
        {
            ToastService.ShowInfo(Loc.T("S.Shelf.NameUnavailable"), name);
            return;
        }
        try
        {
            if (Directory.Exists(path)) Directory.Move(path, target);
            else File.Move(path, target);
            Repo.Relink(path, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            AppLogger.Warn("Rename failed: " + path, ex);
            ToastService.ShowInfo(Loc.T("S.Shelf.RenameFailed"), ex.Message);
        }
    }

    /// <summary>Pin exemption for a selection: pins all when any is unpinned, otherwise unpins all.</summary>
    public static void TogglePinnedExempt(IReadOnlyCollection<string> paths)
    {
        var s = AppHost.Current.Settings;
        var pin = paths.Any(p => !IsPinnedExempt(p));
        foreach (var path in paths)
        {
            s.PinnedPaths.RemoveAll(p => DataPaths.PathEquals(p, path));
            if (pin) s.PinnedPaths.Add(path);
        }
        AppHost.Current.SaveSettings();
    }

    /// <summary>
    /// Files dropped onto the Recycle Bin tile. Files from outside DeskVault (or listed from a folder) go to the system
    /// Recycle Bin at once with an undo toast, as Explorer does; the originals behind stored shelf references are only
    /// recycled after a confirmation, and those references are removed too. Protected folders are never recycled.
    /// </summary>
    public static void RecycleDropped(IReadOnlyList<string> paths, IReadOnlyCollection<long> storedItemIds)
    {
        var guarded = Core.Shelves.RecycleDropGuard.SystemFolders().Concat(AppHost.Current.ProtectedPaths()).ToList();
        var allowed = paths.Where(p => (File.Exists(p) || Directory.Exists(p)) && !Core.Shelves.RecycleDropGuard.IsProtected(p, guarded)).ToList();
        if (allowed.Count < paths.Count) ToastService.ShowInfo(Loc.T("S.Shelf.RecycleRefused"), string.Join("\n", paths.Except(allowed).Take(3)));
        if (allowed.Count == 0) return;
        var name = allowed.Count == 1 ? Path.GetFileName(allowed[0].TrimEnd('\\')) : Loc.F("S.Common.ItemsCount", allowed.Count);
        if (storedItemIds.Count > 0 &&
            !InputDialog.Confirm(Loc.F("S.Shelf.RecycleOriginalsConfirm", name), Loc.T("S.Shelf.RecycleOriginalsDetail"), Loc.T("S.Common.Recycle"), danger: true))
            return;
        var batch = AppHost.Current.Executor.RecyclePaths(allowed, HistorySource.Shelf, CoreText.Get("Batch.ShelfRecycle"));
        if (storedItemIds.Count > 0)
        {
            var recycled = batch.Entries.Where(e => e.Status == HistoryEntryStatus.Done).Select(e => e.SourcePath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var ids = storedItemIds.Select(id => Repo.GetItem(id)).Where(i => i != null && recycled.Contains(i.Path)).Select(i => i!.Id).ToList();
            Repo.DeleteItems(ids);
        }
        UndoToasts.ShowBatch(batch, Loc.T("S.Toast.Recycled"));
        RecycleBinChanged();
    }

    /// <summary>Empties the Recycle Bin, always after DeskVault's own confirmation (never silently).</summary>
    public static void EmptyRecycleBin(System.Windows.Window? owner)
    {
        var state = Win32.VirtualShellItems.QueryRecycleBin();
        if (state.IsEmpty)
        {
            ToastService.ShowInfo(Loc.T("S.Virtual.AlreadyEmpty"), "");
            return;
        }
        var detail = state.Known
            ? Loc.F("S.Virtual.EmptyDetail", state.Items, Core.Cleaners.LargeFileScanner.FormatSize(state.Bytes))
            : Loc.T("S.Virtual.EmptyDetailUnknown");
        if (!InputDialog.Confirm(Loc.T("S.Virtual.EmptyConfirm"), detail, Loc.T("S.Virtual.EmptyRecycleBin"), danger: true)) return;
        var hwnd = owner == null ? IntPtr.Zero : new System.Windows.Interop.WindowInteropHelper(owner).Handle;
        var ok = Win32.VirtualShellItems.EmptyRecycleBinAfterConfirmation(hwnd);
        ToastService.ShowInfo(Loc.T(ok ? "S.Virtual.Emptied" : "S.Virtual.EmptyFailed"), "");
        RecycleBinChanged();
    }

    /// <summary>Sends real files to the Recycle Bin with history (only for folder entries, never stored tool references).</summary>
    public static void RecycleEntries(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return;
        var name = paths.Count == 1 ? Path.GetFileName(paths[0].TrimEnd('\\')) : Loc.F("S.Common.ItemsCount", paths.Count);
        if (!InputDialog.Confirm(Loc.F("S.Shelf.RecycleConfirm", name), Loc.T("S.Shelf.RecycleDetail"), Loc.T("S.Common.Recycle"), danger: true)) return;
        var batch = AppHost.Current.Executor.RecyclePaths(paths, HistorySource.Shelf, CoreText.Get("Batch.ShelfRecycle"));
        UndoToasts.ShowBatch(batch, Loc.T("S.Toast.Recycled"));
        RecycleBinChanged();
    }

    /// <summary>
    /// The Recycle Bin was filled or emptied: every Recycle Bin icon (shelf tiles and the dock) shows its new
    /// empty / full state at once, whichever of them the change came from.
    /// </summary>
    public static void RecycleBinChanged()
    {
        AppHost.Current.Shelves?.RefreshRecycleBinState();
        AppHost.Current.Dock?.RefreshRecycleBin();
    }
}
