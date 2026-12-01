namespace DeskVault.Core.Infrastructure;

/// <summary>
/// Central place for every path the application touches. Environment overrides
/// (DESKVAULT_HOME, DESKVAULT_DESKTOP, DESKVAULT_PUBLIC_DESKTOP, DESKVAULT_DOWNLOADS)
/// allow running the whole app inside a sandbox without touching the real desktop.
/// </summary>
public static class DataPaths
{
    public static string AppDataDir
    {
        get
        {
            var overridden = Environment.GetEnvironmentVariable("DESKVAULT_HOME");
            var dir = !string.IsNullOrWhiteSpace(overridden)
                ? overridden!
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DeskVault");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string DatabasePath => Path.Combine(AppDataDir, "deskvault.db");
    public static string LogsDir => Ensure(Path.Combine(AppDataDir, "logs"));
    public static string IconCacheDir => Ensure(Path.Combine(AppDataDir, "iconcache"));
    /// <summary>PNG images of clipboard history entries.</summary>
    public static string ClipCacheDir => Ensure(Path.Combine(AppDataDir, "clip_cache"));
    /// <summary>Automatic safety copies (before a schema upgrade or a restore).</summary>
    public static string BackupsDir => Ensure(Path.Combine(AppDataDir, "backups"));
    /// <summary>Verified update downloads and the update helper script.</summary>
    public static string UpdatesDir => Ensure(Path.Combine(AppDataDir, "updates"));
    /// <summary>Scratch space for temporary zips; lives inside DESKVAULT_HOME when sandboxed.</summary>
    public static string TempDir
    {
        get
        {
            var home = Environment.GetEnvironmentVariable("DESKVAULT_HOME");
            return Ensure(!string.IsNullOrWhiteSpace(home) ? Path.Combine(home!, "temp") : Path.Combine(Path.GetTempPath(), "DeskVault"));
        }
    }
    public static string DropShelfTempDir => Ensure(Path.Combine(TempDir, "DropShelf"));

    public static bool IsSandboxed => !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DESKVAULT_DESKTOP"));

    public static string UserDesktop
    {
        get
        {
            var o = Environment.GetEnvironmentVariable("DESKVAULT_DESKTOP");
            return !string.IsNullOrWhiteSpace(o) ? o! : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        }
    }

    /// <summary>Public desktop; empty when sandboxed and not explicitly overridden.</summary>
    public static string PublicDesktop
    {
        get
        {
            var o = Environment.GetEnvironmentVariable("DESKVAULT_PUBLIC_DESKTOP");
            if (!string.IsNullOrWhiteSpace(o)) return o!;
            return IsSandboxed ? "" : Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        }
    }

    /// <summary>
    /// Sandboxed runs never look at the real wallpaper: the picture named by DESKVAULT_WALLPAPER stands in for it ("" when
    /// none is named). Null outside a sandbox, where the Windows wallpaper is read.
    /// </summary>
    public static string? SandboxWallpaper => IsSandboxed ? Environment.GetEnvironmentVariable("DESKVAULT_WALLPAPER")?.Trim() ?? "" : null;

    public static string Downloads
    {
        get
        {
            var o = Environment.GetEnvironmentVariable("DESKVAULT_DOWNLOADS");
            if (!string.IsNullOrWhiteSpace(o)) return o!;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
    }

    public static string DefaultArchiveRoot
    {
        get
        {
            if (IsSandboxed) return Path.Combine(Path.GetDirectoryName(UserDesktop.TrimEnd('\\', '/')) ?? UserDesktop, "DeskVault_Archive");
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DeskVault_Archive");
        }
    }

    public static bool IsPublicDesktop(string path)
    {
        var pub = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
        return PathEquals(path, pub) || (!string.IsNullOrEmpty(PublicDesktop) && PathEquals(path, PublicDesktop));
    }

    public static bool PathEquals(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        try
        {
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return string.Equals(a.TrimEnd('\\', '/'), b.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string Ensure(string dir)
    {
        Directory.CreateDirectory(dir);
        return dir;
    }
}
