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
        var version = SchemaMigrations.GetVersion(c);
        if (version > SchemaMigrations.CurrentVersion)
            AppLogger.Warn($"Database schema {version} is newer than this version ({SchemaMigrations.CurrentVersion}); unknown columns are left untouched.");
        // A safety copy of an older database before it is upgraded (the upgrade itself only adds tables and columns).
        if (version >= 1 && version < SchemaMigrations.CurrentVersion) SaveCopyBeforeUpgrade(c, version);
        SchemaMigrations.Migrate(c);
        // 1.0.x never recorded the clipboard: for someone upgrading, clipboard history stays off until they turn it on.
        if (version == 1 && HasStoredSettings(c)) ChangeStoredSettings(c, s => s.ClipboardHistoryEnabled = false);
    }

    private static bool HasStoredSettings(SqliteConnection c)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM settings WHERE key='app'";
        return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
    }

    /// <summary>Loads the stored settings of <paramref name="c"/> (defaults when missing or unreadable), changes and saves them.</summary>
    private static void ChangeStoredSettings(SqliteConnection c, Action<AppSettings> change)
    {
        string? json;
        using (var read = c.CreateCommand())
        {
            read.CommandText = "SELECT value FROM settings WHERE key='app'";
            json = read.ExecuteScalar() as string;
        }
        AppSettings? s = null;
        if (json != null)
        {
            try { s = JsonSerializer.Deserialize<AppSettings>(json, JsonDefaults.Options); }
            catch (JsonException ex) { AppLogger.Warn("Stored settings could not be parsed; defaults used.", ex); }
        }
        s = Repaired(s);
        change(s);
        using var save = c.CreateCommand();
        save.CommandText = "INSERT INTO settings(key,value) VALUES('app',$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value";
        save.Parameters.AddWithValue("$v", JsonSerializer.Serialize(s, JsonDefaults.Options));
        save.ExecuteNonQuery();
    }

    private void SaveCopyBeforeUpgrade(SqliteConnection source, int version)
    {
        try
        {
            var dir = Path.Combine(Path.GetDirectoryName(DatabasePath) ?? ".", "backups");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"deskvault-v{version}-{DateTime.Now:yyyyMMdd-HHmmss}.db");
            using var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString());
            target.Open();
            source.BackupDatabase(target);
            AppLogger.Info($"Database v{version} saved to {file} before the upgrade to v{SchemaMigrations.CurrentVersion}.");
        }
        catch (Exception ex) when (ex is SqliteException or IOException or UnauthorizedAccessException)
        {
            AppLogger.Warn("Pre-upgrade database copy failed", ex);
        }
    }

    public string DatabasePath { get; }

    public event EventHandler? ShelvesChanged;

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        using var cmd = c.CreateCommand();
        // secure_delete: deleted clipboard snippets, notes and paths are overwritten instead of lingering in free space.
        cmd.CommandText = "PRAGMA journal_mode=WAL; PRAGMA busy_timeout=3000; PRAGMA secure_delete=ON;";
        cmd.ExecuteNonQuery();
        return c;
    }

    // ----------------------------------------------------------------- helpers

    private static string D(DateTime d) => d.ToString("o", CultureInfo.InvariantCulture);
    private static DateTime PD(string s) => DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
    private static DateTime? PDN(object v) => v is string s && s.Length > 0 ? PD(s) : null;
    private static object N(object? v) => v ?? DBNull.Value;

    // ----------------------------------------------------------------- transactions

    /// <summary>
    /// A write transaction of this repository on the current thread: its connection and transaction, the change
    /// notifications held back until it commits, and the scope it is nested in (another repository's, if any).
    /// </summary>
    private sealed class WriteScope
    {
        public WriteScope(SqliteRepository owner, SqliteConnection connection, SqliteTransaction transaction, WriteScope? outer)
        {
            Owner = owner;
            Connection = connection;
            Transaction = transaction;
            Outer = outer;
        }

        public SqliteRepository Owner { get; }
        public SqliteConnection Connection { get; }
        public SqliteTransaction Transaction { get; }
        public WriteScope? Outer { get; }
        public bool Shelves { get; set; }
        public bool Clipboard { get; set; }
        public bool Workspaces { get; set; }
        public bool Dock { get; set; }
    }

    [ThreadStatic] private static WriteScope? t_scope;

    /// <summary>This repository's transaction on the calling thread; other threads never see it.</summary>
    private WriteScope? Current
    {
        get
        {
            for (var s = t_scope; s != null; s = s.Outer)
                if (ReferenceEquals(s.Owner, this)) return s;
            return null;
        }
    }

    private long _commits;

    /// <summary>Write transactions committed through this repository (each one costs a disk sync).</summary>
    internal long CommittedTransactions => Interlocked.Read(ref _commits);

    /// <summary>
    /// Runs <paramref name="body"/> as one SQLite transaction: every read and write this repository does on this thread
    /// meanwhile shares one connection, so many rows cost one disk sync instead of one each and are stored all or
    /// nothing (an exception rolls everything back). Change notifications are raised once, after the commit. Nested
    /// calls join the outer transaction. Keep file and window work outside: other writers wait while it runs.
    /// </summary>
    public void RunInTransaction(Action body)
    {
        if (Current != null)
        {
            body();
            return;
        }
        WriteScope scope;
        lock (_writeGate)
        {
            using var c = Open();
            using var tx = c.BeginTransaction();
            scope = new WriteScope(this, c, tx, t_scope);
            t_scope = scope;
            try
            {
                body();
                tx.Commit();
                Interlocked.Increment(ref _commits);
            }
            finally
            {
                t_scope = scope.Outer;
            }
        }
        // After the commit and outside the lock: listeners reload what is now stored, once.
        if (scope.Shelves) ShelvesChanged?.Invoke(this, EventArgs.Empty);
        if (scope.Clipboard) ClipboardChanged?.Invoke(this, EventArgs.Empty);
        if (scope.Workspaces) WorkspacesChanged?.Invoke(this, EventArgs.Empty);
        if (scope.Dock) DockChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc cref="RunInTransaction(Action)"/>
    public T RunInTransaction<T>(Func<T> body)
    {
        var result = default(T)!;
        RunInTransaction(() => { result = body(); });
        return result;
    }

    private static SqliteCommand Command(SqliteConnection c, SqliteTransaction? tx, string sql, (string, object?)[] args)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, N(v));
        return cmd;
    }

    private int Exec(string sql, params (string, object?)[] args)
    {
        lock (_writeGate)
        {
            if (Current is { } scope)
            {
                using var inScope = Command(scope.Connection, scope.Transaction, sql, args);
                return inScope.ExecuteNonQuery();
            }
            using var c = Open();
            using var cmd = Command(c, null, sql, args);
            var n = cmd.ExecuteNonQuery();
            Interlocked.Increment(ref _commits);
            return n;
        }
    }

    private long Insert(string sql, params (string, object?)[] args)
    {
        lock (_writeGate)
        {
            if (Current is { } scope)
            {
                using var inScope = Command(scope.Connection, scope.Transaction, sql + "; SELECT last_insert_rowid();", args);
                return Convert.ToInt64(inScope.ExecuteScalar());
            }
            using var c = Open();
            using var cmd = Command(c, null, sql + "; SELECT last_insert_rowid();", args);
            var id = Convert.ToInt64(cmd.ExecuteScalar());
            Interlocked.Increment(ref _commits);
            return id;
        }
    }

    /// <summary>A connection with an open transaction: the current one (joined), or a new one committed afterwards.</summary>
    private void WithTransaction(Action<SqliteConnection, SqliteTransaction> body)
    {
        lock (_writeGate)
        {
            if (Current is { } scope)
            {
                body(scope.Connection, scope.Transaction);
                return;
            }
            using var c = Open();
            using var tx = c.BeginTransaction();
            body(c, tx);
            tx.Commit();
            Interlocked.Increment(ref _commits);
        }
    }

    /// <summary>Runs several statements in one transaction (e.g. renumbering a whole tab).</summary>
    private void InTransaction(Action<Func<string, (string, object?)[], int>> body) =>
        WithTransaction((c, tx) => body((sql, args) =>
        {
            using var cmd = Command(c, tx, sql, args);
            return cmd.ExecuteNonQuery();
        }));

    /// <summary>Reads on this thread's transaction when there is one (it sees the rows written so far).</summary>
    private List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params (string, object?)[] args)
    {
        if (Current is { } scope)
        {
            using var inScope = Command(scope.Connection, scope.Transaction, sql, args);
            return Read(inScope, map);
        }
        using var c = Open();
        using var cmd = Command(c, null, sql, args);
        return Read(cmd, map);
    }

    private static List<T> Read<T>(SqliteCommand cmd, Func<SqliteDataReader, T> map)
    {
        using var r = cmd.ExecuteReader();
        var list = new List<T>();
        while (r.Read()) list.Add(map(r));
        return list;
    }

    /// <summary>Inside a transaction the notification waits for the commit (and is raised once).</summary>
    private void RaiseShelvesChanged()
    {
        if (Current is { } scope) scope.Shelves = true;
        else ShelvesChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RaiseClipboardChanged()
    {
        if (Current is { } scope) scope.Clipboard = true;
        else ClipboardChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RaiseWorkspacesChanged()
    {
        if (Current is { } scope) scope.Workspaces = true;
        else WorkspacesChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RaiseDockChanged()
    {
        if (Current is { } scope) scope.Dock = true;
        else DockChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Whole-file operations (backup, restore) never run inside a transaction of this repository.</summary>
    private void NotInTransaction()
    {
        if (Current != null) throw new InvalidOperationException("Backup and restore cannot run inside a transaction.");
    }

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
        return Repaired(s);
    }

    /// <summary>Defaults for missing settings, repaired values for damaged ones, and the default archive root when none is valid.</summary>
    private static AppSettings Repaired(AppSettings? s)
    {
        var settings = (s ?? CreateDefaultSettings()).Normalize();
        if (settings.ArchiveRoot.Length == 0) settings.ArchiveRoot = DataPaths.DefaultArchiveRoot;
        return settings;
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
        IsVisible = r.GetInt32(11) != 0, ActiveTabId = r.GetInt64(12), SortOrder = r.GetInt32(13), ViewMode = (BoxViewMode)r.GetInt32(14),
    };

    private const string BoxCols = "id,name,mode,portal_path,x,y,w,h,collapsed,auto_collapse,locked,visible,active_tab_id,sort_order,view_mode";

    public List<ShelfBox> GetBoxes() => Query($"SELECT {BoxCols} FROM boxes ORDER BY sort_order, id", MapBox);

    public ShelfBox? GetBox(long id) => Query($"SELECT {BoxCols} FROM boxes WHERE id=$id", MapBox, ("$id", id)).FirstOrDefault();

    private static (string, object?)[] BoxArgs(ShelfBox b) => new (string, object?)[]
    {
        ("$name", b.Name), ("$mode", (int)b.Mode), ("$pp", b.PortalPath), ("$x", b.X), ("$y", b.Y), ("$w", b.Width), ("$h", b.Height),
        ("$c", b.IsCollapsed ? 1 : 0), ("$ac", b.AutoCollapse ? 1 : 0), ("$l", b.IsLocked ? 1 : 0), ("$v", b.IsVisible ? 1 : 0),
        ("$at", b.ActiveTabId), ("$so", b.SortOrder), ("$vm", (int)b.ViewMode), ("$id", b.Id),
    };

    /// <remarks>The next sort position is read and used in the same transaction (no two boxes get the same one).</remarks>
    public long InsertBox(ShelfBox box) => RunInTransaction(() =>
    {
        if (box.SortOrder == 0) box.SortOrder = (int)(Query("SELECT COALESCE(MAX(sort_order),0)+1 FROM boxes", r => r.GetInt64(0)).First());
        box.Id = Insert("INSERT INTO boxes(name,mode,portal_path,x,y,w,h,collapsed,auto_collapse,locked,visible,active_tab_id,sort_order,view_mode) " +
                        "VALUES($name,$mode,$pp,$x,$y,$w,$h,$c,$ac,$l,$v,$at,$so,$vm)", BoxArgs(box));
        RaiseShelvesChanged();
        return box.Id;
    });

    public void UpdateBox(ShelfBox box, bool notify = true)
    {
        Exec("UPDATE boxes SET name=$name,mode=$mode,portal_path=$pp,x=$x,y=$y,w=$w,h=$h,collapsed=$c,auto_collapse=$ac,locked=$l," +
             "visible=$v,active_tab_id=$at,sort_order=$so,view_mode=$vm WHERE id=$id", BoxArgs(box));
        if (notify) RaiseShelvesChanged();
    }

    public void UpdateBoxGeometry(long id, PixelRect bounds, bool collapsed) =>
        Exec("UPDATE boxes SET x=$x,y=$y,w=$w,h=$h,collapsed=$c WHERE id=$id",
            ("$x", bounds.X), ("$y", bounds.Y), ("$w", bounds.Width), ("$h", bounds.Height), ("$c", collapsed ? 1 : 0), ("$id", id));

    public void DeleteBox(long id) => RunInTransaction(() =>
    {
        Exec("DELETE FROM items WHERE tab_id IN (SELECT id FROM tabs WHERE box_id=$id)", ("$id", id));
        // Dock stacks showing one of its tabs go with the box.
        if (Exec("DELETE FROM dock_items WHERE kind=2 AND tab_id IN (SELECT id FROM tabs WHERE box_id=$id)", ("$id", id)) > 0) RaiseDockChanged();
        Exec("DELETE FROM tabs WHERE box_id=$id", ("$id", id));
        Exec("DELETE FROM boxes WHERE id=$id", ("$id", id));
        RaiseShelvesChanged();
    });

    private static ShelfTab MapTab(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), BoxId = r.GetInt64(1), Name = r.GetString(2), SortOrder = r.GetInt32(3), UnreadCount = r.GetInt32(4),
    };

    private const string TabCols = "id,box_id,name,sort_order,unread";

    public List<ShelfTab> GetTabs(long boxId) =>
        Query($"SELECT {TabCols} FROM tabs WHERE box_id=$b ORDER BY sort_order, id", MapTab, ("$b", boxId));

    public List<ShelfTab> GetAllTabs() => Query($"SELECT {TabCols} FROM tabs ORDER BY box_id, sort_order, id", MapTab);

    /// <summary>Badge on a tab that received entries on its own (desktop intake).</summary>
    public void AddTabUnread(long tabId, int count)
    {
        if (count <= 0) return;
        Exec("UPDATE tabs SET unread=unread+$n WHERE id=$id", ("$n", count), ("$id", tabId));
        RaiseShelvesChanged();
    }

    /// <summary>The tab was opened (or one of its items clicked): the badge goes away.</summary>
    public bool ClearTabUnread(long tabId)
    {
        var n = Exec("UPDATE tabs SET unread=0 WHERE id=$id AND unread<>0", ("$id", tabId));
        if (n > 0) RaiseShelvesChanged();
        return n > 0;
    }

    public long InsertTab(ShelfTab tab) => RunInTransaction(() =>
    {
        if (tab.SortOrder == 0)
            tab.SortOrder = (int)Query("SELECT COALESCE(MAX(sort_order),0)+1 FROM tabs WHERE box_id=$b", r => r.GetInt64(0), ("$b", tab.BoxId)).First();
        tab.Id = Insert("INSERT INTO tabs(box_id,name,sort_order) VALUES($b,$n,$s)", ("$b", tab.BoxId), ("$n", tab.Name), ("$s", tab.SortOrder));
        RaiseShelvesChanged();
        return tab.Id;
    });

    public void UpdateTab(ShelfTab tab)
    {
        Exec("UPDATE tabs SET box_id=$b,name=$n,sort_order=$s WHERE id=$id", ("$b", tab.BoxId), ("$n", tab.Name), ("$s", tab.SortOrder), ("$id", tab.Id));
        RaiseShelvesChanged();
    }

    public void DeleteTab(long id) => RunInTransaction(() =>
    {
        Exec("DELETE FROM items WHERE tab_id=$id", ("$id", id));
        Exec("DELETE FROM tabs WHERE id=$id", ("$id", id));
        if (Exec("DELETE FROM dock_items WHERE kind=2 AND tab_id=$id", ("$id", id)) > 0) RaiseDockChanged();
        RaiseShelvesChanged();
    });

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
        SortOrder = r.GetInt32(7), AddedAt = PD(r.GetString(8)), Color = ToColor(r.GetInt32(9)),
    };

    /// <summary>Unknown values (a newer version's colours) read as no colour.</summary>
    private static ItemColor ToColor(int value) => Enum.IsDefined(typeof(ItemColor), value) ? (ItemColor)value : ItemColor.None;

    private const string ItemCols = "id,tab_id,path,alias,run_as_admin,custom_opener,custom_opener_admin,sort_order,added_at,color";

    public List<ShelfItem> GetItems(long tabId) =>
        Query($"SELECT {ItemCols} FROM items WHERE tab_id=$t ORDER BY sort_order, id", MapItem, ("$t", tabId));

    public List<ShelfItem> GetAllItems() => Query($"SELECT {ItemCols} FROM items ORDER BY tab_id, sort_order, id", MapItem);

    public ShelfItem? GetItem(long id) => Query($"SELECT {ItemCols} FROM items WHERE id=$id", MapItem, ("$id", id)).FirstOrDefault();

    public bool TabContainsPath(long tabId, string path) =>
        Query("SELECT COUNT(*) FROM items WHERE tab_id=$t AND path=$p COLLATE NOCASE", r => r.GetInt64(0), ("$t", tabId), ("$p", path)).First() > 0;

    public long InsertItem(ShelfItem item, bool notify = true) => RunInTransaction(() =>
    {
        if (item.SortOrder == 0)
            item.SortOrder = (int)Query("SELECT COALESCE(MAX(sort_order),0)+1 FROM items WHERE tab_id=$t", r => r.GetInt64(0), ("$t", item.TabId)).First();
        item.Id = Insert("INSERT INTO items(tab_id,path,alias,run_as_admin,custom_opener,custom_opener_admin,sort_order,added_at,kind,color) " +
                         "VALUES($t,$p,$a,$r,$co,$coa,$s,$d,$k,$c)", ("$k", (int)item.Kind), ("$c", (int)item.Color),
            ("$t", item.TabId), ("$p", item.Path), ("$a", item.Alias), ("$r", item.RunAsAdmin ? 1 : 0), ("$co", item.CustomOpener),
            ("$coa", item.CustomOpenerAsAdmin ? 1 : 0), ("$s", item.SortOrder), ("$d", D(item.AddedAt)));
        if (notify) RaiseShelvesChanged();
        return item.Id;
    });

    public void UpdateItem(ShelfItem item)
    {
        Exec("UPDATE items SET tab_id=$t,path=$p,alias=$a,run_as_admin=$r,custom_opener=$co,custom_opener_admin=$coa,sort_order=$s,kind=$k,color=$c WHERE id=$id",
            ("$k", (int)item.Kind), ("$c", (int)item.Color),
            ("$t", item.TabId), ("$p", item.Path), ("$a", item.Alias), ("$r", item.RunAsAdmin ? 1 : 0), ("$co", item.CustomOpener),
            ("$coa", item.CustomOpenerAsAdmin ? 1 : 0), ("$s", item.SortOrder), ("$id", item.Id));
        RaiseShelvesChanged();
    }

    /// <summary>Sets the colour tag of several items (one transaction, one change notification).</summary>
    public void SetItemsColor(IReadOnlyCollection<long> ids, ItemColor color)
    {
        if (ids.Count == 0) return;
        InTransaction(run =>
        {
            foreach (var id in ids) run("UPDATE items SET color=$c WHERE id=$id", new (string, object?)[] { ("$c", (int)color), ("$id", id) });
        });
        RaiseShelvesChanged();
    }

    public void DeleteItem(long id)
    {
        Exec("DELETE FROM items WHERE id=$id", ("$id", id));
        RaiseShelvesChanged();
    }

    /// <summary>Removes several references at once (one transaction, one change notification).</summary>
    public void DeleteItems(IReadOnlyCollection<long> ids)
    {
        if (ids.Count == 0) return;
        InTransaction(run =>
        {
            foreach (var id in ids) run("DELETE FROM items WHERE id=$id", new (string, object?)[] { ("$id", id) });
        });
        RaiseShelvesChanged();
    }

    /// <summary>Moves an item reference to another tab (appended at the end); duplicates are merged.</summary>
    public void MoveItemToTab(long itemId, long tabId) => RunInTransaction(() =>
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
    });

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
    public void PlaceItems(long tabId, IReadOnlyList<long> itemIds, int gap, bool copy = false) =>
        RunInTransaction(() => PlaceItemsCore(tabId, itemIds, gap, copy));

    private void PlaceItemsCore(long tabId, IReadOnlyList<long> itemIds, int gap, bool copy)
    {
        var target = GetItems(tabId);
        var byPath = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in target) byPath.TryAdd(t.Path, t.Id);
        var placed = new List<long>();
        // A multi-selection from another tab keeps the order it had there, whatever order it was clicked in.
        var items = itemIds.Distinct().Select(GetItem).OfType<ShelfItem>()
            .OrderBy(i => i.TabId == tabId ? 0 : 1).ThenBy(i => i.TabId).ThenBy(i => i.SortOrder).ThenBy(i => i.Id).ToList();
        foreach (var item in items)
        {
            var id = item.Id;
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
                    Color = item.Color,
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
        // A multi-selection keeps its display order however it was clicked.
        WriteItemOrder(ItemOrdering.MoveBlock(target.Select(i => i.Id).ToList(), placed, gap));
        RaiseShelvesChanged();
    }

    /// <summary>
    /// Adds references at <paramref name="gap"/> of a tab (one transaction); paths already in the tab are moved there
    /// instead. Returns the number added.
    /// </summary>
    public int AddPathsToTabAt(long tabId, IReadOnlyList<string> paths, int gap) =>
        RunInTransaction(() => AddPathsToTabAtCore(tabId, paths, gap));

    private int AddPathsToTabAtCore(long tabId, IReadOnlyList<string> paths, int gap)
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

    /// <summary>Adds references to a tab (one transaction), skipping paths already present. Returns number added.</summary>
    public int AddPathsToTab(long tabId, IEnumerable<string> paths) => RunInTransaction(() =>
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
    });

    // IShelfLinker ---------------------------------------------------------

    public bool AddReference(long boxId, string path) => RunInTransaction(() =>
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
    });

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
        if (items.Count == 0) return;
        // A renamed folder can carry many references with it: one transaction for all of them.
        RunInTransaction(() =>
        {
            foreach (var item in items)
            {
                item.Path = string.Equals(item.Path, old, StringComparison.OrdinalIgnoreCase)
                    ? newPath
                    : newPath.TrimEnd('\\', '/') + item.Path[old.Length..];
                Exec("UPDATE items SET path=$p WHERE id=$id", ("$p", item.Path), ("$id", item.Id));
            }
            RaiseShelvesChanged();
        });
    }

    private static string EscapeLike(string s) => s.Replace("^", "^^").Replace("%", "^%").Replace("_", "^_");

    // ----------------------------------------------------------------- notes

    private static StickyNote MapNote(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), Title = r.GetString(1), X = r.GetDouble(2), Y = r.GetDouble(3), Width = r.GetDouble(4), Height = r.GetDouble(5),
        IsCollapsed = r.GetInt32(6) != 0, AutoCollapse = r.GetInt32(7) != 0, IsLocked = r.GetInt32(8) != 0, IsVisible = r.GetInt32(9) != 0,
        BodyText = r.GetString(10), ActiveSection = (NoteSection)r.GetInt32(11), SortOrder = r.GetInt32(12),
        Color = Enum.IsDefined(typeof(NoteColor), r.GetInt32(13)) ? (NoteColor)r.GetInt32(13) : NoteColor.None,
    };

    private const string NoteCols = "id,title,x,y,w,h,collapsed,auto_collapse,locked,visible,body,section,sort_order,color";

    public List<StickyNote> GetNotes() => Query($"SELECT {NoteCols} FROM notes ORDER BY sort_order, id", MapNote);

    public StickyNote? GetNote(long id) => Query($"SELECT {NoteCols} FROM notes WHERE id=$id", MapNote, ("$id", id)).FirstOrDefault();

    private static (string, object?)[] NoteArgs(StickyNote n) => new (string, object?)[]
    {
        ("$t", n.Title), ("$x", n.X), ("$y", n.Y), ("$w", n.Width), ("$h", n.Height), ("$c", n.IsCollapsed ? 1 : 0),
        ("$ac", n.AutoCollapse ? 1 : 0), ("$l", n.IsLocked ? 1 : 0), ("$v", n.IsVisible ? 1 : 0), ("$b", n.BodyText),
        ("$s", (int)n.ActiveSection), ("$so", n.SortOrder), ("$col", (int)n.Color), ("$id", n.Id),
    };

    public long InsertNote(StickyNote note)
    {
        note.Id = Insert("INSERT INTO notes(title,x,y,w,h,collapsed,auto_collapse,locked,visible,body,section,sort_order,color) " +
                         "VALUES($t,$x,$y,$w,$h,$c,$ac,$l,$v,$b,$s,$so,$col)", NoteArgs(note));
        return note.Id;
    }

    public void UpdateNote(StickyNote note) =>
        Exec("UPDATE notes SET title=$t,x=$x,y=$y,w=$w,h=$h,collapsed=$c,auto_collapse=$ac,locked=$l,visible=$v,body=$b,section=$s,sort_order=$so,color=$col " +
             "WHERE id=$id", NoteArgs(note));

    public void DeleteNote(long id) => RunInTransaction(() =>
    {
        Exec("DELETE FROM checklist WHERE note_id=$id", ("$id", id));
        Exec("DELETE FROM countdowns WHERE note_id=$id", ("$id", id));
        Exec("DELETE FROM notes WHERE id=$id", ("$id", id));
    });

    private static ChecklistItem MapCheck(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), NoteId = r.GetInt64(1), Text = r.GetString(2), IsDone = r.GetInt32(3) != 0, SortOrder = r.GetInt32(4),
        DoneAt = PDN(r.GetValue(5)),
    };

    public List<ChecklistItem> GetChecklist(long noteId) =>
        Query("SELECT id,note_id,text,is_done,sort_order,done_at FROM checklist WHERE note_id=$n ORDER BY sort_order, id", MapCheck, ("$n", noteId));

    public long InsertChecklistItem(ChecklistItem item) => RunInTransaction(() =>
    {
        if (item.SortOrder == 0)
            item.SortOrder = (int)Query("SELECT COALESCE(MAX(sort_order),0)+1 FROM checklist WHERE note_id=$n", r => r.GetInt64(0), ("$n", item.NoteId)).First();
        item.Id = Insert("INSERT INTO checklist(note_id,text,is_done,sort_order,done_at) VALUES($n,$t,$d,$s,$da)",
            ("$n", item.NoteId), ("$t", item.Text), ("$d", item.IsDone ? 1 : 0), ("$s", item.SortOrder), ("$da", item.DoneAt is { } d ? D(d) : null));
        return item.Id;
    });

    public void UpdateChecklistItem(ChecklistItem item) =>
        Exec("UPDATE checklist SET text=$t,is_done=$d,sort_order=$s,done_at=$da WHERE id=$id",
            ("$t", item.Text), ("$d", item.IsDone ? 1 : 0), ("$s", item.SortOrder), ("$da", item.DoneAt is { } d ? D(d) : null), ("$id", item.Id));

    public void DeleteChecklistItem(long id) => Exec("DELETE FROM checklist WHERE id=$id", ("$id", id));

    /// <summary>Writes a new order for a note's to-do items (one transaction).</summary>
    public void ReorderChecklist(IReadOnlyList<long> orderedIds)
    {
        InTransaction(run =>
        {
            for (var i = 0; i < orderedIds.Count; i++)
                run("UPDATE checklist SET sort_order=$s WHERE id=$id", new (string, object?)[] { ("$s", i + 1), ("$id", orderedIds[i]) });
        });
    }

    public int DeleteCompletedChecklist(long noteId) => Exec("DELETE FROM checklist WHERE note_id=$n AND is_done=1", ("$n", noteId));

    private static CountdownItem MapCountdown(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), NoteId = r.GetInt64(1), Title = r.GetString(2), Memo = r.IsDBNull(3) ? null : r.GetString(3),
        TargetDate = PD(r.GetString(4)), Recurrence = (Recurrence)r.GetInt32(5), AnchorDay = r.GetInt32(6), CreatedAt = PD(r.GetString(7)),
        LastCompletedAt = PDN(r.GetValue(8)), IsCompleted = r.GetInt32(9) != 0, SortOrder = r.GetInt32(10),
        WarnDays = r.GetInt32(11), AlertDays = r.GetInt32(12),
    };

    private const string CountdownCols = "id,note_id,title,memo,target_date,recurrence,anchor_day,created_at,last_completed_at,is_completed,sort_order,warn_days,alert_days";

    public List<CountdownItem> GetCountdowns(long noteId) =>
        Query($"SELECT {CountdownCols} FROM countdowns WHERE note_id=$n ORDER BY is_completed, target_date, id", MapCountdown, ("$n", noteId));

    public List<CountdownItem> GetAllCountdowns() =>
        Query($"SELECT {CountdownCols} FROM countdowns ORDER BY is_completed, target_date, id", MapCountdown);

    private static (string, object?)[] CountdownArgs(CountdownItem c) => new (string, object?)[]
    {
        ("$n", c.NoteId), ("$t", c.Title), ("$m", c.Memo), ("$td", D(c.TargetDate)), ("$r", (int)c.Recurrence), ("$a", c.AnchorDay),
        ("$ca", D(c.CreatedAt)), ("$lc", c.LastCompletedAt is { } l ? D(l) : null), ("$ic", c.IsCompleted ? 1 : 0), ("$s", c.SortOrder),
        ("$wd", Math.Max(0, c.WarnDays)), ("$ad", Math.Max(0, c.AlertDays)), ("$id", c.Id),
    };

    public long InsertCountdown(CountdownItem item)
    {
        if (item.AnchorDay == 0) item.AnchorDay = item.TargetDate.Day;
        item.Id = Insert("INSERT INTO countdowns(note_id,title,memo,target_date,recurrence,anchor_day,created_at,last_completed_at,is_completed,sort_order,warn_days,alert_days) " +
                         "VALUES($n,$t,$m,$td,$r,$a,$ca,$lc,$ic,$s,$wd,$ad)", CountdownArgs(item));
        return item.Id;
    }

    public void UpdateCountdown(CountdownItem item) =>
        Exec("UPDATE countdowns SET note_id=$n,title=$t,memo=$m,target_date=$td,recurrence=$r,anchor_day=$a,created_at=$ca,last_completed_at=$lc," +
             "is_completed=$ic,sort_order=$s,warn_days=$wd,alert_days=$ad WHERE id=$id", CountdownArgs(item));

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
    public void ReplaceRules(IEnumerable<TidyRule> rules) => WithTransaction((c, tx) =>
    {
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
    });

    // ----------------------------------------------------------------- history (IHistoryStore)

    public void SaveBatch(HistoryBatch batch) => WithTransaction((c, tx) =>
    {
        {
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
                cmd.CommandText = "INSERT INTO history_entries(batch_id,op,source_path,dest_path,status,message,rule_name,is_directory,box_id,size) " +
                                  "VALUES($b,$o,$sp,$dp,$st,$m,$r,$dir,$box,$size); SELECT last_insert_rowid();";
                cmd.Parameters.AddWithValue("$size", Math.Max(0, e.Size));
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
        }
    });

    private static HistoryEntry MapEntry(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), BatchId = r.GetInt64(1), Op = (HistoryOp)r.GetInt32(2), SourcePath = r.GetString(3),
        DestPath = r.IsDBNull(4) ? null : r.GetString(4), Status = (HistoryEntryStatus)r.GetInt32(5),
        Message = r.IsDBNull(6) ? null : r.GetString(6), RuleName = r.IsDBNull(7) ? null : r.GetString(7),
        IsDirectory = r.GetInt32(8) != 0, BoxId = r.IsDBNull(9) ? null : r.GetInt64(9), Size = r.GetInt64(10),
    };

    private const string EntryCols = "id,batch_id,op,source_path,dest_path,status,message,rule_name,is_directory,box_id,size";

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

    public int ClearHistory() => RunInTransaction(() =>
    {
        // The totals keep counting what was done before the history was cleared (stored in the same transaction).
        var totals = GetCleanupStats();
        SetValue(StatsCarryKey, string.Create(CultureInfo.InvariantCulture, $"{totals.ArchivedCount}|{totals.FreedBytes}"));
        Exec("DELETE FROM history_entries");
        return Exec("DELETE FROM history_batches");
    });

    private const string StatsCarryKey = "stats_carry";

    /// <summary>
    /// Totals for the dashboard cards: files archived by the tidy rules (manual or automatic) and the bytes they and
    /// the duplicate and large-file clean-ups took off the disk or the desktop. Undone and failed entries do not
    /// count; totals survive clearing the history.
    /// </summary>
    public CleanupStats GetCleanupStats()
    {
        var (count, bytes) = Query(
            "SELECT COUNT(CASE WHEN e.op=0 AND b.source IN (0,1) THEN 1 END), " +
            "COALESCE(SUM(CASE WHEN (e.op=0 AND b.source IN (0,1)) OR (e.op=3 AND b.source IN (3,4)) THEN e.size ELSE 0 END),0) " +
            "FROM history_entries e JOIN history_batches b ON b.id=e.batch_id WHERE e.status=0",
            r => (r.GetInt64(0), r.GetInt64(1))).First();
        if (GetValue(StatsCarryKey) is { } carry && carry.Split('|') is [var c, var b]
            && long.TryParse(c, NumberStyles.Integer, CultureInfo.InvariantCulture, out var carriedCount)
            && long.TryParse(b, NumberStyles.Integer, CultureInfo.InvariantCulture, out var carriedBytes))
        {
            count += Math.Max(0, carriedCount);
            bytes += Math.Max(0, carriedBytes);
        }
        return new CleanupStats(count, bytes);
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

    public void SaveDropShelfPaths(IEnumerable<string> paths) => WithTransaction((c, tx) =>
    {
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
    });

    // ----------------------------------------------------------------- desktop intake

    /// <summary>Every path stored in any box (virtual references excluded).</summary>
    public HashSet<string> GetAllItemPaths() =>
        Query("SELECT path FROM items", r => r.GetString(0)).Where(p => !VirtualItems.IsVirtual(p)).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Adds new desktop entries to the shelves: each goes to the tab named after its category in any visible virtual
    /// box (the first one in box order), or to a new tab of that name in the home box (the one holding the inbox tab,
    /// else the first visible virtual box). The receiving tabs get a badge. Paths already in any box are skipped.
    /// </summary>
    /// <returns>Number of entries added per tab id (empty when there is no virtual box).</returns>
    public Dictionary<long, int> IntakeIntoShelves(IReadOnlyList<Shelves.IntakeDecision> decisions) =>
        decisions.Count == 0 ? new Dictionary<long, int>() : RunInTransaction(() => IntakeIntoShelvesCore(decisions));

    private Dictionary<long, int> IntakeIntoShelvesCore(IReadOnlyList<Shelves.IntakeDecision> decisions)
    {
        var added = new Dictionary<long, int>();
        var boxes = GetBoxes().Where(b => b.IsVisible && b.Mode == BoxMode.Virtual).ToList();
        if (boxes.Count == 0) return added;
        var order = boxes.Select((b, i) => (b.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var tabs = GetAllTabs().Where(t => order.ContainsKey(t.BoxId)).OrderBy(t => order[t.BoxId]).ThenBy(t => t.SortOrder).ThenBy(t => t.Id).ToList();
        var home = Shelves.DesktopIntake.FindCategoryTab(tabs, Rules.AutoCategorizer.Inbox)?.BoxId ?? boxes[0].Id;
        var known = GetAllItemPaths();
        foreach (var d in decisions)
        {
            if (!known.Add(d.Path)) continue;
            var tab = Shelves.DesktopIntake.FindCategoryTab(tabs, d.CategoryKey);
            if (tab == null)
            {
                tab = new ShelfTab { BoxId = home, Name = CoreText.Get(d.CategoryKey) };
                tab.Id = Insert("INSERT INTO tabs(box_id,name,sort_order,unread) VALUES($b,$n,(SELECT COALESCE(MAX(sort_order),0)+1 FROM tabs WHERE box_id=$b),0)",
                    ("$b", home), ("$n", tab.Name));
                tabs.Add(tab);
            }
            InsertItem(new ShelfItem { TabId = tab.Id, Path = d.Path, AddedAt = DateTime.Now }, notify: false);
            added[tab.Id] = added.GetValueOrDefault(tab.Id) + 1;
        }
        foreach (var (tabId, n) in added) Exec("UPDATE tabs SET unread=unread+$n WHERE id=$id", ("$n", n), ("$id", tabId));
        if (added.Count > 0) RaiseShelvesChanged();
        return added;
    }

    /// <summary>Removes the references to <paramref name="path"/> from every box. Returns the number removed.</summary>
    public int RemoveReferencesEverywhere(string path)
    {
        var n = Exec("DELETE FROM items WHERE path=$p COLLATE NOCASE", ("$p", path));
        if (n > 0) RaiseShelvesChanged();
        return n;
    }

    public void SetBoxViewMode(long boxId, BoxViewMode mode)
    {
        Exec("UPDATE boxes SET view_mode=$m WHERE id=$id", ("$m", (int)mode), ("$id", boxId));
        RaiseShelvesChanged();
    }

    // ----------------------------------------------------------------- clipboard history

    public event EventHandler? ClipboardChanged;

    private static ClipEntry MapClip(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), Kind = (ClipKind)r.GetInt32(1), Text = r.IsDBNull(2) ? null : r.GetString(2), ImageFile = r.IsDBNull(3) ? null : r.GetString(3),
        ImageWidth = r.GetInt32(4), ImageHeight = r.GetInt32(5), Hash = r.GetString(6), IsPinned = r.GetInt32(7) != 0,
        CreatedAt = PD(r.GetString(8)), LastUsedAt = PD(r.GetString(9)),
    };

    private const string ClipCols = "id,kind,text,image_file,image_w,image_h,hash,pinned,created_at,last_used_at";

    /// <summary>Pinned snippets first, then the most recently used.</summary>
    public List<ClipEntry> GetClips() =>
        Query($"SELECT {ClipCols} FROM clipboard_history ORDER BY pinned DESC, last_used_at DESC, id DESC", MapClip);

    public ClipEntry? GetClip(long id) => Query($"SELECT {ClipCols} FROM clipboard_history WHERE id=$id", MapClip, ("$id", id)).FirstOrDefault();

    /// <summary>
    /// Records a clipboard entry. A repeat of an existing entry (same hash) only moves it to the top. Unpinned entries
    /// beyond <paramref name="maxUnpinned"/> are removed; the image files of removed entries are returned for deletion.
    /// </summary>
    public (ClipEntry Entry, IReadOnlyList<string> RemovedImages) AddClip(ClipEntry entry, int maxUnpinned)
    {
        var removed = new List<string>();
        ClipEntry result = entry;
        // Recording and pruning are one transaction; listeners hear about it once, after the commit.
        RunInTransaction(() =>
        {
            var existing = Query($"SELECT {ClipCols} FROM clipboard_history WHERE hash=$h ORDER BY id LIMIT 1", MapClip, ("$h", entry.Hash)).FirstOrDefault();
            if (existing != null)
            {
                existing.LastUsedAt = DateTime.Now;
                Exec("UPDATE clipboard_history SET last_used_at=$d WHERE id=$id", ("$d", D(existing.LastUsedAt)), ("$id", existing.Id));
                // The new image file is a duplicate of the stored one.
                if (entry.ImageFile != null && !string.Equals(entry.ImageFile, existing.ImageFile, StringComparison.OrdinalIgnoreCase)) removed.Add(entry.ImageFile);
                result = existing;
            }
            else
            {
                entry.Id = Insert("INSERT INTO clipboard_history(kind,text,image_file,image_w,image_h,hash,pinned,created_at,last_used_at) VALUES($k,$t,$i,$w,$hh,$h,$p,$c,$u)",
                    ("$k", (int)entry.Kind), ("$t", entry.Text), ("$i", entry.ImageFile), ("$w", entry.ImageWidth), ("$hh", entry.ImageHeight),
                    ("$h", entry.Hash), ("$p", entry.IsPinned ? 1 : 0), ("$c", D(entry.CreatedAt)), ("$u", D(entry.LastUsedAt)));
                result = entry;
            }
            removed.AddRange(PruneClips(maxUnpinned));
            RaiseClipboardChanged();
        });
        return (result, removed);
    }

    /// <summary>Keeps the newest <paramref name="maxUnpinned"/> unpinned entries; returns the image files of the removed ones.</summary>
    public IReadOnlyList<string> PruneClips(int maxUnpinned) => RunInTransaction<IReadOnlyList<string>>(() =>
    {
        var stale = Query($"SELECT {ClipCols} FROM clipboard_history WHERE pinned=0 ORDER BY last_used_at DESC, id DESC LIMIT -1 OFFSET $n", MapClip,
            ("$n", Math.Max(0, maxUnpinned)));
        if (stale.Count == 0) return Array.Empty<string>();
        foreach (var s in stale) Exec("DELETE FROM clipboard_history WHERE id=$id", ("$id", s.Id));
        RaiseClipboardChanged();
        return stale.Where(s => s.ImageFile != null).Select(s => s.ImageFile!).ToList();
    });

    public void SetClipPinned(long id, bool pinned)
    {
        Exec("UPDATE clipboard_history SET pinned=$p WHERE id=$id", ("$p", pinned ? 1 : 0), ("$id", id));
        RaiseClipboardChanged();
    }

    public void TouchClip(long id)
    {
        Exec("UPDATE clipboard_history SET last_used_at=$d WHERE id=$id", ("$d", D(DateTime.Now)), ("$id", id));
        RaiseClipboardChanged();
    }

    /// <summary>Deletes one entry; returns its image file (if any) for deletion.</summary>
    public string? DeleteClip(long id) => RunInTransaction(() =>
    {
        var clip = GetClip(id);
        if (clip == null) return null;
        Exec("DELETE FROM clipboard_history WHERE id=$id", ("$id", id));
        RaiseClipboardChanged();
        return clip.ImageFile;
    });

    /// <summary>"Clear": removes every unpinned entry (one transaction) and returns their image files.</summary>
    public IReadOnlyList<string> ClearUnpinnedClips() => RunInTransaction(() =>
    {
        var removed = PruneClips(0);
        RaiseClipboardChanged();
        return removed;
    });

    /// <summary>Image files still referenced (the clip cache keeps only these).</summary>
    public HashSet<string> GetClipImageFiles() =>
        Query("SELECT image_file FROM clipboard_history WHERE image_file IS NOT NULL", r => r.GetString(0)).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> GetPinnedClipImageFiles() =>
        Query("SELECT image_file FROM clipboard_history WHERE image_file IS NOT NULL AND pinned=1", r => r.GetString(0)).ToHashSet(StringComparer.OrdinalIgnoreCase);

    // ----------------------------------------------------------------- workspaces

    public event EventHandler? WorkspacesChanged;

    private static WorkspaceEntry MapWorkspaceEntry(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), ProfileId = r.GetInt64(1), Kind = (WorkspaceEntryKind)r.GetInt32(2), Target = r.GetString(3),
        Arguments = r.IsDBNull(4) ? null : r.GetString(4), RunAsAdmin = r.GetInt32(5) != 0, FocusExisting = r.GetInt32(6) != 0,
        Bounds = r.IsDBNull(7) || r.IsDBNull(8) || r.IsDBNull(9) || r.IsDBNull(10) ? null : new PixelRect(r.GetDouble(7), r.GetDouble(8), r.GetDouble(9), r.GetDouble(10)),
        Monitor = r.IsDBNull(11) ? null : r.GetString(11), SortOrder = r.GetInt32(12),
    };

    private const string WorkspaceEntryCols = "id,workspace_id,kind,target,arguments,run_as_admin,focus_existing,x,y,w,h,monitor,sort_order";

    public List<WorkspaceProfile> GetWorkspaces()
    {
        var profiles = Query("SELECT id,name,color,sort_order FROM workspaces ORDER BY sort_order, id", r => new WorkspaceProfile
        {
            Id = r.GetInt64(0), Name = r.GetString(1), Color = r.GetString(2), SortOrder = r.GetInt32(3),
        });
        var entries = Query($"SELECT {WorkspaceEntryCols} FROM workspace_entries ORDER BY workspace_id, sort_order, id", MapWorkspaceEntry).ToLookup(e => e.ProfileId);
        foreach (var p in profiles) p.Entries = entries[p.Id].ToList();
        return profiles;
    }

    public WorkspaceProfile? GetWorkspace(long id) => GetWorkspaces().FirstOrDefault(p => p.Id == id);

    /// <summary>Inserts or updates a profile together with its whole entry list (in one transaction).</summary>
    public long SaveWorkspace(WorkspaceProfile profile)
    {
        WithTransaction((c, tx) =>
        {
            SqliteCommand Cmd(string sql)
            {
                var cmd = c.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                return cmd;
            }
            if (profile.Id == 0)
            {
                using var ins = Cmd("INSERT INTO workspaces(name,color,sort_order) VALUES($n,$c,(SELECT COALESCE(MAX(sort_order),0)+1 FROM workspaces)); SELECT last_insert_rowid();");
                ins.Parameters.AddWithValue("$n", profile.Name);
                ins.Parameters.AddWithValue("$c", profile.Color);
                profile.Id = Convert.ToInt64(ins.ExecuteScalar());
            }
            else
            {
                using var upd = Cmd("UPDATE workspaces SET name=$n,color=$c WHERE id=$id");
                upd.Parameters.AddWithValue("$n", profile.Name);
                upd.Parameters.AddWithValue("$c", profile.Color);
                upd.Parameters.AddWithValue("$id", profile.Id);
                upd.ExecuteNonQuery();
            }
            using (var del = Cmd("DELETE FROM workspace_entries WHERE workspace_id=$id"))
            {
                del.Parameters.AddWithValue("$id", profile.Id);
                del.ExecuteNonQuery();
            }
            var order = 0;
            foreach (var e in profile.Entries)
            {
                e.ProfileId = profile.Id;
                e.SortOrder = ++order;
                using var ins = Cmd("INSERT INTO workspace_entries(workspace_id,kind,target,arguments,run_as_admin,focus_existing,x,y,w,h,monitor,sort_order) " +
                                    "VALUES($p,$k,$t,$a,$r,$f,$x,$y,$w,$h,$m,$s); SELECT last_insert_rowid();");
                ins.Parameters.AddWithValue("$p", e.ProfileId);
                ins.Parameters.AddWithValue("$k", (int)e.Kind);
                ins.Parameters.AddWithValue("$t", e.Target);
                ins.Parameters.AddWithValue("$a", N(e.Arguments));
                ins.Parameters.AddWithValue("$r", e.RunAsAdmin ? 1 : 0);
                ins.Parameters.AddWithValue("$f", e.FocusExisting ? 1 : 0);
                ins.Parameters.AddWithValue("$x", N(e.Bounds?.X));
                ins.Parameters.AddWithValue("$y", N(e.Bounds?.Y));
                ins.Parameters.AddWithValue("$w", N(e.Bounds?.Width));
                ins.Parameters.AddWithValue("$h", N(e.Bounds?.Height));
                ins.Parameters.AddWithValue("$m", N(e.Monitor));
                ins.Parameters.AddWithValue("$s", e.SortOrder);
                e.Id = Convert.ToInt64(ins.ExecuteScalar());
            }
        });
        RaiseWorkspacesChanged();
        return profile.Id;
    }

    public void DeleteWorkspace(long id)
    {
        InTransaction(run =>
        {
            run("DELETE FROM workspace_entries WHERE workspace_id=$id", new (string, object?)[] { ("$id", id) });
            run("DELETE FROM workspaces WHERE id=$id", new (string, object?)[] { ("$id", id) });
        });
        RaiseWorkspacesChanged();
    }

    public void ReorderWorkspaces(IReadOnlyList<long> orderedIds)
    {
        InTransaction(run =>
        {
            for (var i = 0; i < orderedIds.Count; i++) run("UPDATE workspaces SET sort_order=$s WHERE id=$id", new (string, object?)[] { ("$s", i + 1), ("$id", orderedIds[i]) });
        });
        RaiseWorkspacesChanged();
    }

    // ----------------------------------------------------------------- dock (1.2)

    public event EventHandler? DockChanged;

    private const string DockCols = "id,kind,path,tab_id,alias,run_as_admin,sort_order,added_at";

    private static DockItem MapDockItem(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), Kind = Enum.IsDefined((DockItemKind)r.GetInt32(1)) ? (DockItemKind)r.GetInt32(1) : DockItemKind.App,
        Path = r.GetString(2), TabId = r.GetInt64(3), Alias = r.IsDBNull(4) ? null : r.GetString(4), RunAsAdmin = r.GetInt32(5) != 0,
        SortOrder = r.GetInt32(6), AddedAt = PD(r.GetString(7)),
    };

    /// <summary>Pinned programs and stacks in dock order.</summary>
    public List<DockItem> GetDockItems() => Query($"SELECT {DockCols} FROM dock_items ORDER BY sort_order, id", MapDockItem);

    /// <summary>
    /// Adds an entry at <paramref name="index"/> among the entries of the same section (programs or stacks), or at the
    /// end of it. The entries after it move down by one in the same transaction.
    /// </summary>
    public long InsertDockItem(DockItem item, int? index = null) => RunInTransaction(() =>
    {
        var section = GetDockItems().Where(d => d.IsStack == item.IsStack).ToList();
        var at = Math.Clamp(index ?? section.Count, 0, section.Count);
        item.SortOrder = section.Count == 0 ? NextDockOrder() : at < section.Count ? section[at].SortOrder : section[^1].SortOrder + 1;
        Exec("UPDATE dock_items SET sort_order = sort_order + 1 WHERE sort_order >= $s", ("$s", item.SortOrder));
        item.Id = Insert("INSERT INTO dock_items(kind,path,tab_id,alias,run_as_admin,sort_order,added_at) VALUES($k,$p,$t,$a,$r,$s,$d)",
            ("$k", (int)item.Kind), ("$p", item.Path), ("$t", item.TabId), ("$a", item.Alias), ("$r", item.RunAsAdmin ? 1 : 0),
            ("$s", item.SortOrder), ("$d", D(item.AddedAt)));
        RaiseDockChanged();
        return item.Id;
    });

    private int NextDockOrder() => Query("SELECT COALESCE(MAX(sort_order),0)+1 FROM dock_items", r => r.GetInt32(0)).First();

    public void UpdateDockItem(DockItem item)
    {
        Exec("UPDATE dock_items SET kind=$k,path=$p,tab_id=$t,alias=$a,run_as_admin=$r WHERE id=$id",
            ("$k", (int)item.Kind), ("$p", item.Path), ("$t", item.TabId), ("$a", item.Alias), ("$r", item.RunAsAdmin ? 1 : 0), ("$id", item.Id));
        RaiseDockChanged();
    }

    public void DeleteDockItem(long id)
    {
        Exec("DELETE FROM dock_items WHERE id=$id", ("$id", id));
        RaiseDockChanged();
    }

    /// <summary>Stores a new dock order (1, 2, 3 …) for the given entries in one transaction.</summary>
    public void ReorderDockItems(IReadOnlyList<long> orderedIds)
    {
        InTransaction(run =>
        {
            for (var i = 0; i < orderedIds.Count; i++)
                run("UPDATE dock_items SET sort_order=$s WHERE id=$id", new (string, object?)[] { ("$s", i + 1), ("$id", orderedIds[i]) });
        });
        RaiseDockChanged();
    }

    /// <summary>Whether a program / folder is already pinned (path comparison ignores case).</summary>
    public bool IsPinnedToDock(string path) =>
        Query("SELECT COUNT(*) FROM dock_items WHERE kind=0 AND path=$p COLLATE NOCASE", r => r.GetInt32(0), ("$p", path)).First() > 0;

    /// <summary>
    /// Seeds the default stacks once (the first time the dock starts): <paramref name="defaults"/> are stored together
    /// with the "seeded" mark, so removing them later never brings them back.
    /// </summary>
    public bool EnsureDefaultDockItems(IEnumerable<DockItem> defaults)
    {
        if (GetValue("dock_seeded") == "1") return false;
        RunInTransaction(() =>
        {
            // Each default goes in only when its section (programs or stacks) is still empty.
            var existing = GetDockItems();
            foreach (var item in defaults)
                if (!existing.Any(d => d.IsStack == item.IsStack)) InsertDockItem(item);
            SetValue("dock_seeded", "1");
        });
        return true;
    }

    // ----------------------------------------------------------------- hot backup / restore

    public int SchemaVersion
    {
        get
        {
            using var c = Open();
            return SchemaMigrations.GetVersion(c);
        }
    }

    /// <summary>
    /// Consistent copy of the live database (SQLite online backup), safe while DeskVault keeps running. Unless
    /// <paramref name="includeUnpinnedClips"/> is set, the unpinned clipboard history is left out and the copy is
    /// vacuumed, so neither it nor anything deleted earlier survives in the file's free pages.
    /// </summary>
    public void BackupTo(string targetFile, bool includeUnpinnedClips = false)
    {
        NotInTransaction();
        if (File.Exists(targetFile)) File.Delete(targetFile);
        lock (_writeGate)
        {
            using var source = Open();
            using var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = targetFile, Pooling = false }.ToString());
            target.Open();
            source.BackupDatabase(target);
            using var cmd = target.CreateCommand();
            // The copy is a single self-contained file (no -wal / -shm next to it).
            cmd.CommandText = includeUnpinnedClips
                ? "PRAGMA journal_mode=DELETE;"
                : "PRAGMA journal_mode=DELETE; DELETE FROM clipboard_history WHERE pinned=0; VACUUM;";
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Replaces the whole live database with the data of <paramref name="sourceFile"/> (validated first: integrity,
    /// DeskVault tables, a schema no newer than this version). The file is never trusted as a schema: a fresh database
    /// gets DeskVault's own tables and only the rows of known tables and columns are copied over, so triggers, views or
    /// altered definitions inside the file never reach the live database. Every restored workspace starts unreviewed.
    /// Every listener is told to reload.
    /// </summary>
    public void RestoreFrom(string sourceFile)
    {
        NotInTransaction();
        var check = InspectDatabaseFile(sourceFile);
        if (!check.IsValid) throw new InvalidDataException(check.Error);
        var fresh = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(sourceFile)) ?? ".", "import-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            using (var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = fresh, Pooling = false }.ToString()))
            {
                c.Open();
                SchemaMigrations.Migrate(c);
                ImportRows(c, sourceFile);
                var workspaces = new List<long>();
                using (var ids = c.CreateCommand())
                {
                    ids.CommandText = "SELECT id FROM workspaces ORDER BY id";
                    using var r = ids.ExecuteReader();
                    while (r.Read()) workspaces.Add(r.GetInt64(0));
                }
                ChangeStoredSettings(c, s =>
                {
                    s.UnreviewedWorkspaces = workspaces;
                    if (check.SchemaVersion == 1) s.ClipboardHistoryEnabled = false;
                });
            }
            lock (_writeGate)
            {
                using var source = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = fresh, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
                source.Open();
                using var target = Open();
                source.BackupDatabase(target);
            }
        }
        finally
        {
            foreach (var f in new[] { fresh, fresh + "-journal" })
            {
                try { if (File.Exists(f)) File.Delete(f); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { AppLogger.Warn("Restore scratch file left behind: " + f, ex); }
            }
        }
        RaiseShelvesChanged();
        ClipboardChanged?.Invoke(this, EventArgs.Empty);
        WorkspacesChanged?.Invoke(this, EventArgs.Empty);
        DockChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Copies the rows of every DeskVault table from <paramref name="sourceFile"/> into the freshly created schema of
    /// <paramref name="fresh"/>: only columns both sides know, with trusted_schema off. A known table that is not an
    /// ordinary table in the source (a virtual table, say) makes the restore fail.
    /// </summary>
    private static void ImportRows(SqliteConnection fresh, string sourceFile)
    {
        void Run(string sql, SqliteTransaction? tx = null)
        {
            using var cmd = fresh.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }
        List<string> Column(string sql, SqliteTransaction? tx, params (string, object)[] args)
        {
            using var cmd = fresh.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            foreach (var (k, v) in args) cmd.Parameters.AddWithValue(k, v);
            using var r = cmd.ExecuteReader();
            var list = new List<string>();
            while (r.Read()) list.Add(r.IsDBNull(0) ? "" : r.GetString(0));
            return list;
        }

        Run("PRAGMA trusted_schema=OFF; PRAGMA cell_size_check=ON;");
        using (var attach = fresh.CreateCommand())
        {
            attach.CommandText = "ATTACH DATABASE $file AS src";
            attach.Parameters.AddWithValue("$file", sourceFile);
            attach.ExecuteNonQuery();
        }
        try
        {
            using var tx = fresh.BeginTransaction();
            foreach (var table in Column("SELECT name FROM main.sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite%' ORDER BY name", tx))
            {
                var definition = Column("SELECT type || ' ' || coalesce(sql,'') FROM src.sqlite_master WHERE name=$t COLLATE NOCASE", tx, ("$t", table));
                if (definition.Count == 0) continue;
                if (definition.Count != 1 || !definition[0].StartsWith("table CREATE TABLE", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Not a DeskVault database.");
                var theirs = Column($"SELECT name FROM pragma_table_info('{table}', 'src')", tx).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var shared = Column($"SELECT name FROM pragma_table_info('{table}', 'main')", tx).Where(theirs.Contains).ToList();
                if (shared.Count == 0) continue;
                var cols = string.Join(",", shared.Select(n => "\"" + n + "\""));
                Run($"INSERT INTO main.\"{table}\" ({cols}) SELECT {cols} FROM src.\"{table}\"", tx);
            }
            // Derived from the path, never taken from the file.
            Run("UPDATE items SET kind = CASE lower(path) WHEN 'virtual://recycle-bin' THEN 1 WHEN 'virtual://this-pc' THEN 2 ELSE 0 END", tx);
            tx.Commit();
        }
        finally
        {
            Run("DETACH DATABASE src");
        }
    }

    public readonly record struct DatabaseCheck(bool IsValid, int SchemaVersion, string? Error);

    /// <summary>Opens a database file read-only: SQLite integrity check, DeskVault tables present, schema not newer than this version.</summary>
    public static DatabaseCheck InspectDatabaseFile(string file)
    {
        if (!File.Exists(file)) return new DatabaseCheck(false, 0, "Database file missing.");
        try
        {
            using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            c.Open();
            var version = SchemaMigrations.GetVersion(c);
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "PRAGMA integrity_check";
                if (!string.Equals(cmd.ExecuteScalar() as string, "ok", StringComparison.OrdinalIgnoreCase))
                    return new DatabaseCheck(false, version, "Database integrity check failed.");
            }
            using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('settings','boxes','tabs','items','notes','rules')";
                if (Convert.ToInt32(cmd.ExecuteScalar()) != 6) return new DatabaseCheck(false, version, "Not a DeskVault database.");
            }
            if (version < 1 || version > SchemaMigrations.CurrentVersion)
                return new DatabaseCheck(false, version, $"Unsupported database schema version {version}.");
            return new DatabaseCheck(true, version, null);
        }
        catch (SqliteException ex)
        {
            return new DatabaseCheck(false, 0, ex.Message);
        }
    }

    // ----------------------------------------------------------------- seeding

    /// <summary>Seeds the rule pack once (first run).</summary>
    public void EnsureDefaultRules()
    {
        if (GetValue("rules_seeded") == "1") return;
        // The preset rules and the "seeded" mark are stored together.
        RunInTransaction(() =>
        {
            if (GetRules().Count == 0) ReplaceRules(DefaultRulePresets.Create());
            SetValue("rules_seeded", "1");
        });
    }

    /// <summary>Protected folder-portal paths (must never be archived by rules).</summary>
    public List<string> GetPortalPaths() =>
        GetBoxes().Where(b => b.Mode == BoxMode.FolderPortal && !string.IsNullOrWhiteSpace(b.PortalPath)).Select(b => b.PortalPath!).ToList();
}
