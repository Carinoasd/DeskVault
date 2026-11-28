using System.Globalization;
using System.Text.Json;
using DeskVault.Core.Engine;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Layout;
using DeskVault.Core.Models;
using DeskVault.Core.Rules;
using DeskVault.Core.Search;
using Microsoft.Data.Sqlite;

namespace DeskVault.Core.Storage;

/// <summary>Single SQLite gateway for every persisted object.</summary>
public sealed class SqliteRepository : IHistoryStore, IShelfLinker
{
    private readonly string _connectionString;
    private readonly object _writeGate = new();

    public SqliteRepository(string databasePath)
    {
        DatabasePath = databasePath;
        var dir = Path.GetDirectoryName(databasePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();
        using var c = Open();
        SchemaMigrations.Migrate(c);
    }

    public string DatabasePath { get; }

    public event EventHandler? ShelvesChanged;

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA busy_timeout=3000;";
        cmd.ExecuteNonQuery();
        return c;
    }

    // ----------------------------------------------------------------- helpers

    private static string D(DateTime d) => d.ToString("o", CultureInfo.InvariantCulture);
    private static DateTime PD(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    private static DateTime? PDN(object v) => v is string s && s.Length > 0 ? PD(s) : null;
    private static object N(object? v) => v ?? DBNull.Value;

    private int Exec(string sql, params (string, object?)[] args)
    {
        lock (_writeGate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = sql;
            foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, N(v));
            return cmd.ExecuteNonQuery();
        }
    }

    private long Insert(string sql, params (string, object?)[] args)
    {
        lock (_writeGate)
        {
            using var c = Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = sql + "; SELECT last_insert_rowid();";
            foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, N(v));
            return Convert.ToInt64(cmd.ExecuteScalar());
        }
    }

    /// <summary>Runs several writes on one connection inside a transaction (e.g. renumbering a whole tab).</summary>
    private void InTransaction(Action<Func<string, (string, object?)[], int>> body)
    {
        lock (_writeGate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            int Run(string sql, (string, object?)[] args)
            {
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, N(v));
                return cmd.ExecuteNonQuery();
            }
            body(Run);
            tx.Commit();
        }
    }

    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params (string, object?)[] args)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, N(v));
        using var r = cmd.ExecuteReader();
        var list = new List<T>();
        while (r.Read()) list.Add(map(r));
        return list;
    }

    private void RaiseShelvesChanged() => ShelvesChanged?.Invoke(this, EventArgs.Empty);

    // ----------------------------------------------------------------- settings

    public AppSettings LoadSettings()
    {
        var json = Query("SELECT value FROM settings WHERE key='app'", r => r.GetString(0)).FirstOrDefault();
        AppSettings? s = null;
        if (json != null)
        {
            try { s = JsonSerializer.Deserialize<AppSettings>(json, JsonDefaults.Options); }
            catch (JsonException ex) { AppLogger.Warn("Settings could not be parsed; defaults used.", ex); }
        }
        return s ?? CreateDefaultSettings();
    }

    public static AppSettings CreateDefaultSettings() => new()
    {
        ArchiveRoot = DataPaths.DefaultArchiveRoot,
        WatchFolders = new List<string> { DataPaths.UserDesktop },
        BoxHeightsFitted = true,
    };

    public void SaveSettings(AppSettings settings) =>
        Exec("INSERT INTO settings(key,value) VALUES('app',$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value",
            ("$v", JsonSerializer.Serialize(settings, JsonDefaults.Options)));

    public string? GetValue(string key) => Query("SELECT value FROM settings WHERE key=$k", r => r.GetString(0), ("$k", key)).FirstOrDefault();

    public void SetValue(string key, string value) =>
        Exec("INSERT INTO settings(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value", ("$k", key), ("$v", value));

    // ----------------------------------------------------------------- boxes / tabs / items

    private static ShelfBox MapBox(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), Name = r.GetString(1), Mode = (BoxMode)r.GetInt32(2), PortalPath = r.IsDBNull(3) ? null : r.GetString(3),
        X = r.GetDouble(4), Y = r.GetDouble(5), Width = r.GetDouble(6), Height = r.GetDouble(7),
        IsCollapsed = r.GetInt32(8) != 0, AutoCollapse = r.GetInt32(9) != 0, IsLocked = r.GetInt32(10) != 0,
        IsVisible = r.GetInt32(11) != 0, ActiveTabId = r.GetInt64(12), SortOrder = r.GetInt32(13),
    };

    private const string BoxCols = "id,name,mode,portal_path,x,y,w,h,collapsed,auto_collapse,locked,visible,active_tab_id,sort_order";

    public List<ShelfBox> GetBoxes() => Query($"SELECT {BoxCols} FROM boxes ORDER BY sort_order, id", MapBox);

    public ShelfBox? GetBox(long id) => Query($"SELECT {BoxCols} FROM boxes WHERE id=$id", MapBox, ("$id", id)).FirstOrDefault();

    private static (string, object?)[] BoxArgs(ShelfBox b) => new (string, object?)[]
    {
        ("$name", b.Name), ("$mode", (int)b.Mode), ("$pp", b.PortalPath), ("$x", b.X), ("$y", b.Y), ("$w", b.Width), ("$h", b.Height),
        ("$c", b.IsCollapsed ? 1 : 0), ("$ac", b.AutoCollapse ? 1 : 0), ("$l", b.IsLocked ? 1 : 0), ("$v", b.IsVisible ? 1 : 0),
        ("$at", b.ActiveTabId), ("$so", b.SortOrder), ("$id", b.Id),
    };

    public long InsertBox(ShelfBox box)
    {
        if (box.SortOrder == 0) box.SortOrder = (int)(Query("SELECT COALESCE(MAX(sort_order),0)+1 FROM boxes", r => r.GetInt64(0)).First());
        box.Id = Insert("INSERT INTO boxes(name,mode,portal_path,x,y,w,h,collapsed,auto_collapse,locked,visible,active_tab_id,sort_order) " +
                        "VALUES($name,$mode,$pp,$x,$y,$w,$h,$c,$ac,$l,$v,$at,$so)", BoxArgs(box));
        RaiseShelvesChanged();
        return box.Id;
    }

    public void UpdateBox(ShelfBox box, bool notify = true)
    {
        Exec("UPDATE boxes SET name=$name,mode=$mode,portal_path=$pp,x=$x,y=$y,w=$w,h=$h,collapsed=$c,auto_collapse=$ac,locked=$l," +
             "visible=$v,active_tab_id=$at,sort_order=$so WHERE id=$id", BoxArgs(box));
        if (notify) RaiseShelvesChanged();
    }

    public void UpdateBoxGeometry(long id, PixelRect bounds, bool collapsed) =>
        Exec("UPDATE boxes SET x=$x,y=$y,w=$w,h=$h,collapsed=$c WHERE id=$id",
            ("$x", bounds.X), ("$y", bounds.Y), ("$w", bounds.Width), ("$h", bounds.Height), ("$c", collapsed ? 1 : 0), ("$id", id));

    public void DeleteBox(long id)
    {
        Exec("DELETE FROM items WHERE tab_id IN (SELECT id FROM tabs WHERE box_id=$id)", ("$id", id));
        Exec("DELETE FROM tabs WHERE box_id=$id", ("$id", id));
        Exec("DELETE FROM boxes WHERE id=$id", ("$id", id));
        RaiseShelvesChanged();
    }

    private static ShelfTab MapTab(SqliteDataReader r) => new() { Id = r.GetInt64(0), BoxId = r.GetInt64(1), Name = r.GetString(2), SortOrder = r.GetInt32(3) };

    public List<ShelfTab> GetTabs(long boxId) =>
        Query("SELECT id,box_id,name,sort_order FROM tabs WHERE box_id=$b ORDER BY sort_order, id", MapTab, ("$b", boxId));

    public List<ShelfTab> GetAllTabs() => Query("SELECT id,box_id,name,sort_order FROM tabs ORDER BY box_id, sort_order, id", MapTab);

    public long InsertTab(ShelfTab tab)
    {
        if (tab.SortOrder == 0)
            tab.SortOrder = (int)Query("SELECT COALESCE(MAX(sort_order),0)+1 FROM tabs WHERE box_id=$b", r => r.GetInt64(0), ("$b", tab.BoxId)).First();
        tab.Id = Insert("INSERT INTO tabs(box_id,name,sort_order) VALUES($b,$n,$s)", ("$b", tab.BoxId), ("$n", tab.Name), ("$s", tab.SortOrder));
        RaiseShelvesChanged();
        return tab.Id;
    }

    public void UpdateTab(ShelfTab tab)
    {
        Exec("UPDATE tabs SET box_id=$b,name=$n,sort_order=$s WHERE id=$id", ("$b", tab.BoxId), ("$n", tab.Name), ("$s", tab.SortOrder), ("$id", tab.Id));
        RaiseShelvesChanged();
    }

    public void DeleteTab(long id)
    {
        Exec("DELETE FROM items WHERE tab_id=$id", ("$id", id));
        Exec("DELETE FROM tabs WHERE id=$id", ("$id", id));
        RaiseShelvesChanged();
    }

    /// <summary>Re-numbers tab order to match the given id sequence.</summary>
    public void ReorderTabs(IReadOnlyList<long> orderedIds)
    {
        InTransaction(run =>
        {
            for (var i = 0; i < orderedIds.Count; i++) run("UPDATE tabs SET sort_order=$s WHERE id=$id", new (string, object?)[] { ("$s", i + 1), ("$id", orderedIds[i]) });
        });
        RaiseShelvesChanged();
    }

    private static ShelfItem MapItem(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), TabId = r.GetInt64(1), Path = r.GetString(2), Alias = r.IsDBNull(3) ? null : r.GetString(3),
        RunAsAdmin = r.GetInt32(4) != 0, CustomOpener = r.IsDBNull(5) ? null : r.GetString(5), CustomOpenerAsAdmin = r.GetInt32(6) != 0,
        SortOrder = r.GetInt32(7), AddedAt = PD(r.GetString(8)),
    };

    private const string ItemCols = "id,tab_id,path,alias,run_as_admin,custom_opener,custom_opener_admin,sort_order,added_at";

    public List<ShelfItem> GetItems(long tabId) =>
        Query($"SELECT {ItemCols} FROM items WHERE tab_id=$t ORDER BY sort_order, id", MapItem, ("$t", tabId));

    public List<ShelfItem> GetAllItems() => Query($"SELECT {ItemCols} FROM items ORDER BY tab_id, sort_order, id", MapItem);

    public ShelfItem? GetItem(long id) => Query($"SELECT {ItemCols} FROM items WHERE id=$id", MapItem, ("$id", id)).FirstOrDefault();

    public bool TabContainsPath(long tabId, string path) =>
        Query("SELECT COUNT(*) FROM items WHERE tab_id=$t AND path=$p COLLATE NOCASE", r => r.GetInt64(0), ("$t", tabId), ("$p", path)).First() > 0;

    public long InsertItem(ShelfItem item, bool notify = true)
    {
        if (item.SortOrder == 0)
            item.SortOrder = (int)Query("SELECT COALESCE(MAX(sort_order),0)+1 FROM items WHERE tab_id=$t", r => r.GetInt64(0), ("$t", item.TabId)).First();
        item.Id = Insert("INSERT INTO items(tab_id,path,alias,run_as_admin,custom_opener,custom_opener_admin,sort_order,added_at) " +
                         "VALUES($t,$p,$a,$r,$co,$coa,$s,$d)",
            ("$t", item.TabId), ("$p", item.Path), ("$a", item.Alias), ("$r", item.RunAsAdmin ? 1 : 0), ("$co", item.CustomOpener),
            ("$coa", item.CustomOpenerAsAdmin ? 1 : 0), ("$s", item.SortOrder), ("$d", D(item.AddedAt)));
        if (notify) RaiseShelvesChanged();
        return item.Id;
    }

    public void UpdateItem(ShelfItem item)
    {
        Exec("UPDATE items SET tab_id=$t,path=$p,alias=$a,run_as_admin=$r,custom_opener=$co,custom_opener_admin=$coa,sort_order=$s WHERE id=$id",
            ("$t", item.TabId), ("$p", item.Path), ("$a", item.Alias), ("$r", item.RunAsAdmin ? 1 : 0), ("$co", item.CustomOpener),
            ("$coa", item.CustomOpenerAsAdmin ? 1 : 0), ("$s", item.SortOrder), ("$id", item.Id));
        RaiseShelvesChanged();
    }

    public void DeleteItem(long id)
    {
        Exec("DELETE FROM items WHERE id=$id", ("$id", id));
        RaiseShelvesChanged();
    }

    /// <summary>Moves an item reference to another tab (appended at the end); duplicates are merged.</summary>
    public void MoveItemToTab(long itemId, long tabId)
    {
        var item = GetItem(itemId);
        if (item == null || item.TabId == tabId) return;
        if (TabContainsPath(tabId, item.Path))
        {
            DeleteItem(itemId);
            return;
        }
        item.TabId = tabId;
        item.SortOrder = (int)Query("SELECT COALESCE(MAX(sort_order),0)+1 FROM items WHERE tab_id=$t", r => r.GetInt64(0), ("$t", tabId)).First();
        UpdateItem(item);
    }

    public void ReorderItems(IReadOnlyList<long> orderedIds)
    {
        WriteItemOrder(orderedIds);
        RaiseShelvesChanged();
    }

    private void WriteItemOrder(IReadOnlyList<long> orderedIds) =>
        InTransaction(run =>
        {
            for (var i = 0; i < orderedIds.Count; i++) run("UPDATE items SET sort_order=$s WHERE id=$id", new (string, object?)[] { ("$s", i + 1), ("$id", orderedIds[i]) });
        });

    /// <summary>
    /// Drag &amp; drop: puts items at <paramref name="gap"/> of a tab (0 = first position, the tab's item count = last).
    /// Items of the same tab are re-ordered; items from other tabs or boxes are moved there, or copied when
    /// <paramref name="copy"/> is set. A path the tab already holds is re-positioned instead of duplicated.
    /// </summary>
    public void PlaceItems(long tabId, IReadOnlyList<long> itemIds, int gap, bool copy = false)
    {
        var target = GetItems(tabId);
        var byPath = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in target) byPath.TryAdd(t.Path, t.Id);
        var placed = new List<long>();
        foreach (var id in itemIds)
        {
            var item = GetItem(id);
            if (item == null) continue;
            if (item.TabId == tabId)
            {
                placed.Add(id);
                continue;
            }
            if (byPath.TryGetValue(item.Path, out var existingId))
            {
                if (!copy) Exec("DELETE FROM items WHERE id=$id", ("$id", id));
                if (!placed.Contains(existingId)) placed.Add(existingId);
                continue;
            }
            if (copy)
            {
                var clone = new ShelfItem
                {
                    TabId = tabId, Path = item.Path, Alias = item.Alias, RunAsAdmin = item.RunAsAdmin,
                    CustomOpener = item.CustomOpener, CustomOpenerAsAdmin = item.CustomOpenerAsAdmin, AddedAt = DateTime.Now,
                };
                InsertItem(clone, notify: false);
                placed.Add(clone.Id);
            }
            else
            {
                Exec("UPDATE items SET tab_id=$t WHERE id=$id", ("$t", tabId), ("$id", id));
                placed.Add(id);
            }
            byPath[item.Path] = placed[^1];
        }
        if (placed.Count == 0) return;
        // The gap refers to the tab as it was measured; ids that came from elsewhere are inserted exactly there.
        WriteItemOrder(ItemOrdering.Move(target.Select(i => i.Id).ToList(), placed, gap));
        RaiseShelvesChanged();
    }

    /// <summary>Adds references at <paramref name="gap"/> of a tab; paths already in the tab are moved there instead. Returns the number added.</summary>
    public int AddPathsToTabAt(long tabId, IReadOnlyList<string> paths, int gap)
    {
        var target = GetItems(tabId);
        var byPath = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in target) byPath.TryAdd(t.Path, t.Id);
        var placed = new List<long>();
        var added = 0;
        foreach (var p in paths)
        {
            if (string.IsNullOrWhiteSpace(p)) continue;
            if (byPath.TryGetValue(p, out var existingId))
            {
                if (!placed.Contains(existingId)) placed.Add(existingId);
                continue;
            }
            var item = new ShelfItem { TabId = tabId, Path = p, AddedAt = DateTime.Now };
            InsertItem(item, notify: false);
            byPath[p] = item.Id;
            placed.Add(item.Id);
            added++;
        }
        if (placed.Count == 0) return 0;
        // New ids are not in the measured list, so they are inserted exactly at the gap.
        WriteItemOrder(ItemOrdering.Move(target.Select(i => i.Id).ToList(), placed, gap));
        RaiseShelvesChanged();
        return added;
    }

    /// <summary>Adds references to a tab, skipping paths already present. Returns number added.</summary>
    public int AddPathsToTab(long tabId, IEnumerable<string> paths)
    {
        var added = 0;
        foreach (var p in paths)
        {
            if (string.IsNullOrWhiteSpace(p) || TabContainsPath(tabId, p)) continue;
            InsertItem(new ShelfItem { TabId = tabId, Path = p, AddedAt = DateTime.Now }, notify: false);
            added++;
        }
        if (added > 0) RaiseShelvesChanged();
        return added;
    }

    // IShelfLinker ---------------------------------------------------------

    public bool AddReference(long boxId, string path)
    {
        var box = GetBox(boxId);
        if (box == null) return false;
        var tabs = GetTabs(boxId);
        var tab = tabs.FirstOrDefault(t => t.Id == box.ActiveTabId) ?? tabs.FirstOrDefault();
        if (tab == null)
        {
            tab = new ShelfTab { BoxId = boxId, Name = CoreText.Get("Cat.Common") };
            InsertTab(tab);
        }
        AddPathsToTab(tab.Id, new[] { path });
        return true;
    }

    public bool RemoveReference(long boxId, string path)
    {
        var n = Exec("DELETE FROM items WHERE path=$p COLLATE NOCASE AND tab_id IN (SELECT id FROM tabs WHERE box_id=$b)", ("$p", path), ("$b", boxId));
        if (n > 0) RaiseShelvesChanged();
        return n > 0;
    }

    public void Relink(string oldPath, string newPath)
    {
        var old = oldPath.TrimEnd('\\', '/');
        var items = Query($"SELECT {ItemCols} FROM items WHERE path=$p COLLATE NOCASE OR path LIKE $prefix ESCAPE '^'", MapItem,
            ("$p", old), ("$prefix", EscapeLike(old + "\\") + "%"));
        foreach (var item in items)
        {
            item.Path = string.Equals(item.Path, old, StringComparison.OrdinalIgnoreCase)
                ? newPath
                : newPath.TrimEnd('\\', '/') + item.Path[old.Length..];
            Exec("UPDATE items SET path=$p WHERE id=$id", ("$p", item.Path), ("$id", item.Id));
        }
        if (items.Count > 0) RaiseShelvesChanged();
    }

    private static string EscapeLike(string s) => s.Replace("^", "^^").Replace("%", "^%").Replace("_", "^_");

    // ----------------------------------------------------------------- notes

    private static StickyNote MapNote(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), Title = r.GetString(1), X = r.GetDouble(2), Y = r.GetDouble(3), Width = r.GetDouble(4), Height = r.GetDouble(5),
        IsCollapsed = r.GetInt32(6) != 0, AutoCollapse = r.GetInt32(7) != 0, IsLocked = r.GetInt32(8) != 0, IsVisible = r.GetInt32(9) != 0,
        BodyText = r.GetString(10), ActiveSection = (NoteSection)r.GetInt32(11), SortOrder = r.GetInt32(12),
    };

    private const string NoteCols = "id,title,x,y,w,h,collapsed,auto_collapse,locked,visible,body,section,sort_order";

    public List<StickyNote> GetNotes() => Query($"SELECT {NoteCols} FROM notes ORDER BY sort_order, id", MapNote);

    public StickyNote? GetNote(long id) => Query($"SELECT {NoteCols} FROM notes WHERE id=$id", MapNote, ("$id", id)).FirstOrDefault();

    private static (string, object?)[] NoteArgs(StickyNote n) => new (string, object?)[]
    {
        ("$t", n.Title), ("$x", n.X), ("$y", n.Y), ("$w", n.Width), ("$h", n.Height), ("$c", n.IsCollapsed ? 1 : 0),
        ("$ac", n.AutoCollapse ? 1 : 0), ("$l", n.IsLocked ? 1 : 0), ("$v", n.IsVisible ? 1 : 0), ("$b", n.BodyText),
        ("$s", (int)n.ActiveSection), ("$so", n.SortOrder), ("$id", n.Id),
    };

    public long InsertNote(StickyNote note)
    {
        note.Id = Insert("INSERT INTO notes(title,x,y,w,h,collapsed,auto_collapse,locked,visible,body,section,sort_order) " +
                         "VALUES($t,$x,$y,$w,$h,$c,$ac,$l,$v,$b,$s,$so)", NoteArgs(note));
        return note.Id;
    }

    public void UpdateNote(StickyNote note) =>
        Exec("UPDATE notes SET title=$t,x=$x,y=$y,w=$w,h=$h,collapsed=$c,auto_collapse=$ac,locked=$l,visible=$v,body=$b,section=$s,sort_order=$so WHERE id=$id",
            NoteArgs(note));

    public void DeleteNote(long id)
    {
        Exec("DELETE FROM checklist WHERE note_id=$id", ("$id", id));
        Exec("DELETE FROM countdowns WHERE note_id=$id", ("$id", id));
        Exec("DELETE FROM notes WHERE id=$id", ("$id", id));
    }

    private static ChecklistItem MapCheck(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), NoteId = r.GetInt64(1), Text = r.GetString(2), IsDone = r.GetInt32(3) != 0, SortOrder = r.GetInt32(4),
        DoneAt = PDN(r.GetValue(5)),
    };

    public List<ChecklistItem> GetChecklist(long noteId) =>
        Query("SELECT id,note_id,text,is_done,sort_order,done_at FROM checklist WHERE note_id=$n ORDER BY sort_order, id", MapCheck, ("$n", noteId));

    public long InsertChecklistItem(ChecklistItem item)
    {
        if (item.SortOrder == 0)
            item.SortOrder = (int)Query("SELECT COALESCE(MAX(sort_order),0)+1 FROM checklist WHERE note_id=$n", r => r.GetInt64(0), ("$n", item.NoteId)).First();
        item.Id = Insert("INSERT INTO checklist(note_id,text,is_done,sort_order,done_at) VALUES($n,$t,$d,$s,$da)",
            ("$n", item.NoteId), ("$t", item.Text), ("$d", item.IsDone ? 1 : 0), ("$s", item.SortOrder), ("$da", item.DoneAt is { } d ? D(d) : null));
        return item.Id;
    }

    public void UpdateChecklistItem(ChecklistItem item) =>
        Exec("UPDATE checklist SET text=$t,is_done=$d,sort_order=$s,done_at=$da WHERE id=$id",
            ("$t", item.Text), ("$d", item.IsDone ? 1 : 0), ("$s", item.SortOrder), ("$da", item.DoneAt is { } d ? D(d) : null), ("$id", item.Id));

    public void DeleteChecklistItem(long id) => Exec("DELETE FROM checklist WHERE id=$id", ("$id", id));

    public int DeleteCompletedChecklist(long noteId) => Exec("DELETE FROM checklist WHERE note_id=$n AND is_done=1", ("$n", noteId));

    private static CountdownItem MapCountdown(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), NoteId = r.GetInt64(1), Title = r.GetString(2), Memo = r.IsDBNull(3) ? null : r.GetString(3),
        TargetDate = PD(r.GetString(4)), Recurrence = (Recurrence)r.GetInt32(5), AnchorDay = r.GetInt32(6), CreatedAt = PD(r.GetString(7)),
        LastCompletedAt = PDN(r.GetValue(8)), IsCompleted = r.GetInt32(9) != 0, SortOrder = r.GetInt32(10),
    };

    private const string CountdownCols = "id,note_id,title,memo,target_date,recurrence,anchor_day,created_at,last_completed_at,is_completed,sort_order";

    public List<CountdownItem> GetCountdowns(long noteId) =>
        Query($"SELECT {CountdownCols} FROM countdowns WHERE note_id=$n ORDER BY is_completed, target_date, id", MapCountdown, ("$n", noteId));

    public List<CountdownItem> GetAllCountdowns() =>
        Query($"SELECT {CountdownCols} FROM countdowns ORDER BY is_completed, target_date, id", MapCountdown);

    private static (string, object?)[] CountdownArgs(CountdownItem c) => new (string, object?)[]
    {
        ("$n", c.NoteId), ("$t", c.Title), ("$m", c.Memo), ("$td", D(c.TargetDate)), ("$r", (int)c.Recurrence), ("$a", c.AnchorDay),
        ("$ca", D(c.CreatedAt)), ("$lc", c.LastCompletedAt is { } l ? D(l) : null), ("$ic", c.IsCompleted ? 1 : 0), ("$s", c.SortOrder), ("$id", c.Id),
    };

    public long InsertCountdown(CountdownItem item)
    {
        if (item.AnchorDay == 0) item.AnchorDay = item.TargetDate.Day;
        item.Id = Insert("INSERT INTO countdowns(note_id,title,memo,target_date,recurrence,anchor_day,created_at,last_completed_at,is_completed,sort_order) " +
                         "VALUES($n,$t,$m,$td,$r,$a,$ca,$lc,$ic,$s)", CountdownArgs(item));
        return item.Id;
    }

    public void UpdateCountdown(CountdownItem item) =>
        Exec("UPDATE countdowns SET note_id=$n,title=$t,memo=$m,target_date=$td,recurrence=$r,anchor_day=$a,created_at=$ca,last_completed_at=$lc," +
             "is_completed=$ic,sort_order=$s WHERE id=$id", CountdownArgs(item));

    public void DeleteCountdown(long id) => Exec("DELETE FROM countdowns WHERE id=$id", ("$id", id));

    // ----------------------------------------------------------------- rules

    public List<TidyRule> GetRules() =>
        Query("SELECT id,priority,json FROM rules ORDER BY priority, id", r =>
        {
            var rule = JsonSerializer.Deserialize<TidyRule>(r.GetString(2), JsonDefaults.Options) ?? new TidyRule();
            rule.Id = r.GetInt64(0);
            rule.Priority = r.GetInt32(1);
            return rule;
        });

    public long InsertRule(TidyRule rule)
    {
        rule.Id = Insert("INSERT INTO rules(priority,json) VALUES($p,$j)", ("$p", rule.Priority), ("$j", JsonSerializer.Serialize(rule, JsonDefaults.Options)));
        return rule.Id;
    }

    public void UpdateRule(TidyRule rule) =>
        Exec("UPDATE rules SET priority=$p,json=$j WHERE id=$id", ("$p", rule.Priority), ("$j", JsonSerializer.Serialize(rule, JsonDefaults.Options)), ("$id", rule.Id));

    public void DeleteRule(long id) => Exec("DELETE FROM rules WHERE id=$id", ("$id", id));

    /// <summary>Replaces the whole rule set (used by reset-to-presets and backup import).</summary>
    public void ReplaceRules(IEnumerable<TidyRule> rules)
    {
        lock (_writeGate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            using (var del = c.CreateCommand())
            {
                del.Transaction = tx;
                del.CommandText = "DELETE FROM rules";
                del.ExecuteNonQuery();
            }
            var i = 0;
            foreach (var rule in rules)
            {
                rule.Priority = i++;
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO rules(priority,json) VALUES($p,$j); SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("$p", rule.Priority);
                rule.Id = 0;
                cmd.Parameters.AddWithValue("$j", JsonSerializer.Serialize(rule, JsonDefaults.Options));
                rule.Id = Convert.ToInt64(cmd.ExecuteScalar());
            }
            tx.Commit();
        }
    }

    // ----------------------------------------------------------------- history (IHistoryStore)

    public void SaveBatch(HistoryBatch batch)
    {
        lock (_writeGate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            using (var cmd = c.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO history_batches(created_at,source,description,is_undone) VALUES($c,$s,$d,$u); SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("$c", D(batch.CreatedAt));
                cmd.Parameters.AddWithValue("$s", (int)batch.Source);
                cmd.Parameters.AddWithValue("$d", batch.Description);
                cmd.Parameters.AddWithValue("$u", batch.IsUndone ? 1 : 0);
                batch.Id = Convert.ToInt64(cmd.ExecuteScalar());
            }
            foreach (var e in batch.Entries)
            {
                e.BatchId = batch.Id;
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO history_entries(batch_id,op,source_path,dest_path,status,message,rule_name,is_directory,box_id) " +
                                  "VALUES($b,$o,$sp,$dp,$st,$m,$r,$dir,$box); SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("$b", e.BatchId);
                cmd.Parameters.AddWithValue("$o", (int)e.Op);
                cmd.Parameters.AddWithValue("$sp", e.SourcePath);
                cmd.Parameters.AddWithValue("$dp", N(e.DestPath));
                cmd.Parameters.AddWithValue("$st", (int)e.Status);
                cmd.Parameters.AddWithValue("$m", N(e.Message));
                cmd.Parameters.AddWithValue("$r", N(e.RuleName));
                cmd.Parameters.AddWithValue("$dir", e.IsDirectory ? 1 : 0);
                cmd.Parameters.AddWithValue("$box", N(e.BoxId));
                e.Id = Convert.ToInt64(cmd.ExecuteScalar());
            }
            tx.Commit();
        }
    }

    private static HistoryEntry MapEntry(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), BatchId = r.GetInt64(1), Op = (HistoryOp)r.GetInt32(2), SourcePath = r.GetString(3),
        DestPath = r.IsDBNull(4) ? null : r.GetString(4), Status = (HistoryEntryStatus)r.GetInt32(5),
        Message = r.IsDBNull(6) ? null : r.GetString(6), RuleName = r.IsDBNull(7) ? null : r.GetString(7),
        IsDirectory = r.GetInt32(8) != 0, BoxId = r.IsDBNull(9) ? null : r.GetInt64(9),
    };

    private const string EntryCols = "id,batch_id,op,source_path,dest_path,status,message,rule_name,is_directory,box_id";

    private static HistoryBatch MapBatch(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), CreatedAt = PD(r.GetString(1)), Source = (HistorySource)r.GetInt32(2), Description = r.GetString(3), IsUndone = r.GetInt32(4) != 0,
    };

    public List<HistoryBatch> GetBatches(int limit = 200)
    {
        var batches = Query("SELECT id,created_at,source,description,is_undone FROM history_batches ORDER BY id DESC LIMIT $l", MapBatch, ("$l", limit));
        if (batches.Count == 0) return batches;
        var minId = batches.Min(b => b.Id);
        var entries = Query($"SELECT {EntryCols} FROM history_entries WHERE batch_id >= $m ORDER BY id", MapEntry, ("$m", minId));
        var lookup = entries.ToLookup(e => e.BatchId);
        foreach (var b in batches) b.Entries = lookup[b.Id].ToList();
        return batches;
    }

    public HistoryBatch? GetBatch(long batchId)
    {
        var batch = Query("SELECT id,created_at,source,description,is_undone FROM history_batches WHERE id=$id", MapBatch, ("$id", batchId)).FirstOrDefault();
        if (batch == null) return null;
        batch.Entries = Query($"SELECT {EntryCols} FROM history_entries WHERE batch_id=$id ORDER BY id", MapEntry, ("$id", batchId));
        return batch;
    }

    public HistoryEntry? GetEntry(long entryId) =>
        Query($"SELECT {EntryCols} FROM history_entries WHERE id=$id", MapEntry, ("$id", entryId)).FirstOrDefault();

    public void UpdateEntry(HistoryEntry entry) =>
        Exec("UPDATE history_entries SET status=$s,message=$m,dest_path=$d WHERE id=$id",
            ("$s", (int)entry.Status), ("$m", entry.Message), ("$d", entry.DestPath), ("$id", entry.Id));

    public void SetBatchUndone(long batchId, bool undone) =>
        Exec("UPDATE history_batches SET is_undone=$u WHERE id=$id", ("$u", undone ? 1 : 0), ("$id", batchId));

    public int ClearHistory()
    {
        Exec("DELETE FROM history_entries");
        return Exec("DELETE FROM history_batches");
    }

    /// <summary>Destinations of successful automatic/manual archive moves (for search source ③).</summary>
    public List<string> GetArchivedPaths() =>
        Query("SELECT DISTINCT dest_path FROM history_entries WHERE op IN (0,2) AND status=0 AND dest_path IS NOT NULL ORDER BY id DESC LIMIT 5000",
            r => r.GetString(0));

    // ----------------------------------------------------------------- layout snapshots

    public List<LayoutSnapshot> GetSnapshots() =>
        Query("SELECT id,name,signature,created_at,json FROM layout_snapshots ORDER BY id DESC", r => new LayoutSnapshot
        {
            Id = r.GetInt64(0), Name = r.GetString(1), MonitorSignature = r.GetString(2), CreatedAt = PD(r.GetString(3)),
            Placements = JsonSerializer.Deserialize<List<WindowPlacement>>(r.GetString(4), JsonDefaults.Options) ?? new List<WindowPlacement>(),
        });

    public long InsertSnapshot(LayoutSnapshot snapshot)
    {
        snapshot.Id = Insert("INSERT INTO layout_snapshots(name,signature,created_at,json) VALUES($n,$s,$c,$j)",
            ("$n", snapshot.Name), ("$s", snapshot.MonitorSignature), ("$c", D(snapshot.CreatedAt)),
            ("$j", JsonSerializer.Serialize(snapshot.Placements, JsonDefaults.Options)));
        return snapshot.Id;
    }

    public void DeleteSnapshot(long id) => Exec("DELETE FROM layout_snapshots WHERE id=$id", ("$id", id));

    public LayoutSnapshot? FindSnapshotForSignature(string signature) =>
        GetSnapshots().FirstOrDefault(s => s.MonitorSignature == signature);

    // ----------------------------------------------------------------- search usage

    public void RecordUsage(string key, DateTime when)
    {
        Exec("INSERT INTO search_usage(key,count,last_used) VALUES($k,1,$d) ON CONFLICT(key) DO UPDATE SET count=count+1, last_used=excluded.last_used",
            ("$k", key), ("$d", D(when)));
    }

    public Dictionary<string, UsageRecord> GetAllUsage() =>
        Query("SELECT key,count,last_used FROM search_usage", r => new UsageRecord(r.GetString(0), r.GetInt32(1), PD(r.GetString(2))))
            .ToDictionary(u => u.Key, StringComparer.OrdinalIgnoreCase);

    // ----------------------------------------------------------------- drop shelf

    public List<string> GetDropShelfPaths() => Query("SELECT path FROM drop_shelf ORDER BY added_at", r => r.GetString(0));

    public void SaveDropShelfPaths(IEnumerable<string> paths)
    {
        lock (_writeGate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            using (var del = c.CreateCommand())
            {
                del.Transaction = tx;
                del.CommandText = "DELETE FROM drop_shelf";
                del.ExecuteNonQuery();
            }
            var i = 0;
            foreach (var p in paths.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                using var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO drop_shelf(path,added_at) VALUES($p,$d)";
                cmd.Parameters.AddWithValue("$p", p);
                cmd.Parameters.AddWithValue("$d", D(DateTime.Now.AddTicks(i++)));
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    // ----------------------------------------------------------------- seeding

    /// <summary>Seeds the rule pack once (first run).</summary>
    public void EnsureDefaultRules()
    {
        if (GetValue("rules_seeded") == "1") return;
        if (GetRules().Count == 0) ReplaceRules(DefaultRulePresets.Create());
        SetValue("rules_seeded", "1");
    }

    /// <summary>Protected folder-portal paths (must never be archived by rules).</summary>
    public List<string> GetPortalPaths() =>
        GetBoxes().Where(b => b.Mode == BoxMode.FolderPortal && !string.IsNullOrWhiteSpace(b.PortalPath)).Select(b => b.PortalPath!).ToList();
}
