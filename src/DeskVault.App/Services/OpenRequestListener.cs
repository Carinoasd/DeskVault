using System.IO;
using System.IO.Pipes;
using System.Text;
using DeskVault.Core.Backup;
using DeskVault.Core.Infrastructure;

namespace DeskVault.App.Services;

/// <summary>
/// Lets a second DeskVault hand something to the running one: a .deskvault file (a double-click with the file
/// association, or a file dropped on the exe) or a <c>--cmd</c> command. A named pipe that only the current user can
/// open (PipeOptions.CurrentUserOnly, also checked by the sending side), one short UTF-8 message per connection, read
/// with a size and time limit. A command is checked against the <see cref="RemoteCommand"/> whitelist again; anything
/// else is checked like a launch argument before the usual restore confirmation. Released on every kind of exit, like
/// the hooks.
/// </summary>
public sealed class OpenRequestListener : IDisposable
{
    private const int MaxMessageBytes = 8192;
    private readonly string _name;
    private readonly Action<string> _onBackupFile;
    private readonly Action<RemoteCommand> _onCommand;
    private readonly CancellationTokenSource _cts = new();
    private IDisposable? _exitToken;

    public OpenRequestListener(string name, Action<string> onBackupFile, Action<RemoteCommand> onCommand)
    {
        _name = name;
        _onBackupFile = onBackupFile;
        _onCommand = onCommand;
    }

    /// <summary>Per user and per session (like the single-instance mutex), plus the sandbox suffix.</summary>
    public static string PipeName(string suffix)
    {
        var sid = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value ?? Environment.UserName;
        var user = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(sid)))[..12];
        return $"DeskVault.Open.{user}.{System.Diagnostics.Process.GetCurrentProcess().SessionId}{suffix}";
    }

    public void Start()
    {
        _exitToken = ExitResources.Shared.Register("Named pipe (open .deskvault, --cmd)", () => _cts.Cancel());
        _ = Task.Run(ListenAsync);
    }

    private async Task ListenAsync()
    {
        var failures = 0;
        while (!_cts.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(_name, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(_cts.Token).ConfigureAwait(false);
                failures = 0;
                var text = await ReadMessageAsync(server).ConfigureAwait(false);
                if (RemoteCommand.IsMessage(text))
                {
                    // Never treated as a path: a command off the whitelist is dropped.
                    if (RemoteCommand.TryParseMessage(text, out var command)) _onCommand(command);
                    else AppLogger.Warn("Ignored a command that is not on the --cmd list.");
                }
                else if (text != null && BackupFileAssociation.BackupArgument(new[] { text }) is { } path) _onBackupFile(path);
            }
            catch (OperationCanceledException) when (_cts.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                // Another process holding the name, or a sender that went away: retry a few times, then stay quiet.
                if (++failures >= 5)
                {
                    AppLogger.Warn("The open-file pipe stopped after repeated errors.", ex);
                    return;
                }
                await Task.Delay(500).ConfigureAwait(false);
            }
        }
    }

    private async Task<string?> ReadMessageAsync(Stream stream)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(2));
        var buffer = new byte[MaxMessageBytes + 1];
        var total = 0;
        int read;
        while (total < buffer.Length && (read = await stream.ReadAsync(buffer.AsMemory(total), timeout.Token).ConfigureAwait(false)) > 0)
            total += read;
        return total is 0 or > MaxMessageBytes ? null : Encoding.UTF8.GetString(buffer, 0, total);
    }

    /// <summary>
    /// Second instance: sends a backup file's path or a <see cref="RemoteCommand.ToMessage"/> to the running DeskVault
    /// (allowed to come to the front once). False when nobody is listening.
    /// </summary>
    public static bool TrySend(string name, string message)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(2000);
            Win32.ForegroundRights.AllowNextActivation();
            client.Write(Encoding.UTF8.GetBytes(message));
            client.Flush();
            return true;
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
        {
            AppLogger.Warn("Could not reach the running DeskVault.", ex);
            return false;
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _exitToken?.Dispose();
    }
}
