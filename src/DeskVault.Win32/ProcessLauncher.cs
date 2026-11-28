using System.ComponentModel;
using System.Diagnostics;
using DeskVault.Core.Infrastructure;

namespace DeskVault.Win32;

public sealed record LaunchResult(bool Success, bool Cancelled, string? Error);

/// <summary>Open / run-as-admin / custom opener / "open these files with this tool" / reveal in Explorer.</summary>
public static class ProcessLauncher
{
    private const int ERROR_CANCELLED = 1223;

    public static LaunchResult Open(string path, bool runAsAdmin = false, string? arguments = null)
    {
        var psi = new ProcessStartInfo
        {
            FileName = path,
            UseShellExecute = true,
            WorkingDirectory = WorkingDirectoryFor(path),
        };
        if (!string.IsNullOrEmpty(arguments)) psi.Arguments = arguments;
        if (runAsAdmin) psi.Verb = "runas";
        return Start(psi);
    }

    /// <summary>Opens <paramref name="file"/> with a user-chosen program (e.g. hosts with Notepad++).</summary>
    public static LaunchResult OpenWith(string opener, string file, bool runAsAdmin = false) =>
        LaunchWithFiles(opener, new[] { file }, runAsAdmin);

    /// <summary>Drops files onto a tool: the paths become its command-line arguments.</summary>
    public static LaunchResult LaunchWithFiles(string toolPath, IEnumerable<string> files, bool runAsAdmin = false)
    {
        var list = files.ToList();
        if (!CommandLine.TryBuildArguments(toolPath, list, out var arguments))
            return new LaunchResult(false, false, CoreText.Get("Msg.UnsafeArgs"));
        return Open(toolPath, runAsAdmin, arguments);
    }

    public static LaunchResult RevealInExplorer(string path)
    {
        if (Directory.Exists(path) && !File.Exists(path))
            return Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path.TrimEnd('\\')}\"") { UseShellExecute = true });
        if (File.Exists(path))
            return Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
        var parent = Path.GetDirectoryName(path);
        return parent != null && Directory.Exists(parent) ? OpenFolder(parent) : new LaunchResult(false, false, CoreText.Get("Msg.NotFound"));
    }

    public static LaunchResult OpenFolder(string folder) =>
        Start(new ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });

    private static string WorkingDirectoryFor(string path)
    {
        try
        {
            if (Directory.Exists(path)) return path;
            var dir = Path.GetDirectoryName(path);
            return dir != null && Directory.Exists(dir) ? dir : Environment.CurrentDirectory;
        }
        catch (ArgumentException)
        {
            return Environment.CurrentDirectory;
        }
    }

    private static LaunchResult Start(ProcessStartInfo psi)
    {
        try
        {
            using var _ = Process.Start(psi);
            return new LaunchResult(true, false, null);
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ERROR_CANCELLED)
        {
            return new LaunchResult(false, true, null);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or FileNotFoundException)
        {
            AppLogger.Warn("Launch failed: " + psi.FileName, ex);
            return new LaunchResult(false, false, ex.Message);
        }
    }
}
