using System.Threading;
using System.Windows;
using System.Windows.Threading;
using DeskVault.App.Services;
using DeskVault.App.Views;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;

namespace DeskVault.App;

public partial class App
{
    private const string MutexName = @"Local\DeskVault.SingleInstance";
    private const string ActivateEventName = @"Local\DeskVault.Activate";

    private Mutex? _mutex;
    private string _activateName = ActivateEventName;
    private EventWaitHandle? _activateEvent;
    private AppHost? _host;

    public static bool LaunchedAtStartup { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        LaunchedAtStartup = e.Args.Any(a => string.Equals(a, "--startup", StringComparison.OrdinalIgnoreCase));
        DiagnosticsCapture.TryParse(e.Args);

        // Sandboxed runs (DESKVAULT_HOME) get their own instance so they never collide with the real one.
        var home = Environment.GetEnvironmentVariable("DESKVAULT_HOME");
        var suffix = string.IsNullOrWhiteSpace(home)
            ? ""
            : "." + Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(System.Text.Encoding.UTF8.GetBytes(home.ToLowerInvariant())))[..12];
        // DeskVault.exe --cmd <command>: hands one whitelisted command to the running DeskVault and ends; it never
        // starts DeskVault or takes the single-instance mutex.
        if (RemoteCommand.IsRequested(e.Args))
        {
            _cleanedUp = true;
            Shutdown(SendRemoteCommand(e.Args, suffix));
            return;
        }
        _mutex = new Mutex(true, MutexName + suffix, out var isFirst);
        _activateName = ActivateEventName + suffix;
        _openPipeName = OpenRequestListener.PipeName(suffix);
        // A .deskvault file (file association, or a file dropped on the exe) opens the restore confirmation.
        var backupFile = Core.Backup.BackupFileAssociation.BackupArgument(e.Args);
        if (!isFirst)
        {
            // Another DeskVault is running: hand it the backup file, or ask it to show itself, and quit.
            if (backupFile == null || !OpenRequestListener.TrySend(_openPipeName, backupFile))
            {
                try
                {
                    using var evt = EventWaitHandle.OpenExisting(_activateName);
                    evt.Set();
                }
                catch (WaitHandleCannotBeOpenedException) { }
            }
            Shutdown();
            return;
        }

        RegisterExceptionHandlers();
        AppLogger.Info($"DeskVault {typeof(App).Assembly.GetName().Version} starting (sandbox={DataPaths.IsSandboxed})");

        // WPF-UI restyles Application.MainWindow on every theme change. Pin it to an invisible window so the
        // transparent desktop boxes (created before any Fluent window) are never given an opaque background.
        MainWindow = new Window { ShowInTaskbar = false, WindowStyle = WindowStyle.None, Width = 0, Height = 0 };
        FluentWindowTheming.RegisterGlobally();

        _host = AppHost.Create();
        var settings = _host.Settings;
        var langArg = ArgValue(e.Args, "--lang");
        if (langArg != null) settings.Language = CoreText.Normalize(langArg);
        var themeArg = ArgValue(e.Args, "--theme");
        if (themeArg != null && Enum.TryParse<ThemeMode>(themeArg, true, out var forcedTheme)) settings.Theme = forcedTheme;
        if (string.IsNullOrWhiteSpace(settings.Language)) settings.Language = CoreText.DetectFromCurrentCulture();
        _host.Repository.SaveSettings(settings);
        Loc.Apply(settings.Language);
        ThemeService.ApplyTheme(settings.Theme, settings.AccentColorHex);
        ThemeService.ApplyMaterial(settings.Material, settings.BoxOpacity);
        ThemeService.ApplyBoxShape(settings.BoxFontSize, settings.BoxCornerRadius);
        _host.Repository.EnsureDefaultRules();

        StartDesktop(backupFile);
        ListenForActivation();
        _openRequests = new OpenRequestListener(_openPipeName,
            path => Dispatcher.BeginInvoke(() => OpenBackupFile(path)),
            command => Dispatcher.BeginInvoke(() => RemoteCommands.Run(command)));
        _openRequests.Start();
        FullBackupCommands.RefreshAssociation();
        if (DataPaths.IsSandboxed && e.Args.Contains("--demo", StringComparer.OrdinalIgnoreCase)) DemoSteps.Register();
        DiagnosticsCapture.Schedule(Dispatcher);
        if (DataPaths.IsSandboxed && int.TryParse(ArgValue(e.Args, "--leakcheck"), out var rounds)) LeakProbe.Schedule(Dispatcher, Math.Clamp(rounds, 1, 200));
    }

    private string _openPipeName = "";
    private OpenRequestListener? _openRequests;

    /// <summary>The pipe a second DeskVault hands a .deskvault file to (also used by the sandbox walkthrough).</summary>
    public static string OpenPipeName => (Current as App)?._openPipeName ?? "";

    /// <summary>A backup file from Explorer: the usual checks and restore confirmation, never a silent restore.</summary>
    private static Task OpenBackupFile(string path)
    {
        if (!System.IO.File.Exists(path))
        {
            ToastService.ShowInfo(Loc.T("S.Backup.Rejected"), path);
            return Task.CompletedTask;
        }
        return FullBackupCommands.OpenFromShellAsync(path);
    }

    /// <summary>
    /// <c>--cmd</c>: 0 when the running DeskVault took the command, 1 when it is not a valid command, 2 when no DeskVault
    /// runs for this user and session (checked through its mutex first, so nothing waits when none runs).
    /// </summary>
    private static int SendRemoteCommand(string[] args, string suffix)
    {
        if (!RemoteCommand.TryParse(args, out var command)) return RemoteCommand.ExitInvalid;
        try
        {
            if (!Mutex.TryOpenExisting(MutexName + suffix, out var running)) return RemoteCommand.ExitNotRunning;
            running.Dispose();
        }
        catch (UnauthorizedAccessException)
        {
            // Exists but cannot be opened: let the pipe (current user only) decide.
        }
        return OpenRequestListener.TrySend(OpenRequestListener.PipeName(suffix), command.ToMessage())
            ? RemoteCommand.ExitOk
            : RemoteCommand.ExitNotRunning;
    }

    private static string? ArgValue(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
        return null;
    }

    private void StartDesktop(string? backupFile)
    {
        var host = AppHost.Current;
        var firstRun = !host.Settings.OnboardingCompleted;
        if (!firstRun && host.Repository.GetBoxes().Count == 0) ShelfCommands.CreateBox(CoreText.Get("Box.Default"));
        DashboardLauncher.RegisterMenuHooks();
        Views.Pages.SettingsPage.OpenOnboarding = OnboardingWizard.ShowWizard;
        host.StartServices();
        if (backupFile != null)
        {
            // Started for a backup: its restore confirmation comes first; on a new PC the welcome wizard follows only
            // when the backup was not restored.
            Dispatcher.BeginInvoke(async () =>
            {
                await OpenBackupFile(backupFile);
                if (!AppHost.Current.Settings.OnboardingCompleted) OnboardingWizard.ShowWizard();
            }, DispatcherPriority.ApplicationIdle);
            return;
        }
        if (firstRun) OnboardingWizard.ShowWizard();
        else host.Notes!.ShowStartupReminder(() => DashboardLauncher.Show(DashboardPage.Notes));
    }

    private void ListenForActivation()
    {
        _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, _activateName);
        var thread = new Thread(() =>
        {
            while (_activateEvent.WaitOne())
                Dispatcher.BeginInvoke(OnSecondInstance);
        }) { IsBackground = true, Name = "DeskVault activation listener" };
        thread.Start();
    }

    /// <summary>Launching DeskVault again opens the dashboard of the running instance.</summary>
    private static void OnSecondInstance() => DashboardLauncher.Show();

    private void RegisterExceptionHandlers()
    {
        DispatcherUnhandledException += OnDispatcherException;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AppLogger.Error("Unhandled exception (terminating=" + args.IsTerminating + ")", args.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            AppLogger.Error("Unobserved task exception", args.Exception);
            args.SetObserved();
        };
    }

    private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        // While exiting, an error means WPF could not finish its shutdown: end the process instead of staying open.
        if (_exitGuard?.ShutdownFailed(e.Exception) == true) return;
        AppLogger.Error("UI exception", e.Exception);
        try
        {
            ToastService.ShowInfo(Loc.T("S.Toast.ErrorTitle"), e.Exception.Message);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Failed to show error toast", ex);
        }
    }

    private static ExitGuard? _exitGuard;
    private bool _cleanedUp;

    /// <summary>
    /// Graceful exit (tray "Exit"): restores native icons when DeskVault hid them. Guarded: if WPF's own shutdown
    /// throws or does not finish within 10 seconds, DeskVault still cleans up and ends the process.
    /// </summary>
    public static void ExitApplication()
    {
        _exitGuard ??= new ExitGuard(
            shutdown: () => Current.Shutdown(),
            cleanup: () => (Current as App)?.CleanUp(),
            emergencyCleanup: RestoreNativeIconsDirectly,
            terminate: () => Environment.Exit(0),
            grace: TimeSpan.FromSeconds(10));
        _exitGuard.Request();
    }

    /// <summary>
    /// Watchdog path (any thread): removes every system hook and the clipboard listener, and shows the desktop icons
    /// again when DeskVault hid them.
    /// </summary>
    private static void RestoreNativeIconsDirectly()
    {
        ReleaseNativeResources();
        if (AppHost.IsInitialized)
        {
            var s = AppHost.Current.Settings;
            if (s.RestoreIconsOnExit && s.NativeIconsHiddenByApp && !DataPaths.IsSandboxed) Win32.NativeIconToggle.SetIconsVisible(true);
        }
        AppLogger.Info("DeskVault stopped (forced)");
    }

    /// <summary>SetWinEventHook, WH_MOUSE_LL and AddClipboardFormatListener registrations (each released once).</summary>
    private static void ReleaseNativeResources()
    {
        var released = ExitResources.Shared.ReleaseAll();
        if (released > 0) AppLogger.Info($"Released {released} system hook(s) / listener(s)");
    }

    /// <summary>Everything a normal exit does; also run directly when WPF cannot finish its own shutdown.</summary>
    private void CleanUp()
    {
        if (_cleanedUp) return;
        _cleanedUp = true;
        try
        {
            _host?.Dispose();
        }
        catch (Exception ex)
        {
            AppLogger.Error("Shutdown error", ex);
        }
        // Whatever the host could not dispose (or a failed shutdown skipped) is unhooked here.
        _openRequests?.Dispose();
        ReleaseNativeResources();
        AppLogger.Info("DeskVault stopped");
        _activateEvent?.Dispose();
        if (_mutex != null)
        {
            try { _mutex.ReleaseMutex(); } catch (ApplicationException) { }
            _mutex.Dispose();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        CleanUp();
        base.OnExit(e);
    }
}
