using Microsoft.Data.Sqlite;

namespace DeskVault.Core.Storage;

/// <summary>
/// Versioned schema upgrades tracked with PRAGMA user_version. Every step only adds tables or columns with defaults,
/// inside one transaction, so the boxes, tabs, items, notes, rules and history of an older database are kept as they are.
/// </summary>
public static class SchemaMigrations
{
    public const int CurrentVersion = 5;

    /// <summary>The 1.0.x schema (exposed so tests can build a genuine 1.0.x database).</summary>
    internal static readonly string[] V1 =
    {
        "CREATE TABLE IF NOT EXISTS settings (key TEXT PRIMARY KEY, value TEXT NOT NULL)",
        @"CREATE TABLE IF NOT EXISTS boxes (
            id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL, mode INTEGER NOT NULL DEFAULT 0, portal_path TEXT,
            x REAL NOT NULL, y REAL NOT NULL, w REAL NOT NULL, h REAL NOT NULL,
            collapsed INTEGER NOT NULL DEFAULT 0, auto_collapse INTEGER NOT NULL DEFAULT 0, locked INTEGER NOT NULL DEFAULT 0,
            visible INTEGER NOT NULL DEFAULT 1, active_tab_id INTEGER NOT NULL DEFAULT 0, sort_order INTEGER NOT NULL DEFAULT 0)",
        @"CREATE TABLE IF NOT EXISTS tabs (
            id INTEGER PRIMARY KEY AUTOINCREMENT, box_id INTEGER NOT NULL, name TEXT NOT NULL, sort_order INTEGER NOT NULL DEFAULT 0)",
        @"CREATE TABLE IF NOT EXISTS items (
            id INTEGER PRIMARY KEY AUTOINCREMENT, tab_id INTEGER NOT NULL, path TEXT NOT NULL, alias TEXT,
            run_as_admin INTEGER NOT NULL DEFAULT 0, custom_opener TEXT, custom_opener_admin INTEGER NOT NULL DEFAULT 0,
            sort_order INTEGER NOT NULL DEFAULT 0, added_at TEXT NOT NULL)",
        "CREATE INDEX IF NOT EXISTS ix_items_tab ON items(tab_id)",
        "CREATE INDEX IF NOT EXISTS ix_tabs_box ON tabs(box_id)",
        @"CREATE TABLE IF NOT EXISTS notes (
            id INTEGER PRIMARY KEY AUTOINCREMENT, title TEXT NOT NULL, x REAL NOT NULL, y REAL NOT NULL, w REAL NOT NULL, h REAL NOT NULL,
            collapsed INTEGER NOT NULL DEFAULT 0, auto_collapse INTEGER NOT NULL DEFAULT 0, locked INTEGER NOT NULL DEFAULT 0,
            visible INTEGER NOT NULL DEFAULT 1, body TEXT NOT NULL DEFAULT '', section INTEGER NOT NULL DEFAULT 0, sort_order INTEGER NOT NULL DEFAULT 0)",
        @"CREATE TABLE IF NOT EXISTS checklist (
            id INTEGER PRIMARY KEY AUTOINCREMENT, note_id INTEGER NOT NULL, text TEXT NOT NULL, is_done INTEGER NOT NULL DEFAULT 0,
            sort_order INTEGER NOT NULL DEFAULT 0, done_at TEXT)",
        @"CREATE TABLE IF NOT EXISTS countdowns (
            id INTEGER PRIMARY KEY AUTOINCREMENT, note_id INTEGER NOT NULL, title TEXT NOT NULL, memo TEXT, target_date TEXT NOT NULL,
            recurrence INTEGER NOT NULL DEFAULT 0, anchor_day INTEGER NOT NULL DEFAULT 0, created_at TEXT NOT NULL,
            last_completed_at TEXT, is_completed INTEGER NOT NULL DEFAULT 0, sort_order INTEGER NOT NULL DEFAULT 0)",
        @"CREATE TABLE IF NOT EXISTS rules (
            id INTEGER PRIMARY KEY AUTOINCREMENT, priority INTEGER NOT NULL, json TEXT NOT NULL)",
        @"CREATE TABLE IF NOT EXISTS history_batches (
            id INTEGER PRIMARY KEY AUTOINCREMENT, created_at TEXT NOT NULL, source INTEGER NOT NULL, description TEXT NOT NULL,
            is_undone INTEGER NOT NULL DEFAULT 0)",
        @"CREATE TABLE IF NOT EXISTS history_entries (
            id INTEGER PRIMARY KEY AUTOINCREMENT, batch_id INTEGER NOT NULL, op INTEGER NOT NULL, source_path TEXT NOT NULL,
            dest_path TEXT, status INTEGER NOT NULL, message TEXT, rule_name TEXT, is_directory INTEGER NOT NULL DEFAULT 0, box_id INTEGER)",
        "CREATE INDEX IF NOT EXISTS ix_entries_batch ON history_entries(batch_id)",
        @"CREATE TABLE IF NOT EXISTS layout_snapshots (
            id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL, signature TEXT NOT NULL, created_at TEXT NOT NULL, json TEXT NOT NULL)",
        @"CREATE TABLE IF NOT EXISTS search_usage (key TEXT PRIMARY KEY COLLATE NOCASE, count INTEGER NOT NULL, last_used TEXT NOT NULL)",
        @"CREATE TABLE IF NOT EXISTS drop_shelf (path TEXT PRIMARY KEY COLLATE NOCASE, added_at TEXT NOT NULL)",
    };

    /// <summary>1.1: item kind, box view mode, tab unread badge, clipboard history and workspaces.</summary>
    private static readonly (string Table, string Column, string Definition)[] V2Columns =
    {
        ("items", "kind", "INTEGER NOT NULL DEFAULT 0"),
        ("boxes", "view_mode", "INTEGER NOT NULL DEFAULT 0"),
        ("tabs", "unread", "INTEGER NOT NULL DEFAULT 0"),
    };

    private static readonly string[] V2Tables =
    {
        @"CREATE TABLE IF NOT EXISTS clipboard_history (
            id INTEGER PRIMARY KEY AUTOINCREMENT, kind INTEGER NOT NULL DEFAULT 0, text TEXT, image_file TEXT,
            image_w INTEGER NOT NULL DEFAULT 0, image_h INTEGER NOT NULL DEFAULT 0, hash TEXT NOT NULL,
            pinned INTEGER NOT NULL DEFAULT 0, created_at TEXT NOT NULL, last_used_at TEXT NOT NULL)",
        "CREATE INDEX IF NOT EXISTS ix_clip_hash ON clipboard_history(hash)",
        @"CREATE TABLE IF NOT EXISTS workspaces (
            id INTEGER PRIMARY KEY AUTOINCREMENT, name TEXT NOT NULL, color TEXT NOT NULL DEFAULT '#005FB8', sort_order INTEGER NOT NULL DEFAULT 0)",
        @"CREATE TABLE IF NOT EXISTS workspace_entries (
            id INTEGER PRIMARY KEY AUTOINCREMENT, workspace_id INTEGER NOT NULL, kind INTEGER NOT NULL DEFAULT 0, target TEXT NOT NULL,
            arguments TEXT, run_as_admin INTEGER NOT NULL DEFAULT 0, focus_existing INTEGER NOT NULL DEFAULT 1,
            x REAL, y REAL, w REAL, h REAL, monitor TEXT, sort_order INTEGER NOT NULL DEFAULT 0)",
        "CREATE INDEX IF NOT EXISTS ix_wsentries_ws ON workspace_entries(workspace_id)",
        // Items that already were virtual references (none in 1.0.x) get their kind.
        "UPDATE items SET kind = CASE lower(path) WHEN 'virtual://recycle-bin' THEN 1 WHEN 'virtual://this-pc' THEN 2 ELSE 0 END",
    };

    /// <summary>1.1 (later in the cycle): colour tags on shelf items.</summary>
    private static readonly (string Table, string Column, string Definition)[] V3Columns =
    {
        ("items", "color", "INTEGER NOT NULL DEFAULT 0"),
    };

    /// <summary>1.1: note colour strips, per-countdown warning days, file sizes in the history (statistics).</summary>
    private static readonly (string Table, string Column, string Definition)[] V4Columns =
    {
        ("notes", "color", "INTEGER NOT NULL DEFAULT 0"),
        ("countdowns", "warn_days", "INTEGER NOT NULL DEFAULT 0"),
        ("countdowns", "alert_days", "INTEGER NOT NULL DEFAULT 0"),
        ("history_entries", "size", "INTEGER NOT NULL DEFAULT 0"),
    };

    /// <summary>1.2: the floating dock's pinned programs and stacks, in dock order.</summary>
    private static readonly string[] V5Tables =
    {
        @"CREATE TABLE IF NOT EXISTS dock_items (
            id INTEGER PRIMARY KEY AUTOINCREMENT, kind INTEGER NOT NULL DEFAULT 0, path TEXT NOT NULL DEFAULT '', tab_id INTEGER NOT NULL DEFAULT 0,
            alias TEXT, run_as_admin INTEGER NOT NULL DEFAULT 0, sort_order INTEGER NOT NULL DEFAULT 0, added_at TEXT NOT NULL)",
    };

    public static int GetVersion(SqliteConnection connection)
    {
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "PRAGMA user_version";
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public static void Migrate(SqliteConnection connection)
    {
        var version = GetVersion(connection);
        if (version >= CurrentVersion) return;
        using var tx = connection.BeginTransaction();
        void Run(string sql)
        {
            using var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
        }
        if (version < 1)
            foreach (var sql in V1) Run(sql);
        if (version < 2)
        {
            foreach (var (table, column, definition) in V2Columns)
                if (!HasColumn(connection, tx, table, column)) Run($"ALTER TABLE {table} ADD COLUMN {column} {definition}");
            foreach (var sql in V2Tables) Run(sql);
        }
        if (version < 3)
        {
            foreach (var (table, column, definition) in V3Columns)
                if (!HasColumn(connection, tx, table, column)) Run($"ALTER TABLE {table} ADD COLUMN {column} {definition}");
        }
        if (version < 4)
        {
            foreach (var (table, column, definition) in V4Columns)
                if (!HasColumn(connection, tx, table, column)) Run($"ALTER TABLE {table} ADD COLUMN {column} {definition}");
        }
        if (version < 5)
            foreach (var sql in V5Tables) Run(sql);
        Run($"PRAGMA user_version = {CurrentVersion}");
        tx.Commit();
    }

    private static bool HasColumn(SqliteConnection connection, SqliteTransaction tx, string table, string column)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"PRAGMA table_info({table})";
        using var r = cmd.ExecuteReader();
        while (r.Read())
            if (string.Equals(r.GetString(1), column, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }
}
