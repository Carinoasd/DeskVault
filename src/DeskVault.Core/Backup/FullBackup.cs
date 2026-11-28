using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Storage;

namespace DeskVault.Core.Backup;

public sealed class BackupManifest
{
    public int FormatVersion { get; set; } = FullBackup.FormatVersion;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public string AppVersion { get; set; } = "";
    public int SchemaVersion { get; set; }
    public List<BackupFileEntry> Files { get; set; } = new();
}

public sealed class BackupFileEntry
{
    /// <summary>Entry name inside the archive ("deskvault.db", "clip_cache/x.png").</summary>
    public string Path { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public long Size { get; set; }
}

/// <summary>A validated backup unpacked into a private staging folder, ready to be applied.</summary>
public sealed record RestorePackage(BackupManifest Manifest, string StagingDir, string DatabaseFile, IReadOnlyList<string> ClipFiles);

/// <summary>
/// Single-file full backup (<c>.deskvault</c>, a standard ZIP): a consistent SQLite online backup of the whole database,
/// the images of pinned clipboard snippets and a manifest with SHA-256 hashes. Restoring validates everything
/// (structure, allowed names, Zip-Slip, sizes, hashes, versions, SQLite integrity) before a single byte is applied.
/// </summary>
public static class FullBackup
{
    public const int FormatVersion = 1;
    public const string Extension = ".deskvault";
    public const string ManifestName = "manifest.json";
    public const string DatabaseName = "deskvault.db";
    public const string ClipFolder = "clip_cache/";
    public const int MaxEntries = 2000;
    public const long MaxManifestSize = 1024 * 1024;
    public const long MaxDatabaseSize = 1024L * 1024 * 1024;
    public const long MaxClipSize = 32L * 1024 * 1024;
    public const long MaxBackupFileSize = 2L * 1024 * 1024 * 1024;
    /// <summary>Everything the manifest declares, unpacked.</summary>
    public const long MaxUnpackedSize = 2L * 1024 * 1024 * 1024;
    /// <summary>Kept free on the staging drive on top of the unpacked size.</summary>
    public const long FreeSpaceReserve = 256L * 1024 * 1024;

    /// <summary>The entry's bytes, refusing more than <paramref name="max"/> whatever its header claims.</summary>
    private static byte[] ReadAtMost(ZipArchiveEntry entry, long max)
    {
        using var input = entry.Open();
        using var ms = new MemoryStream();
        var buffer = new byte[16384];
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (ms.Length + read > max) throw new InvalidDataException("Entry is larger than allowed: " + entry.FullName);
            ms.Write(buffer, 0, read);
        }
        return ms.ToArray();
    }

    /// <summary>Writes <paramref name="outputFile"/> (replaced atomically when it already exists).</summary>
    /// <param name="clipFiles">File names inside <paramref name="clipCacheDir"/> to include (pinned snippets).</param>
    /// <param name="includeUnpinnedClips">
    /// Only for the emergency copy kept on this PC before a restore: a backup made to be carried elsewhere holds the
    /// pinned snippets only.
    /// </param>
    public static BackupManifest Create(SqliteRepository repository, string outputFile, string appVersion, string clipCacheDir, IEnumerable<string> clipFiles,
        bool includeUnpinnedClips = false)
    {
        var staging = NewStagingDir();
        var temp = outputFile + ".tmp";
        try
        {
            var db = Path.Combine(staging, DatabaseName);
            repository.BackupTo(db, includeUnpinnedClips);
            var check = SqliteRepository.InspectDatabaseFile(db);
            if (!check.IsValid) throw new InvalidDataException(check.Error);
            var manifest = new BackupManifest { CreatedAt = DateTime.Now, AppVersion = appVersion, SchemaVersion = check.SchemaVersion };
            if (File.Exists(temp)) File.Delete(temp);
            using (var zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                Add(zip, db, DatabaseName, manifest);
                foreach (var name in clipFiles.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    if (!IsSafeClipName(name)) continue;
                    var source = Path.Combine(clipCacheDir, name);
                    if (File.Exists(source) && new FileInfo(source).Length <= MaxClipSize) Add(zip, source, ClipFolder + name, manifest);
                }
                var entry = zip.CreateEntry(ManifestName, CompressionLevel.Optimal);
                using var s = entry.Open();
                JsonSerializer.Serialize(s, manifest, JsonDefaults.Options);
            }
            File.Move(temp, outputFile, overwrite: true);
            return manifest;
        }
        finally
        {
            TryDelete(temp);
            TryDeleteDir(staging);
        }
    }

    private static void Add(ZipArchive zip, string source, string name, BackupManifest manifest)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var input = File.OpenRead(source);
        using var output = entry.Open();
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            sha.AppendData(buffer, 0, read);
            output.Write(buffer, 0, read);
            total += read;
        }
        manifest.Files.Add(new BackupFileEntry { Path = name, Size = total, Sha256 = Convert.ToHexString(sha.GetHashAndReset()) });
    }

    /// <summary>
    /// Validates <paramref name="backupFile"/> completely and unpacks it into a new staging folder under
    /// <paramref name="stagingRoot"/>. Throws <see cref="InvalidDataException"/> (and leaves nothing behind) when
    /// anything is wrong.
    /// </summary>
    public static RestorePackage OpenForRestore(string backupFile, string stagingRoot)
    {
        if (!File.Exists(backupFile)) throw new InvalidDataException("Backup file not found.");
        if (new FileInfo(backupFile).Length > MaxBackupFileSize) throw new InvalidDataException("The backup file is larger than allowed.");
        var staging = Path.Combine(stagingRoot, "restore-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            using var zip = OpenZip(backupFile);
            if (zip.Entries.Count == 0 || zip.Entries.Count > MaxEntries) throw new InvalidDataException("Unexpected number of entries.");

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in zip.Entries)
            {
                if (!IsAllowedEntryName(e.FullName)) throw new InvalidDataException("Unsafe entry name: " + e.FullName);
                if (!names.Add(e.FullName)) throw new InvalidDataException("Duplicate entry: " + e.FullName);
            }

            var manifestEntry = zip.GetEntry(ManifestName) ?? throw new InvalidDataException("manifest.json is missing.");
            if (manifestEntry.Length > MaxManifestSize) throw new InvalidDataException("manifest.json is too large.");
            BackupManifest manifest;
            try
            {
                // Read at most the limit (+1 byte): a header that understates the size cannot inflate past it.
                var bytes = ReadAtMost(manifestEntry, MaxManifestSize);
                manifest = JsonSerializer.Deserialize<BackupManifest>(bytes, JsonDefaults.Options) ?? throw new InvalidDataException("manifest.json is empty.");
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException("manifest.json is not valid.", ex);
            }
            if (manifest.FormatVersion < 1 || manifest.FormatVersion > FormatVersion)
                throw new InvalidDataException($"Backup format {manifest.FormatVersion} is not supported by this version.");
            if (manifest.SchemaVersion < 1 || manifest.SchemaVersion > SchemaMigrations.CurrentVersion)
                throw new InvalidDataException($"Backup database schema {manifest.SchemaVersion} is newer than this version supports.");

            var declared = new Dictionary<string, BackupFileEntry>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in manifest.Files ?? new List<BackupFileEntry>())
            {
                if (f.Path == ManifestName || !IsAllowedEntryName(f.Path) || !declared.TryAdd(f.Path, f))
                    throw new InvalidDataException("Invalid manifest entry: " + f.Path);
                if (!IsSha256Hex(f.Sha256) || f.Size < 0 || f.Size > MaxSizeFor(f.Path)) throw new InvalidDataException("Invalid manifest entry: " + f.Path);
            }
            if (!declared.ContainsKey(DatabaseName)) throw new InvalidDataException("The backup holds no database.");
            // Every file in the archive is declared, and every declared file is in the archive.
            foreach (var name in names)
                if (name != ManifestName && !declared.ContainsKey(name)) throw new InvalidDataException("Undeclared entry: " + name);
            foreach (var name in declared.Keys)
                if (!names.Contains(name)) throw new InvalidDataException("Missing entry: " + name);
            var unpacked = declared.Values.Sum(f => f.Size);
            if (unpacked > MaxUnpackedSize) throw new InvalidDataException("The backup unpacks to more than allowed.");
            if (FreeSpace(staging) is { } free && free < unpacked + FreeSpaceReserve)
                throw new InvalidDataException("Not enough free disk space to unpack the backup.");

            var stagingFull = Path.GetFullPath(staging).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            var clips = new List<string>();
            string? database = null;
            foreach (var (name, info) in declared)
            {
                var entry = zip.GetEntry(name)!;
                if (entry.Length != info.Size) throw new InvalidDataException("Size mismatch: " + name);
                // Zip-Slip: the resolved target must stay inside the staging folder.
                var target = Path.GetFullPath(Path.Combine(stagingFull, name.Replace('/', Path.DirectorySeparatorChar)));
                if (!target.StartsWith(stagingFull, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Unsafe entry name: " + name);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                var hash = ExtractBounded(entry, target, info.Size);
                if (!string.Equals(hash, info.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Hash mismatch: " + name);
                if (name.Equals(DatabaseName, StringComparison.OrdinalIgnoreCase)) database = target;
                else clips.Add(target);
            }

            var check = SqliteRepository.InspectDatabaseFile(database!);
            if (!check.IsValid) throw new InvalidDataException(check.Error);
            if (check.SchemaVersion != manifest.SchemaVersion) throw new InvalidDataException("Database schema does not match the manifest.");
            return new RestorePackage(manifest, staging, database!, clips);
        }
        catch (Exception ex) when (ex is EndOfStreamException or ArgumentException or NotSupportedException or OverflowException
                                       or IndexOutOfRangeException or FormatException)
        {
            // A truncated or damaged archive can surface as any of these from the ZIP and deflate readers.
            TryDeleteDir(staging);
            throw new InvalidDataException("The backup file is damaged.", ex);
        }
        catch
        {
            TryDeleteDir(staging);
            throw;
        }
    }

    /// <summary>Free bytes on the drive holding <paramref name="dir"/>; null when that cannot be told (a network share).</summary>
    private static long? FreeSpace(string dir)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(dir));
            if (string.IsNullOrEmpty(root) || root.StartsWith(@"\\", StringComparison.Ordinal)) return null;
            return new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static ZipArchive OpenZip(string file)
    {
        try
        {
            return ZipFile.OpenRead(file);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException)
        {
            throw new InvalidDataException("Not a DeskVault backup (invalid ZIP).", ex);
        }
    }

    /// <summary>Copies at most <paramref name="expected"/> bytes (a lying header cannot inflate past it) and returns the SHA-256.</summary>
    private static string ExtractBounded(ZipArchiveEntry entry, string target, long expected)
    {
        using var input = entry.Open();
        using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            if (total > expected) throw new InvalidDataException("Entry is larger than declared: " + entry.FullName);
            sha.AppendData(buffer, 0, read);
            output.Write(buffer, 0, read);
        }
        if (total != expected) throw new InvalidDataException("Size mismatch: " + entry.FullName);
        return Convert.ToHexString(sha.GetHashAndReset());
    }

    /// <summary>Only "manifest.json", "deskvault.db" and "clip_cache/&lt;name&gt;.png": no folders, no backslashes, no "..", no drive or root.</summary>
    public static bool IsAllowedEntryName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        if (name is ManifestName or DatabaseName) return true;
        return name.StartsWith(ClipFolder, StringComparison.Ordinal) && IsSafeClipName(name[ClipFolder.Length..]);
    }

    /// <summary>A plain PNG file name made of letters, digits, '-', '_' and '.' (never "." or ".." or a path).</summary>
    public static bool IsSafeClipName(string? name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 128 || name.StartsWith('.')) return false;
        if (!name.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || name.Contains("..", StringComparison.Ordinal)) return false;
        return name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
    }

    private static long MaxSizeFor(string name) => name == DatabaseName ? MaxDatabaseSize : MaxClipSize;

    private static bool IsSha256Hex(string? s) => s is { Length: 64 } && s.All(char.IsAsciiHexDigit);

    public static string NewStagingDir()
    {
        var dir = Path.Combine(DataPaths.TempDir, "backup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static void TryDeleteDir(string? dir)
    {
        try
        {
            if (dir != null && Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLogger.Warn("Staging folder cleanup failed: " + dir, ex);
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            if (File.Exists(file)) File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            AppLogger.Warn("Temporary file cleanup failed: " + file, ex);
        }
    }
}
