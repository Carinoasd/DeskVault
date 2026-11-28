namespace DeskVault.Core.Updates;

/// <summary>
/// The small helper that swaps the executable after DeskVault has exited. The script is plain ASCII and contains no
/// path at all: every path arrives in an environment variable, so folders with non-ASCII names (a Chinese user name,
/// for example) are passed to cmd.exe as Unicode and never re-encoded. Every external tool is started by its full
/// path in the Windows system folder (DV_SYS, from GetSystemDirectory), never looked up through PATH or the
/// current folder.
/// <list type="number">
/// <item>Waits (up to two minutes) until the DeskVault process has finished its guarded exit.</item>
/// <item>Re-checks the SHA-256 of the downloaded file.</item>
/// <item>Copies the old exe to a backup, copies the new exe over it and compares both byte for byte.</item>
/// <item>On any failure the backup is copied back and compared again, so the original program is never left broken;
/// if even that comparison fails nothing is started and the result says so.</item>
/// <item>Starts DeskVault again and writes "ok" or the failure reason to the result file.</item>
/// </list>
/// </summary>
public static class UpdateScript
{
    public const string FileName = "apply-update.cmd";
    public const string ResultFileName = "last-update.txt";
    /// <summary>The result when the old program could not be put back: the backup has to be copied by hand.</summary>
    public const string RollbackFailed = "failed: rollback";

    /// <summary>Environment variables the script reads.</summary>
    public static readonly IReadOnlyList<string> Variables = new[] { "DV_PID", "DV_TARGET", "DV_NEW", "DV_BACKUP", "DV_SHA256", "DV_RESULT", "DV_SYS" };

    public static string Content => string.Join("\r\n", new[]
    {
        "@echo off",
        "setlocal EnableExtensions DisableDelayedExpansion",
        "rem DeskVault updater: replaces DeskVault.exe after DeskVault has exited; restores the old file on any failure.",
        "if not defined DV_PID goto badargs",
        "if not defined DV_TARGET goto badargs",
        "if not defined DV_NEW goto badargs",
        "if not defined DV_BACKUP goto badargs",
        "if not defined DV_SHA256 goto badargs",
        "if not defined DV_RESULT goto badargs",
        "if not defined DV_SYS goto badargs",
        "if not exist \"%DV_SYS%\\certutil.exe\" goto badargs",
        "set /a DV_TRIES=0",
        ":wait",
        "\"%DV_SYS%\\tasklist.exe\" /FI \"PID eq %DV_PID%\" /NH 2>nul | \"%DV_SYS%\\find.exe\" \" %DV_PID% \" >nul",
        "if errorlevel 1 goto gone",
        "set /a DV_TRIES+=1",
        "if %DV_TRIES% GEQ 120 goto stillrunning",
        "\"%DV_SYS%\\PING.EXE\" -n 2 127.0.0.1 >nul",
        "goto wait",
        ":gone",
        "set \"DV_HASH=\"",
        // for /f runs the command through cmd /c, which strips one outer pair of quotes: hence the doubled ones.
        "for /f \"skip=1 delims=\" %%H in ('\"\"%DV_SYS%\\certutil.exe\" -hashfile \"%DV_NEW%\" SHA256\"') do if not defined DV_HASH set \"DV_HASH=%%H\"",
        "if not defined DV_HASH goto badhash",
        "set \"DV_HASH=%DV_HASH: =%\"",
        "if /I not \"%DV_HASH%\"==\"%DV_SHA256%\" goto badhash",
        "copy /Y \"%DV_TARGET%\" \"%DV_BACKUP%\" >nul || goto nobackup",
        "\"%DV_SYS%\\fc.exe\" /B \"%DV_TARGET%\" \"%DV_BACKUP%\" >nul || goto nobackup",
        "copy /Y \"%DV_NEW%\" \"%DV_TARGET%\" >nul || goto rollback",
        "\"%DV_SYS%\\fc.exe\" /B \"%DV_NEW%\" \"%DV_TARGET%\" >nul || goto rollback",
        "> \"%DV_RESULT%\" echo ok",
        "start \"\" \"%DV_TARGET%\"",
        "exit /b 0",
        ":rollback",
        "copy /Y \"%DV_BACKUP%\" \"%DV_TARGET%\" >nul",
        "\"%DV_SYS%\\fc.exe\" /B \"%DV_BACKUP%\" \"%DV_TARGET%\" >nul || goto norollback",
        "> \"%DV_RESULT%\" echo failed: copy",
        "goto restart",
        ":norollback",
        "> \"%DV_RESULT%\" echo " + RollbackFailed,
        "exit /b 3",
        ":nobackup",
        "> \"%DV_RESULT%\" echo failed: backup",
        "goto restart",
        ":badhash",
        "> \"%DV_RESULT%\" echo failed: hash",
        "goto restart",
        ":stillrunning",
        "> \"%DV_RESULT%\" echo failed: running",
        "exit /b 1",
        ":restart",
        "start \"\" \"%DV_TARGET%\"",
        "exit /b 1",
        ":badargs",
        "exit /b 2",
        "",
    });

    /// <summary>Environment for the script (all paths absolute; the hash is upper-case hex).</summary>
    /// <param name="systemDirectory">The Windows system folder (<see cref="System.Environment.SystemDirectory"/>).</param>
    public static IReadOnlyDictionary<string, string> Environment(int processId, string targetExe, string newExe, string backupExe, string sha256, string resultFile,
        string systemDirectory) =>
        new Dictionary<string, string>
        {
            ["DV_PID"] = processId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["DV_TARGET"] = targetExe,
            ["DV_NEW"] = newExe,
            ["DV_BACKUP"] = backupExe,
            ["DV_SHA256"] = sha256.ToUpperInvariant(),
            ["DV_RESULT"] = resultFile,
            ["DV_SYS"] = systemDirectory.TrimEnd('\\'),
        };

    /// <summary>Interprets the result file left by the previous update ("ok" or "failed: reason").</summary>
    public static (bool Succeeded, string Detail)? ReadResult(string resultFile)
    {
        try
        {
            if (!File.Exists(resultFile)) return null;
            var text = File.ReadAllText(resultFile).Trim();
            return (text.Equals("ok", StringComparison.OrdinalIgnoreCase), text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
