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
