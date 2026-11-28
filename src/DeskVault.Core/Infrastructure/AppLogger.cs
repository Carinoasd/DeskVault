using System.Text;

namespace DeskVault.Core.Infrastructure;

/// <summary>Small thread-safe rolling file logger (one file per day, 5 MB cap per file, 14 files kept).</summary>
public static class AppLogger
{
    private static readonly object Gate = new();
    private const long MaxBytes = 5 * 1024 * 1024;
    private const int KeepFiles = 14;
    private static string? _directory;

    public static string Directory
    {
        get => _directory ??= DataPaths.LogsDir;
        set => _directory = value;
    }

    public static void Info(string message) => Write("INFO", message, null);
    public static void Warn(string message, Exception? ex = null) => Write("WARN", message, ex);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    public static string CurrentFilePath(DateTime now)
    {
        var baseName = Path.Combine(Directory, $"deskvault-{now:yyyyMMdd}");
        var path = baseName + ".log";
        var index = 1;
        while (File.Exists(path) && new FileInfo(path).Length >= MaxBytes)
        {
            path = $"{baseName}_{index}.log";
            index++;
        }
        return path;
    }

    private static void Write(string level, string message, Exception? ex)
    {
        try
        {
            var now = DateTime.Now;
            var sb = new StringBuilder();
            sb.Append(now.ToString("yyyy-MM-dd HH:mm:ss.fff")).Append(" [").Append(level).Append("] ").Append(message);
            if (ex != null) sb.AppendLine().Append(ex);
            sb.AppendLine();
            lock (Gate)
            {
                System.IO.Directory.CreateDirectory(Directory);
                File.AppendAllText(CurrentFilePath(now), sb.ToString(), Encoding.UTF8);
                Prune();
            }
        }
        catch (Exception)
        {
            // Logging must never crash the application.
        }
    }

    private static void Prune()
    {
        var files = new DirectoryInfo(Directory).GetFiles("deskvault-*.log")
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .Skip(KeepFiles)
            .ToList();
        foreach (var f in files)
        {
            try { f.Delete(); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
