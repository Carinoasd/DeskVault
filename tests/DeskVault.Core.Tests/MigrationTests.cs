using DeskVault.Core.Models;
using DeskVault.Core.Storage;
using Microsoft.Data.Sqlite;

namespace DeskVault.Core.Tests;

/// <summary>A database written by DeskVault 1.0.x opens in 1.1 with every row kept and the new schema added.</summary>
public class MigrationTests : IDisposable
{
    private readonly Sandbox _sb = new();

    public void Dispose() => _sb.Dispose();

    internal static SqliteConnection Connect(string file)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString());
        c.Open();
        return c;
    }

    internal static void Exec(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    internal static long Scalar(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    /// <summary>A genuine 1.0.x database: the 1.0 schema, user_version 1 and one row in every table.</summary>
    internal static string CreateVersion1Database(string folder, Action<SqliteConnection>? extra = null)
    {
        var file = Path.Combine(folder, "deskvault.db");
        using var c = Connect(file);
        foreach (var sql in SchemaMigrations.V1) Exec(c, sql);
        Exec(c, "PRAGMA user_version = 1");
        Exec(c, @"INSERT INTO settings(key,value) VALUES('app','{ ""Language"": ""zh-TW"", ""Theme"": ""Dark"", ""IconSize"": 48, ""HideNativeIcons"": true, ""OnboardingCompleted"": true, ""PinnedPaths"": [""C:\\Desk\\keep.txt""] }')");
        Exec(c, "INSERT INTO settings(key,value) VALUES('rules_seeded','1')");
        Exec(c, "INSERT INTO boxes(id,name,mode,portal_path,x,y,w,h,collapsed,auto_collapse,locked,visible,active_tab_id,sort_order) VALUES(1,'工具',0,NULL,10,20,300,400,0,1,1,1,12,1)");
        Exec(c, "INSERT INTO boxes(id,name,mode,portal_path,x,y,w,h,collapsed,auto_collapse,locked,visible,active_tab_id,sort_order) VALUES(2,'專案',1,'D:\\Projects',400,20,300,200,1,0,0,1,0,2)");
        Exec(c, "INSERT INTO tabs(id,box_id,name,sort_order) VALUES(11,1,'常用',1),(12,1,'遠端 & 網管',2)");
        Exec(c, "INSERT INTO items(id,tab_id,path,alias,run_as_admin,custom_opener,custom_opener_admin,sort_order,added_at) VALUES" +
                "(101,11,'C:\\Tools\\putty.exe','PuTTY',1,NULL,0,1,'2026-01-02T03:04:05.0000000')," +
                "(102,12,'C:\\Windows\\System32\\drivers\\etc\\hosts',NULL,0,'C:\\Tools\\notepad++.exe',1,1,'2026-01-03T00:00:00.0000000')");
        Exec(c, "INSERT INTO notes(id,title,x,y,w,h,collapsed,auto_collapse,locked,visible,body,section,sort_order) VALUES(5,'待辦與續費',1,2,3,4,0,1,0,1,'memo body',2,1)");
        Exec(c, "INSERT INTO checklist(id,note_id,text,is_done,sort_order,done_at) VALUES(1,5,'Backup NAS',1,1,'2026-02-01T00:00:00.0000000')");
        Exec(c, "INSERT INTO countdowns(id,note_id,title,memo,target_date,recurrence,anchor_day,created_at,last_completed_at,is_completed,sort_order) VALUES" +
                "(1,5,'VPS','$5','2026-12-31T00:00:00.0000000',1,31,'2026-01-01T00:00:00.0000000',NULL,0,0)");
        Exec(c, @"INSERT INTO rules(id,priority,json) VALUES(1,0,'{ ""Name"": ""My rule"", ""Enabled"": true, ""CooldownDays"": 9 }')");
        Exec(c, "INSERT INTO history_batches(id,created_at,source,description,is_undone) VALUES(1,'2026-03-01T10:00:00.0000000',0,'Manual clean-up',0)");
        Exec(c, "INSERT INTO history_entries(id,batch_id,op,source_path,dest_path,status,message,rule_name,is_directory,box_id) VALUES" +
                "(1,1,0,'C:\\Desk\\a.png','D:\\Archive\\a.png',0,NULL,'Images',0,NULL)");
        Exec(c, "INSERT INTO layout_snapshots(id,name,signature,created_at,json) VALUES(1,'Home','sig','2026-03-01T10:00:00.0000000','[]')");
        Exec(c, "INSERT INTO search_usage(key,count,last_used) VALUES('C:\\Tools\\putty.exe',7,'2026-03-01T10:00:00.0000000')");
        Exec(c, "INSERT INTO drop_shelf(path,added_at) VALUES('C:\\Desk\\b.zip','2026-03-01T10:00:00.0000000')");
        extra?.Invoke(c);
        return file;
    }

    [Fact]
    public void Version1Database_IsUpgraded_WithEveryRowKept()
    {
        var file = CreateVersion1Database(_sb.Root);
        var repo = new SqliteRepository(file);

        Assert.Equal(SchemaMigrations.CurrentVersion, repo.SchemaVersion);
        Assert.Equal(3, SchemaMigrations.CurrentVersion);

        var boxes = repo.GetBoxes();
        Assert.Equal(2, boxes.Count);
        var tools = boxes[0];
        Assert.Equal(("工具", BoxMode.Virtual, 10d, 20d, 300d, 400d), (tools.Name, tools.Mode, tools.X, tools.Y, tools.Width, tools.Height));
        Assert.True(tools.AutoCollapse && tools.IsLocked && tools.IsVisible && !tools.IsCollapsed);
        Assert.Equal(12, tools.ActiveTabId);
        Assert.Equal(BoxViewMode.Grid, tools.ViewMode);
        Assert.Equal((BoxMode.FolderPortal, "D:\\Projects", true), (boxes[1].Mode, boxes[1].PortalPath, boxes[1].IsCollapsed));

        var tabs = repo.GetTabs(1);
        Assert.Equal(new[] { "常用", "遠端 & 網管" }, tabs.Select(t => t.Name));
        Assert.All(tabs, t => Assert.Equal(0, t.UnreadCount));

        var putty = repo.GetItem(101)!;
        Assert.Equal(("C:\\Tools\\putty.exe", "PuTTY", true, ShelfItemKind.Path), (putty.Path, putty.Alias, putty.RunAsAdmin, putty.Kind));
        Assert.Equal(new DateTime(2026, 1, 2, 3, 4, 5), putty.AddedAt);
        var hosts = repo.GetItem(102)!;
        Assert.Equal(("C:\\Tools\\notepad++.exe", true), (hosts.CustomOpener, hosts.CustomOpenerAsAdmin));

        var note = repo.GetNote(5)!;
        Assert.Equal(("待辦與續費", "memo body", NoteSection.Countdown, true), (note.Title, note.BodyText, note.ActiveSection, note.AutoCollapse));
        Assert.True(repo.GetChecklist(5).Single().IsDone);
        var vps = repo.GetCountdowns(5).Single();
        Assert.Equal(("VPS", "$5", Recurrence.Monthly, 31), (vps.Title, vps.Memo, vps.Recurrence, vps.AnchorDay));

        var rule = repo.GetRules().Single();
        Assert.Equal(("My rule", 9), (rule.Name, rule.CooldownDays));
        var batch = repo.GetBatches().Single();
        Assert.Equal("Manual clean-up", batch.Description);
        Assert.Equal("D:\\Archive\\a.png", batch.Entries.Single().DestPath);
        Assert.Equal("Home", repo.GetSnapshots().Single().Name);
        Assert.Equal(7, repo.GetAllUsage()["C:\\Tools\\putty.exe"].Count);
        Assert.Equal(new[] { "C:\\Desk\\b.zip" }, repo.GetDropShelfPaths());

        // 1.0.x settings keep their values; the new 1.1 switches start at their defaults, except the clipboard
        // history: 1.0.x never recorded the clipboard, so it stays off until the user turns it on.
        var s = repo.LoadSettings();
        Assert.Equal((ThemeMode.Dark, 48, true, true), (s.Theme, s.IconSize, s.HideNativeIcons, s.OnboardingCompleted));
        Assert.Equal(new[] { "C:\\Desk\\keep.txt" }, s.PinnedPaths);
        Assert.True(s.AutoIntakeEnabled && s.KeepVisibleOnShowDesktop && s.DoubleClickDesktopToggle && s.AutoCheckUpdates);
        Assert.False(s.ClipboardHistoryEnabled);
        Assert.True(new SqliteRepository(Path.Combine(_sb.Dir("fresh"), "deskvault.db")).LoadSettings().ClipboardHistoryEnabled);
        Assert.Equal((IntakeStrategy.Smart, 50), (s.AutoIntakeStrategy, s.ClipboardMaxItems));

        // The new tables exist and are empty.
        Assert.Empty(repo.GetClips());
        Assert.Empty(repo.GetWorkspaces());
    }

    [Fact]
    public void Upgrade_KeepsACopyOfTheOldDatabase_Once()
    {
        var file = CreateVersion1Database(_sb.Root);
        _ = new SqliteRepository(file);
        var backups = Directory.GetFiles(Path.Combine(_sb.Root, "backups"), "deskvault-v1-*.db");
        var copy = Assert.Single(backups);
        using (var c = Connect(copy))
        {
            Assert.Equal(1, SchemaMigrations.GetVersion(c));
            Assert.Equal(2, Scalar(c, "SELECT COUNT(*) FROM items"));
        }

        // Opening the upgraded database again neither migrates nor copies a second time.
        var again = new SqliteRepository(file);
        Assert.Single(Directory.GetFiles(Path.Combine(_sb.Root, "backups")));
        Assert.Equal(2, again.GetAllItems().Count);
    }

    [Fact]
    public void Upgrade_ToleratesAColumnThatAlreadyExists()
    {
        // A database touched by an interrupted pre-release: one 1.1 column exists, user_version is still 1.
        var file = CreateVersion1Database(_sb.Root, c => Exec(c, "ALTER TABLE boxes ADD COLUMN view_mode INTEGER NOT NULL DEFAULT 0"));
        var repo = new SqliteRepository(file);
        Assert.Equal(SchemaMigrations.CurrentVersion, repo.SchemaVersion);
        Assert.Equal(2, repo.GetBoxes().Count);
    }

    [Fact]
    public void NewColumns_RoundTrip()
    {
        var repo = new SqliteRepository(CreateVersion1Database(_sb.Root));
        repo.SetBoxViewMode(1, BoxViewMode.List);
        repo.AddTabUnread(11, 3);
        repo.InsertItem(new ShelfItem { TabId = 11, Path = VirtualItems.RecycleBin });

        var reopened = new SqliteRepository(repo.DatabasePath);
        Assert.Equal(BoxViewMode.List, reopened.GetBox(1)!.ViewMode);
        Assert.Equal(3, reopened.GetTabs(1)[0].UnreadCount);
        Assert.True(reopened.ClearTabUnread(11));
        Assert.False(reopened.ClearTabUnread(11));
        Assert.Equal(0, reopened.GetTabs(1)[0].UnreadCount);
        var bin = reopened.GetItems(11).Single(i => i.IsVirtual);
        Assert.Equal(ShelfItemKind.RecycleBin, bin.Kind);
        using var c = Connect(repo.DatabasePath);
        Assert.Equal(1, Scalar(c, "SELECT kind FROM items WHERE path='virtual://recycle-bin'"));

        // UpdateBox keeps the view mode it was given.
        var box = reopened.GetBox(1)!;
        box.Name = "Renamed";
        reopened.UpdateBox(box);
        Assert.Equal(BoxViewMode.List, reopened.GetBox(1)!.ViewMode);
    }

    [Fact]
    public void FreshDatabase_StartsAtTheCurrentVersion_WithoutABackup()
    {
        var repo = new SqliteRepository(Path.Combine(_sb.Root, "fresh", "deskvault.db"));
        Assert.Equal(SchemaMigrations.CurrentVersion, repo.SchemaVersion);
        Assert.False(Directory.Exists(Path.Combine(_sb.Root, "fresh", "backups")));
    }
}
