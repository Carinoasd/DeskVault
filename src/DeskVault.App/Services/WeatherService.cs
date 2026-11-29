using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Threading;
using DeskVault.Core.Dock;
using DeskVault.Core.Infrastructure;

namespace DeskVault.App.Services;

public enum WeatherState { Off, NoCity, Loading, Ready, Offline, NotFound }

/// <summary>
/// The dock's optional weather (off by default). While it is off — or on without a city — no network client exists and
/// no request is ever made. Turned on with a city, it asks Open-Meteo over HTTPS (free, no key): once for the city's
/// coordinates (kept in the settings, so the city is not looked up again) and every 30 minutes for the current weather
/// and today's range. Only the city name or its coordinates are sent: no cookies, no redirects, no other host
/// (WeatherModel.IsAllowed), 8 seconds per request. Offline or an unknown city never shows an error window: the dock
/// keeps the last report or says so quietly.
/// </summary>
public sealed class WeatherService : IDisposable
{
    private readonly DispatcherTimer _refresh = new() { Interval = WeatherModel.RefreshInterval };
    private HttpClient? _http;
    private CancellationTokenSource? _cancel;
    private IDisposable? _exitToken;
    private bool _started;
    private bool _busy;
    private string _city = "";

    public WeatherService() => _refresh.Tick += (_, _) => _ = RefreshAsync();

    public WeatherState State { get; private set; } = WeatherState.Off;

    public WeatherReport? Report { get; private set; }

    /// <summary>The place the report is for (as Open-Meteo names it).</summary>
    public string PlaceName { get; private set; } = "";

    /// <summary>Whether a network client exists (none while the weather is off or has no city).</summary>
    public bool HasClient => _http != null;

    public event EventHandler? Changed;

    public void Start()
    {
        if (_started) return;
        _started = true;
        AppHost.Current.SettingsChanged += OnSettingsChanged;
        Apply();
    }

    private void OnSettingsChanged(object? sender, EventArgs e) => Application.Current?.Dispatcher.BeginInvoke(Apply);

    private void Apply()
    {
        var s = AppHost.Current.Settings;
        if (!s.DockShowWeather)
        {
            if (State != WeatherState.Off) TurnOff();
            return;
        }
        if (s.DockWeatherCity.Length == 0)
        {
            Release();
            _city = "";
            Set(WeatherState.NoCity, null);
            return;
        }
        var cityChanged = !string.Equals(_city, s.DockWeatherCity, StringComparison.Ordinal);
        _city = s.DockWeatherCity;
        if (cityChanged)
        {
            Report = null;
            PlaceName = "";
        }
        if (!_refresh.IsEnabled) _refresh.Start();
        if (cityChanged || WeatherModel.IsStale(Report?.FetchedAt, DateTime.Now)) _ = RefreshAsync();
        // The unit changed: the dock redraws with the report it has.
        else Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Sandbox runs: the weather never goes on the network (the walkthrough shows a sample report).</summary>
    internal static bool DemoNoNetwork { get; set; }

    /// <summary>Sandbox walkthrough: a sample report for <paramref name="place"/>, with no request made.</summary>
    internal void DemoShow(string place, WeatherReport report)
    {
        PlaceName = place;
        Set(WeatherState.Ready, report);
    }

    /// <summary>Fetches the weather now (the dock's refresh button, the 30-minute timer, a new city).</summary>
    public async Task RefreshAsync()
    {
        var s = AppHost.Current.Settings;
        if (!s.DockShowWeather || s.DockWeatherCity.Length == 0 || _busy || DemoNoNetwork) return;
        _busy = true;
        var client = EnsureClient();
        _cancel?.Cancel();
        _cancel?.Dispose();
        _cancel = new CancellationTokenSource(WeatherModel.RequestTimeout);
        var token = _cancel.Token;
        if (Report == null) Set(WeatherState.Loading, null);
        try
        {
            var city = s.DockWeatherCity;
            double latitude, longitude;
            if (s.DockWeatherResolvedFor == city && s.DockWeatherLatitude is { } lat && s.DockWeatherLongitude is { } lon)
            {
                (latitude, longitude) = (lat, lon);
                PlaceName = s.DockWeatherResolvedName.Length > 0 ? s.DockWeatherResolvedName : city;
            }
            else
            {
                var place = WeatherModel.ParsePlace(await GetAsync(client, WeatherModel.GeocodingUri(city, Loc.Current), token));
                if (place == null)
                {
                    Set(WeatherState.NotFound, null);
                    return;
                }
                (latitude, longitude) = (place.Latitude, place.Longitude);
                PlaceName = place.Name.Length > 0 ? place.Name : city;
                // Remembered, so this city is not looked up again.
                s.DockWeatherLatitude = latitude;
                s.DockWeatherLongitude = longitude;
                s.DockWeatherResolvedName = PlaceName;
                s.DockWeatherResolvedFor = city;
                AppHost.Current.SaveSettings();
            }
            var report = WeatherModel.ParseReport(await GetAsync(client, WeatherModel.ForecastUri(latitude, longitude), token), DateTime.Now);
            if (report == null) Set(WeatherState.Offline, Report);
            else Set(WeatherState.Ready, report);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or ObjectDisposedException)
        {
            AppLogger.Info("Weather: offline (" + ex.GetType().Name + ")");
            if (_http != null) Set(WeatherState.Offline, Report);
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>
    /// One GET to Open-Meteo: HTTPS on its two hosts only (anything else is never requested); nothing but the city or
    /// its coordinates is in the address.
    /// </summary>
    private static async Task<string?> GetAsync(HttpClient client, Uri? uri, CancellationToken token)
    {
        if (uri == null || !WeatherModel.IsAllowed(uri)) return null;
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseContentRead, token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(token);
    }

    /// <summary>The network client, created only now that the weather is on and has a city.</summary>
    private HttpClient EnsureClient()
    {
        if (_http != null) return _http;
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
        };
        _http = new HttpClient(handler) { Timeout = WeatherModel.RequestTimeout };
        _exitToken = ExitResources.Shared.Register("Weather network client and refresh timer", ReleaseOnExit);
        return _http;
    }

    private void Set(WeatherState state, WeatherReport? report)
    {
        State = state;
        Report = report;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void TurnOff()
    {
        Release();
        _city = "";
        PlaceName = "";
        Set(WeatherState.Off, null);
    }

    /// <summary>Cancels a request in flight, stops the timer and lets the network client go.</summary>
    private void Release()
    {
        _refresh.Stop();
        _cancel?.Cancel();
        _cancel?.Dispose();
        _cancel = null;
        _http?.Dispose();
        _http = null;
        var token = _exitToken;
        _exitToken = null;
        token?.Dispose();
    }

    private void ReleaseOnExit()
    {
        _exitToken = null;
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownFinished)
        {
            _http?.Dispose();
            return;
        }
        if (dispatcher.CheckAccess()) Release();
        else dispatcher.BeginInvoke(Release);
    }

    public void Dispose()
    {
        if (_started) AppHost.Current.SettingsChanged -= OnSettingsChanged;
        Release();
    }
}
