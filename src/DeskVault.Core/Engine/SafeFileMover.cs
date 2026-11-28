using DeskVault.Core.Infrastructure;

namespace DeskVault.Core.Engine;

/// <summary>
/// Moves / copies files and folders without ever overwriting. Different volumes use
/// copy-to-temp → verify size → atomic rename → remove source.
/// </summary>
public static class SafeFileMover
{
    public const string TempSuffix = ".dvtmp";

    public static bool IsSameVolume(string a, string b)
    {
        var ra = Path.GetPathRoot(Path.GetFullPath(a)) ?? "";
        var rb = Path.GetPathRoot(Path.GetFullPath(b)) ?? "";
        return string.Equals(ra.TrimEnd('\\', '/'), rb.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    }

    public static void Move(string source, string destination)
    {
        if (PathConflictResolver.Exists(destination)) throw new IOException("Destination already exists: " + destination);
        var parent = Path.GetDirectoryName(destination.TrimEnd('\\', '/'));
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);

        if (File.Exists(source))
        {
            if (IsSameVolume(source, destination)) File.Move(source, destination, overwrite: false);
            else MoveFileAcrossVolumes(source, destination);
        }
        else if (Directory.Exists(source))
        {
            if (IsSameVolume(source, destination)) Directory.Move(source, destination);
            else MoveDirectoryAcrossVolumes(source, destination);
        }
        else
        {
            throw new FileNotFoundException(CoreText.Get("Msg.NotFound"), source);
        }
    }

    public static void Copy(string source, string destination)
    {
        if (PathConflictResolver.Exists(destination)) throw new IOException("Destination already exists: " + destination);
        var parent = Path.GetDirectoryName(destination.TrimEnd('\\', '/'));
        if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
        if (File.Exists(source)) CopyFileVerified(source, destination);
        else if (Directory.Exists(source)) CopyDirectoryVerified(source, destination);
        else throw new FileNotFoundException(CoreText.Get("Msg.NotFound"), source);
    }

    internal static void MoveFileAcrossVolumes(string source, string destination)
    {
        CopyFileVerified(source, destination);
        try
        {
            var attrs = File.GetAttributes(source);
            if ((attrs & FileAttributes.ReadOnly) != 0) File.SetAttributes(source, attrs & ~FileAttributes.ReadOnly);
            File.Delete(source);
        }
        catch (Exception)
        {
            // Source could not be released: roll back the copy so nothing is duplicated.
            TryRemoveCopy(destination);
            throw;
        }
    }

    internal static void MoveDirectoryAcrossVolumes(string source, string destination)
    {
        CopyDirectoryVerified(source, destination);
        Directory.Delete(source, recursive: true);
    }

    private static void CopyFileVerified(string source, string destination)
    {
        var temp = UniqueTemp(destination);
        try
        {
            File.Copy(source, temp, overwrite: false);
            var expected = new FileInfo(source).Length;
            var actual = new FileInfo(temp).Length;
            if (expected != actual) throw new IOException(CoreText.Get("Msg.SizeMismatch"));
            File.Move(temp, destination, overwrite: false);
        }
        catch (Exception)
        {
            TryRemoveCopy(temp);
            throw;
        }
    }

    private static void CopyDirectoryVerified(string source, string destination)
    {
        var temp = UniqueTemp(destination);
        try
        {
            CopyDirectoryRecursive(source, temp);
            var (srcCount, srcBytes) = Measure(source);
            var (dstCount, dstBytes) = Measure(temp);
            if (srcCount != dstCount || srcBytes != dstBytes) throw new IOException(CoreText.Get("Msg.SizeMismatch"));
            Directory.Move(temp, destination);
        }
        catch (Exception)
        {
            TryRemoveCopy(temp);
            throw;
        }
    }

    private static void CopyDirectoryRecursive(string source, string destination)
    {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), overwrite: false);
        foreach (var dir in Directory.EnumerateDirectories(source))
            CopyDirectoryRecursive(dir, Path.Combine(destination, Path.GetFileName(dir)));
    }

    public static (int Count, long Bytes) Measure(string directory)
    {
        var count = 0;
        long bytes = 0;
        foreach (var f in new DirectoryInfo(directory).EnumerateFiles("*", SearchOption.AllDirectories))
        {
            count++;
            bytes += f.Length;
        }
        return (count, bytes);
    }

    private static string UniqueTemp(string destination)
    {
        var temp = destination + TempSuffix;
        var i = 1;
        while (PathConflictResolver.Exists(temp)) temp = destination + "." + i++ + TempSuffix;
        return temp;
    }

    /// <summary>Removes a partial copy that this class itself created (never a user file).</summary>
    private static void TryRemoveCopy(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
            else if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
