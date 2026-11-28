using System.Runtime.CompilerServices;
using DeskVault.Core.Engine;
using DeskVault.Core.Infrastructure;

// Some tests adjust DESKVAULT_* environment overrides; run sequentially to keep them isolated.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace DeskVault.Core.Tests;

/// <summary>
/// Every test runs inside %TEMP%\DeskVault_TestSandbox. The module initializer also redirects all
/// DeskVault environment paths there, so no test can ever reach the real desktop or profile data.
/// </summary>
internal static class SandboxRoot
{
    public static readonly string Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "DeskVault_TestSandbox");

    [ModuleInitializer]
    internal static void Init()
    {
        Directory.CreateDirectory(Path);
        Environment.SetEnvironmentVariable("DESKVAULT_HOME", System.IO.Path.Combine(Path, "_home"));
        Environment.SetEnvironmentVariable("DESKVAULT_DESKTOP", System.IO.Path.Combine(Path, "_desktop"));
        Environment.SetEnvironmentVariable("DESKVAULT_PUBLIC_DESKTOP", System.IO.Path.Combine(Path, "_public_desktop"));
        Environment.SetEnvironmentVariable("DESKVAULT_DOWNLOADS", System.IO.Path.Combine(Path, "_downloads"));
        AppLogger.Directory = System.IO.Path.Combine(Path, "_logs");
        CoreText.Language = CoreText.TraditionalChinese;
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Cleanup();
    }

    /// <summary>Removes the whole sandbox when the test run ends.</summary>
    private static void Cleanup()
    {
        try
        {
            if (Directory.Exists(Path)) Directory.Delete(Path, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

public sealed class Sandbox : IDisposable
{
    public Sandbox()
    {
        Root = Path.Combine(SandboxRoot.Path, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string Dir(params string[] parts)
    {
        var p = Path.Combine(new[] { Root }.Concat(parts).ToArray());
        Directory.CreateDirectory(p);
        return p;
    }

    public string File(string relative, string content = "data", int ageDays = 0)
    {
        var p = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        System.IO.File.WriteAllText(p, content);
        if (ageDays > 0) Age(p, ageDays);
        return p;
    }

    public string Bytes(string relative, byte[] content, int ageDays = 0)
    {
        var p = Path.Combine(Root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        System.IO.File.WriteAllBytes(p, content);
        if (ageDays > 0) Age(p, ageDays);
        return p;
    }

    public static void Age(string path, int days)
    {
        var t = DateTime.Now.AddDays(-days);
        if (Directory.Exists(path))
        {
            Directory.SetCreationTime(path, t);
            Directory.SetLastWriteTime(path, t);
        }
        else
        {
            System.IO.File.SetCreationTime(path, t);
            System.IO.File.SetLastWriteTime(path, t);
        }
    }

    public void Dispose()
    {
        // Only ever removes this test's own sandbox folder.
        for (var i = 0; i < 5; i++)
        {
            try
            {
                if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
                return;
            }
            catch (IOException) { Thread.Sleep(100); }
            catch (UnauthorizedAccessException) { Thread.Sleep(100); }
        }
    }
}

/// <summary>Recycle bin stand-in that parks entries inside the sandbox so tests never touch the real bin.</summary>
public sealed class SandboxRecycleBin : IRecycleBin
{
    private readonly string _binDir;
    private readonly Dictionary<string, string> _parked = new(StringComparer.OrdinalIgnoreCase);

    public SandboxRecycleBin(string binDir)
    {
        _binDir = binDir;
        Directory.CreateDirectory(binDir);
    }

    public List<string> Recycled { get; } = new();

    public bool SendToRecycleBin(string path, out string? error)
    {
        error = null;
        var target = Path.Combine(_binDir, Guid.NewGuid().ToString("N") + "_" + Path.GetFileName(path));
        if (System.IO.File.Exists(path)) System.IO.File.Move(path, target);
        else if (Directory.Exists(path)) Directory.Move(path, target);
        else { error = "missing"; return false; }
        _parked[path] = target;
        Recycled.Add(path);
        return true;
    }

    public bool TryRestore(string originalPath)
    {
        if (!_parked.TryGetValue(originalPath, out var parked) || PathConflictResolver.Exists(originalPath)) return false;
        if (System.IO.File.Exists(parked)) System.IO.File.Move(parked, originalPath);
        else Directory.Move(parked, originalPath);
        _parked.Remove(originalPath);
        return true;
    }
}

public sealed class NeverLocked : IFileLockChecker
{
    public bool IsLocked(string path) => false;
}
