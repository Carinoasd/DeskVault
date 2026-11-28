using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DeskVault.Core.Backup;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;
using DeskVault.Core.Storage;

namespace DeskVault.Core.Tests;

/// <summary>.deskvault full backup: consistent snapshot, hashes, and a restore that refuses anything unsafe.</summary>
public class BackupTests : IDisposable
{
    private readonly Sandbox _sb = new();

    public void Dispose() => _sb.Dispose();

    private SqliteRepository SeededRepository(string name = "live")
    {
        var repo = new SqliteRepository(Path.Combine(_sb.Dir(name), "deskvault.db"));
        var box = new ShelfBox { Name = "Tools" };
        repo.InsertBox(box);
        var tab = new ShelfTab { BoxId = box.Id, Name = "常用" };
        repo.InsertTab(tab);
        repo.InsertItem(new ShelfItem { TabId = tab.Id, Path = @"C:\Tools\putty.exe", Alias = "PuTTY" });
        repo.InsertNote(new StickyNote { Title = "Memo", BodyText = "hello" });
        repo.AddClip(new ClipEntry { Kind = ClipKind.Text, Text = "ssh root@10.0.0.5", Hash = "t:1", IsPinned = true }, 50);
        return repo;
    }

    private string StagingRoot => _sb.Dir("staging");

    [Fact]
    public void Backup_ThenRestore_IntoAnotherDatabase()
    {
        var repo = SeededRepository();
        var clipDir = _sb.Dir("clip_cache");
        File.WriteAllBytes(Path.Combine(clipDir, "AAAA.png"), new byte[] { 1, 2, 3 });
        File.WriteAllBytes(Path.Combine(clipDir, "BBBB.png"), new byte[] { 4, 5 });
        var file = Path.Combine(_sb.Root, "full" + FullBackup.Extension);

        var manifest = FullBackup.Create(repo, file, "1.1.0", clipDir, new[] { "AAAA.png", "..\\evil.png", "missing.png" });

        Assert.Equal(("1.1.0", SchemaMigrations.CurrentVersion, FullBackup.FormatVersion), (manifest.AppVersion, manifest.SchemaVersion, manifest.FormatVersion));
        Assert.Equal(new[] { "deskvault.db", "clip_cache/AAAA.png" }, manifest.Files.Select(f => f.Path));
        using (var zip = ZipFile.OpenRead(file))
            Assert.Equal(new[] { "clip_cache/AAAA.png", "deskvault.db", "manifest.json" }, zip.Entries.Select(e => e.FullName).OrderBy(n => n, StringComparer.Ordinal));
        Assert.False(File.Exists(file + ".tmp"));

        var package = FullBackup.OpenForRestore(file, StagingRoot);
        Assert.Single(package.ClipFiles);
        Assert.Equal(new byte[] { 1, 2, 3 }, File.ReadAllBytes(package.ClipFiles[0]));

        var other = new SqliteRepository(Path.Combine(_sb.Dir("other"), "deskvault.db"));
        other.InsertBox(new ShelfBox { Name = "Will be replaced" });
        var changed = 0;
        other.ShelvesChanged += (_, _) => changed++;
        other.RestoreFrom(package.DatabaseFile);

        Assert.Equal(new[] { "Tools" }, other.GetBoxes().Select(b => b.Name));
        Assert.Equal("PuTTY", other.GetAllItems().Single().Alias);
        Assert.Equal("hello", other.GetNotes().Single().BodyText);
        Assert.True(other.GetClips().Single().IsPinned);
        Assert.True(changed > 0);
        FullBackup.TryDeleteDir(package.StagingDir);
        Assert.Empty(Directory.GetDirectories(StagingRoot));
    }

    [Fact]
    public void Restore_OfAVersion1Database_UpgradesIt()
    {
        var oldFile = MigrationTests.CreateVersion1Database(_sb.Dir("old"));
        var package = FullBackup.OpenForRestore(BuildBackup(new Dictionary<string, byte[]> { ["deskvault.db"] = File.ReadAllBytes(oldFile) }, schema: 1), StagingRoot);
        var live = new SqliteRepository(Path.Combine(_sb.Dir("live2"), "deskvault.db"));
        live.RestoreFrom(package.DatabaseFile);
        Assert.Equal(SchemaMigrations.CurrentVersion, live.SchemaVersion);
        Assert.Equal(2, live.GetBoxes().Count);
        Assert.Empty(live.GetClips());
        var s = live.LoadSettings();
        Assert.Equal(ThemeMode.Dark, s.Theme);
        Assert.False(s.ClipboardHistoryEnabled);
    }

    private static int IndexOf(byte[] data, string text) => data.AsSpan().IndexOf(Encoding.UTF8.GetBytes(text));

    private static byte[] DatabaseBytes(string backup)
    {
        using var zip = ZipFile.OpenRead(backup);
        using var s = zip.GetEntry(FullBackup.DatabaseName)!.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// The file is never trusted as a schema: triggers, views, extra tables and extra columns stay behind, only the
    /// rows of DeskVault's own tables and columns arrive.
    /// </summary>
    [Fact]
    public void Restore_TakesOnlyTheRows_NeverTheSourceSchema()
    {
        var source = Path.Combine(_sb.Root, "hostile.db");
        SeededRepository("hostile-src").BackupTo(source);
        using (var c = MigrationTests.Connect(source))
            MigrationTests.Exec(c, "CREATE TRIGGER wipe AFTER INSERT ON boxes BEGIN DELETE FROM items; END; CREATE VIEW leak AS SELECT * FROM notes; " +
                                   "CREATE TABLE extra(x TEXT); INSERT INTO extra VALUES('x'); ALTER TABLE boxes ADD COLUMN payload TEXT; UPDATE boxes SET payload='p';");

        var live = new SqliteRepository(Path.Combine(_sb.Dir("live4"), "deskvault.db"));
        live.RestoreFrom(source);

        Assert.Equal("Tools", live.GetBoxes().Single().Name);
        Assert.Equal("PuTTY", live.GetAllItems().Single().Alias);
        using (var c = MigrationTests.Connect(live.DatabasePath))
        {
            Assert.Equal(0, MigrationTests.Scalar(c, "SELECT COUNT(*) FROM sqlite_master WHERE type IN ('trigger','view') OR name='extra'"));
            Assert.Equal(0, MigrationTests.Scalar(c, "SELECT COUNT(*) FROM pragma_table_info('boxes') WHERE name='payload'"));
        }
        // The trigger would have emptied every box.
        live.InsertBox(new ShelfBox { Name = "New" });
        Assert.Single(live.GetAllItems());
        Assert.Empty(Directory.GetFiles(_sb.Root, "import-*"));
    }

    [Fact]
    public void Restore_RefusesAVirtualTable_AndKeepsTheLiveData()
    {
        var source = Path.Combine(_sb.Root, "virtual.db");
        SeededRepository("virtual-src").BackupTo(source);
        using (var c = MigrationTests.Connect(source))
            MigrationTests.Exec(c, "DROP TABLE drop_shelf; CREATE VIRTUAL TABLE drop_shelf USING fts5(path, added_at);");

        var live = SeededRepository("live5");
        live.InsertBox(new ShelfBox { Name = "Mine" });
        Assert.Throws<InvalidDataException>(() => live.RestoreFrom(source));
        Assert.Equal(new[] { "Tools", "Mine" }, live.GetBoxes().Select(b => b.Name));
        Assert.Empty(Directory.GetFiles(_sb.Root, "import-*"));
    }

    /// <summary>A backup may come from someone else: every workspace it brings is confirmed before its first launch.</summary>
    [Fact]
    public void Restore_LeavesEveryWorkspaceUnreviewed()
    {
        var src = SeededRepository("ws-src");
        src.SaveWorkspace(new WorkspaceProfile { Name = "Dev", Entries = { new WorkspaceEntry { Kind = WorkspaceEntryKind.Url, Target = "https://example.com" } } });
        src.SaveWorkspace(new WorkspaceProfile { Name = "Ops" });
        var file = Path.Combine(_sb.Root, "ws.db");
        src.BackupTo(file);

        var live = new SqliteRepository(Path.Combine(_sb.Dir("live6"), "deskvault.db"));
        live.RestoreFrom(file);
        var ids = live.GetWorkspaces().Select(w => w.Id).ToList();
        Assert.Equal(2, ids.Count);
        Assert.Equal(ids, live.LoadSettings().UnreviewedWorkspaces.OrderBy(i => i));
    }

    /// <summary>
    /// A backup made to be carried elsewhere holds the pinned snippets only, and nothing deleted earlier survives in
    /// its free pages; the emergency copy kept on this PC keeps the whole history.
    /// </summary>
    [Fact]
    public void PortableBackup_LeavesOutUnpinnedClipboardHistory_AndDeletedTraces()
    {
        var repo = SeededRepository("clips");
        repo.AddClip(new ClipEntry { Kind = ClipKind.Text, Text = "UNPINNED-SECRET-4711", Hash = "t:2" }, 50);
        var note = new StickyNote { Title = "Gone", BodyText = "DELETED-NOTE-0815" };
        repo.InsertNote(note);
        repo.DeleteNote(note.Id);
        var portable = Path.Combine(_sb.Root, "portable" + FullBackup.Extension);
        var local = Path.Combine(_sb.Root, "local" + FullBackup.Extension);
        FullBackup.Create(repo, portable, "1.1.0", _sb.Dir("cc"), Array.Empty<string>());
        FullBackup.Create(repo, local, "1.1.0", _sb.Dir("cc"), Array.Empty<string>(), includeUnpinnedClips: true);

        var portableDb = DatabaseBytes(portable);
        Assert.Equal(-1, IndexOf(portableDb, "UNPINNED-SECRET-4711"));
        Assert.Equal(-1, IndexOf(portableDb, "DELETED-NOTE-0815"));
        Assert.True(IndexOf(portableDb, "ssh root@10.0.0.5") >= 0);
        Assert.True(IndexOf(DatabaseBytes(local), "UNPINNED-SECRET-4711") >= 0);
        Assert.Equal(2, repo.GetClips().Count);
    }

    /// <summary>secure_delete: a cleared clipboard snippet does not linger in the live database file.</summary>
    [Fact]
    public void LiveDatabase_OverwritesDeletedClipboardText()
    {
        var repo = new SqliteRepository(Path.Combine(_sb.Dir("secure"), "deskvault.db"));
        repo.AddClip(new ClipEntry { Kind = ClipKind.Text, Text = "WIPE-ME-31337", Hash = "t:9" }, 50);
        repo.ClearUnpinnedClips();
        var bytes = File.ReadAllBytes(repo.DatabasePath);
        var wal = repo.DatabasePath + "-wal";
        if (File.Exists(wal)) bytes = bytes.Concat(File.ReadAllBytes(wal)).ToArray();
        Assert.Equal(-1, IndexOf(bytes, "WIPE-ME-31337"));
    }

    [Fact]
    public void DeclaredTotal_AboveTheLimit_IsRejected_BeforeAnythingIsUnpacked()
    {
        var entries = new Dictionary<string, byte[]> { ["deskvault.db"] = ValidDatabase() };
        for (var i = 0; i < 70; i++) entries[$"clip_cache/C{i:D3}.png"] = new byte[] { 1 };
        var backup = BuildBackup(entries, tamper: m =>
        {
            foreach (var f in m.Files.Where(f => f.Path.StartsWith(FullBackup.ClipFolder, StringComparison.Ordinal))) f.Size = FullBackup.MaxClipSize;
        });
        var ex = Assert.Throws<InvalidDataException>(() => FullBackup.OpenForRestore(backup, StagingRoot));
        Assert.Contains("more than allowed", ex.Message);
        Assert.Empty(Directory.GetFileSystemEntries(StagingRoot));
    }

    // ------------------------------------------------------------------ hostile archives

    /// <summary>Builds a .deskvault by hand; the manifest declares every entry except manifest.json with its real hash.</summary>
    private string BuildBackup(Dictionary<string, byte[]> entries, int format = FullBackup.FormatVersion, int schema = SchemaMigrations.CurrentVersion,
        Action<BackupManifest>? tamper = null)
    {
        var manifest = new BackupManifest { AppVersion = "1.1.0", SchemaVersion = schema, FormatVersion = format };
        foreach (var (name, data) in entries)
            manifest.Files.Add(new BackupFileEntry { Path = name, Size = data.Length, Sha256 = Convert.ToHexString(SHA256.HashData(data)) });
        tamper?.Invoke(manifest);
        var file = Path.Combine(_sb.Root, Guid.NewGuid().ToString("N") + FullBackup.Extension);
        using var zip = ZipFile.Open(file, ZipArchiveMode.Create);
        foreach (var (name, data) in entries)
        {
            using var s = zip.CreateEntry(name).Open();
            s.Write(data);
        }
        using (var m = zip.CreateEntry(FullBackup.ManifestName).Open())
            JsonSerializer.Serialize(m, manifest, JsonDefaults.Options);
        return file;
    }

    private byte[] ValidDatabase()
    {
        var repo = SeededRepository("src" + Guid.NewGuid().ToString("N"));
        var copy = Path.Combine(_sb.Root, Guid.NewGuid().ToString("N") + ".db");
        repo.BackupTo(copy);
        return File.ReadAllBytes(copy);
    }

    private void AssertRejected(string backup)
    {
        Assert.Throws<InvalidDataException>(() => FullBackup.OpenForRestore(backup, StagingRoot));
        // Nothing is left behind, inside or outside the staging folder.
        Assert.Empty(Directory.GetFileSystemEntries(StagingRoot));
        Assert.False(File.Exists(Path.Combine(_sb.Root, "evil.txt")));
        Assert.False(File.Exists(Path.Combine(_sb.Root, "evil.png")));
    }

    [Theory]
    [InlineData("../evil.txt")]
    [InlineData("../../evil.txt")]
    [InlineData("clip_cache/../../evil.png")]
    [InlineData("clip_cache/..\\..\\evil.png")]
    [InlineData("C:/evil.png")]
    [InlineData("/evil.png")]
    [InlineData("\\evil.png")]
    [InlineData("clip_cache/sub/evil.png")]
    [InlineData("clip_cache/evil.exe")]
    public void ZipSlip_AndUnexpectedNames_AreRejected(string hostile)
    {
        var backup = BuildBackup(new Dictionary<string, byte[]> { ["deskvault.db"] = ValidDatabase(), [hostile] = Encoding.UTF8.GetBytes("pwned") });
        AssertRejected(backup);
    }

    [Fact]
    public void OversizedManifest_IsRejected()
    {
        var db = ValidDatabase();
        var file = Path.Combine(_sb.Root, "bomb" + FullBackup.Extension);
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
        {
            using (var s = zip.CreateEntry(FullBackup.DatabaseName).Open()) s.Write(db);
            using var m = zip.CreateEntry(FullBackup.ManifestName).Open();
            // Whitespace compresses to almost nothing but would make the JSON reader chew through megabytes.
            m.Write(Encoding.UTF8.GetBytes(new string(' ', (int)FullBackup.MaxManifestSize + 10)));
            m.Write(Encoding.UTF8.GetBytes("{}"));
        }
        AssertRejected(file);
    }

    [Fact]
    public void UndeclaredEntry_IsRejected()
    {
        var backup = BuildBackup(new Dictionary<string, byte[]> { ["deskvault.db"] = ValidDatabase(), ["clip_cache/AAAA.png"] = new byte[] { 1 } },
            tamper: m => m.Files.RemoveAll(f => f.Path.StartsWith("clip_cache/", StringComparison.Ordinal)));
        AssertRejected(backup);
    }

    [Fact]
    public void HashMismatch_IsRejected()
    {
        var backup = BuildBackup(new Dictionary<string, byte[]> { ["deskvault.db"] = ValidDatabase() },
            tamper: m => m.Files[0].Sha256 = new string('0', 64));
        AssertRejected(backup);
    }

    [Fact]
    public void DeclaredSizeMismatch_IsRejected()
    {
        var backup = BuildBackup(new Dictionary<string, byte[]> { ["deskvault.db"] = ValidDatabase() }, tamper: m => m.Files[0].Size -= 1);
        AssertRejected(backup);
    }

    [Theory]
    [InlineData(FullBackup.FormatVersion + 1, SchemaMigrations.CurrentVersion)]
    [InlineData(0, SchemaMigrations.CurrentVersion)]
    [InlineData(FullBackup.FormatVersion, SchemaMigrations.CurrentVersion + 1)]
    [InlineData(FullBackup.FormatVersion, 0)]
    public void IncompatibleVersions_AreRejected(int format, int schema)
    {
        AssertRejected(BuildBackup(new Dictionary<string, byte[]> { ["deskvault.db"] = ValidDatabase() }, format, schema));
    }

    [Fact]
    public void SchemaDifferentFromManifest_IsRejected()
    {
        var v1 = File.ReadAllBytes(MigrationTests.CreateVersion1Database(_sb.Dir("v1")));
        AssertRejected(BuildBackup(new Dictionary<string, byte[]> { ["deskvault.db"] = v1 }, schema: SchemaMigrations.CurrentVersion));
    }

    [Fact]
    public void MissingDatabase_ForeignDatabase_AndNonZip_AreRejected()
    {
        AssertRejected(BuildBackup(new Dictionary<string, byte[]> { ["clip_cache/AAAA.png"] = new byte[] { 1 } }));

        var foreign = Path.Combine(_sb.Root, "foreign.db");
        using (var c = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = foreign, Pooling = false }.ToString()))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "CREATE TABLE other(x INTEGER); PRAGMA user_version = 2;";
            cmd.ExecuteNonQuery();
        }
        AssertRejected(BuildBackup(new Dictionary<string, byte[]> { ["deskvault.db"] = File.ReadAllBytes(foreign) }));

        var junk = Path.Combine(_sb.Root, "junk.deskvault");
        File.WriteAllText(junk, "not a zip");
        AssertRejected(junk);
    }

    /// <summary>
    /// A real backup cut short at many points is always refused with InvalidDataException and leaves nothing behind.
    /// With random bytes flipped it is refused too, unless the flip only hit ZIP metadata (a timestamp, attributes):
    /// then every unpacked file still matches its SHA-256, so altered content can never get through.
    /// </summary>
    [Fact]
    public void TruncatedOrCorruptedBackups_AreRejected_WithoutLeftovers()
    {
        var repo = SeededRepository("trunc");
        var clipDir = _sb.Dir("clip_trunc");
        File.WriteAllBytes(Path.Combine(clipDir, "CCCC.png"), Enumerable.Range(0, 3000).Select(i => (byte)(i * 7)).ToArray());
        var good = Path.Combine(_sb.Root, "good" + FullBackup.Extension);
        FullBackup.Create(repo, good, "1.1.0", clipDir, new[] { "CCCC.png" });
        var bytes = File.ReadAllBytes(good);
        var intact = FullBackup.OpenForRestore(good, StagingRoot);
        var database = File.ReadAllBytes(intact.DatabaseFile);
        var clip = File.ReadAllBytes(intact.ClipFiles.Single());
        FullBackup.TryDeleteDir(intact.StagingDir);

        var cuts = new[] { 0, 1, 4, 22, 30, 100, bytes.Length / 4, bytes.Length / 2, bytes.Length - 100, bytes.Length - 23, bytes.Length - 1 };
        foreach (var cut in cuts.Where(c => c >= 0 && c < bytes.Length).Distinct())
        {
            var file = Path.Combine(_sb.Root, $"cut{cut}{FullBackup.Extension}");
            File.WriteAllBytes(file, bytes[..cut]);
            AssertRejected(file);
        }

        var rng = new Random(3);
        var refused = 0;
        for (var i = 0; i < 60; i++)
        {
            var damaged = (byte[])bytes.Clone();
            for (var n = 0; n < 1 + i % 3; n++) damaged[rng.Next(damaged.Length)] ^= (byte)(1 + rng.Next(255));
            var file = Path.Combine(_sb.Root, $"flip{i}{FullBackup.Extension}");
            File.WriteAllBytes(file, damaged);
            try
            {
                var package = FullBackup.OpenForRestore(file, StagingRoot);
                Assert.Equal(database, File.ReadAllBytes(package.DatabaseFile));
                Assert.All(package.ClipFiles, c => Assert.Equal(clip, File.ReadAllBytes(c)));
                FullBackup.TryDeleteDir(package.StagingDir);
            }
            catch (InvalidDataException)
            {
                refused++;
            }
            Assert.Empty(Directory.GetFileSystemEntries(StagingRoot));
        }
        Assert.True(refused > 30, $"only {refused} of 60 damaged files were refused");
    }

    [Fact]
    public void RestoreFrom_RefusesAnInvalidFile_AndKeepsTheLiveData()
    {
        var live = SeededRepository("live3");
        var junk = Path.Combine(_sb.Root, "junk.db");
        File.WriteAllText(junk, "garbage");
        Assert.Throws<InvalidDataException>(() => live.RestoreFrom(junk));
        Assert.Equal("Tools", live.GetBoxes().Single().Name);
    }

    [Theory]
    [InlineData("A1B2.png", true)]
    [InlineData("clip-01_x.png", true)]
    [InlineData("..png", false)]
    [InlineData(".hidden.png", false)]
    [InlineData("a..b.png", false)]
    [InlineData("a/b.png", false)]
    [InlineData("a\\b.png", false)]
    [InlineData("a.jpg", false)]
    [InlineData("中文.png", false)]
    [InlineData("", false)]
    public void ClipNames_AreStrict(string name, bool ok) => Assert.Equal(ok, FullBackup.IsSafeClipName(name));
}
