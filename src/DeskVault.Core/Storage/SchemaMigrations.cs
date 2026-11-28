using Microsoft.Data.Sqlite;

namespace DeskVault.Core.Storage;

/// <summary>Versioned schema upgrades tracked with PRAGMA user_version.</summary>
public static class SchemaMigrations
{
    public const int CurrentVersion = 1;

    private static readonly string[] V1 =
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
        if (version < 1)
        {
            foreach (var sql in V1)
            {
                using var cmd = connection.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                cmd.ExecuteNonQuery();
            }
        }
        using (var cmd = connection.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = $"PRAGMA user_version = {CurrentVersion}";
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
    }
}
