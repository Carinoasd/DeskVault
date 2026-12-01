using System.Windows;
using System.Windows.Threading;
using DeskVault.Core.Infrastructure;
using Microsoft.Win32;

namespace DeskVault.App.Services;

/// <summary>
/// "Take the accent from the wallpaper when it changes": while the setting is on, DeskVault listens to
/// SystemEvents.UserPreferenceChanged, waits until the desktop settings have been quiet for 600 ms and reads the new
/// wallpaper's colour (from its picture file, off the UI thread). It also takes the colour once at start-up and when the
/// setting is switched on. The listener exists only while the setting is on, is removed on Dispose and is registered
/// with ExitResources, so even a forced exit unsubscribes it.
/// </summary>
public sealed class WallpaperAccentService : IDisposable
{
    public static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(600);

    private readonly DispatcherTimer _debounce = new() { Interval = Debounce };
    private IDisposable? _exitRegistration;
    private bool _listening;
    private bool _started;
    private bool _disposed;
    private int _generation;

    /// <summary>True while the system listener is attached (leak check).</summary>
    public bool IsListening => _listening;

    public void Start()
    {
        if (_started) return;
        _started = true;
        _debounce.Tick += OnDebounceTick;
        AppHost.Current.SettingsChanged += OnSettingsChanged;
        if (Sync()) RequestColour();
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        if (Sync()) RequestColour();
    }

    /// <summary>Attaches or removes the listener to match the setting; true when it has just been attached.</summary>
    private bool Sync()
    {
        if (_disposed) return false;
        var on = AppHost.Current.Settings.AutoWallpaperAccent;
        if (on == _listening) return false;
        if (on)
        {
            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            _listening = true;
            _exitRegistration = ExitResources.Shared.Register("Wallpaper colour listener", Unsubscribe);
            AppLogger.Info("Wallpaper colour: following the wallpaper");
            return true;
        }
        Detach();
        return false;
    }

    /// <summary>The system listener alone (any thread, idempotent): what a forced exit releases.</summary>
    private void Unsubscribe() => SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;

    private void Detach()
    {
        if (!_listening) return;
        _listening = false;
        _debounce.Stop();
        _generation++;
        var registration = _exitRegistration;
        _exitRegistration = null;
        if (registration != null) registration.Dispose(); // runs Unsubscribe once
        else Unsubscribe();
        AppLogger.Info("Wallpaper colour: no longer following the wallpaper");
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category != UserPreferenceCategory.Desktop) return;
        Application.Current?.Dispatcher.BeginInvoke(RequestColour);
    }

    /// <summary>(Re)starts the 600 ms wait: a burst of desktop changes reads the wallpaper once.</summary>
    private void RequestColour()
    {
        if (_disposed || !_listening) return;
        _debounce.Stop();
        _debounce.Start();
    }

    private async void OnDebounceTick(object? sender, EventArgs e)
    {
        _debounce.Stop();
        if (_disposed || !_listening) return;
        var generation = ++_generation;
        try
        {
            var hex = await Task.Run(Win32.WallpaperAccentExtractor.ExtractAccentHex);
            // Turned off, disposed or superseded meanwhile: the result is dropped.
            if (hex == null || _disposed || !_listening || generation != _generation) return;
            Appearance.FollowWallpaper(hex);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            AppLogger.Warn("Wallpaper colour could not be applied", ex);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        Detach();
        _disposed = true;
        _debounce.Tick -= OnDebounceTick;
        if (_started && AppHost.IsInitialized) AppHost.Current.SettingsChanged -= OnSettingsChanged;
    }
}
