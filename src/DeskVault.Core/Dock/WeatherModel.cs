using System.Globalization;
using System.Text.Json;
using DeskVault.Core.Infrastructure;

namespace DeskVault.Core.Dock;

/// <summary>What the weather tile draws.</summary>
public enum WeatherKind { Clear = 0, PartlyCloudy = 1, Cloudy = 2, Fog = 3, Drizzle = 4, Rain = 5, Snow = 6, Thunder = 7 }

/// <summary>A place found by Open-Meteo's geocoding.</summary>
public sealed record WeatherPlace(string Name, string? Country, double Latitude, double Longitude);

/// <summary>The current weather and today's range, in °C, as Open-Meteo reported it at <see cref="FetchedAt"/>.</summary>
public sealed record WeatherReport(double TemperatureC, double ApparentC, int Humidity, int Code, bool IsDay, double? MaxC, double? MinC, DateTime FetchedAt)
{
    public WeatherKind Kind => WeatherModel.KindOf(Code);
}

/// <summary>
/// The optional dock weather (off by default): the two Open-Meteo requests it may make (only the city name, or the
/// coordinates found for it, are sent), what their answers mean, WMO weather codes as tiles and three-language words,
/// and units. No network access here: <c>WeatherService</c> in the app does the requests, only when turned on.
/// </summary>
public static class WeatherModel
{
    /// <summary>Hosts the weather may talk to (HTTPS only).</summary>
    public static readonly IReadOnlyList<string> AllowedHosts = new[] { "geocoding-api.open-meteo.com", "api.open-meteo.com" };

    /// <summary>How long a report is shown before it is fetched again.</summary>
    public static readonly TimeSpan RefreshInterval = TimeSpan.FromMinutes(30);

    /// <summary>A request gives up after this.</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(8);

    public const int MaxCityLength = 80;

    /// <summary>The city as typed, trimmed, control characters removed and at most <see cref="MaxCityLength"/> long.</summary>
    public static string CleanCity(string? city)
    {
        if (string.IsNullOrWhiteSpace(city)) return "";
        var clean = new string(city.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return clean.Length > MaxCityLength ? clean[..MaxCityLength].Trim() : clean;
    }

    /// <summary>The geocoding request for a city (null for an empty name), with place names in the interface language.</summary>
    public static Uri? GeocodingUri(string city, string language)
    {
        var clean = CleanCity(city);
        if (clean.Length == 0) return null;
        return new Uri("https://geocoding-api.open-meteo.com/v1/search?name=" + Uri.EscapeDataString(clean) + "&count=1&language="
                       + GeocodingLanguage(language) + "&format=json");
    }

    /// <summary>Open-Meteo's language code for place names: zh, en, ja, ko, de, ru, es, pt or fr.</summary>
    public static string GeocodingLanguage(string? language) =>
        string.IsNullOrWhiteSpace(language) ? "en" : CoreText.Normalize(language) switch
        {
            CoreText.TraditionalChinese or CoreText.SimplifiedChinese => "zh",
            CoreText.BrazilianPortuguese => "pt",
            var l => l,
        };

    /// <summary>The forecast request for a place: current weather and today's high and low, in the place's time zone.</summary>
    public static Uri ForecastUri(double latitude, double longitude) =>
        new("https://api.open-meteo.com/v1/forecast?latitude=" + Math.Clamp(latitude, -90, 90).ToString("0.####", CultureInfo.InvariantCulture)
            + "&longitude=" + Math.Clamp(longitude, -180, 180).ToString("0.####", CultureInfo.InvariantCulture)
            + "&current=temperature_2m,apparent_temperature,relative_humidity_2m,weather_code,is_day"
            + "&daily=temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=1");

    /// <summary>Whether <paramref name="uri"/> is one the weather may request: HTTPS on an Open-Meteo host, default port.</summary>
    public static bool IsAllowed(Uri? uri) =>
        uri is { IsAbsoluteUri: true } u && u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort && string.IsNullOrEmpty(u.UserInfo)
        && AllowedHosts.Contains(u.Host, StringComparer.OrdinalIgnoreCase);

    /// <summary>The first place of a geocoding answer; null for no match or anything unreadable.</summary>
    public static WeatherPlace? ParsePlace(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            if (!doc.RootElement.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array) return null;
            foreach (var r in results.EnumerateArray())
            {
                if (r.ValueKind != JsonValueKind.Object) return null;
                if (!r.TryGetProperty("latitude", out var lat) || !lat.TryGetDouble(out var la) || !double.IsFinite(la) || Math.Abs(la) > 90) return null;
                if (!r.TryGetProperty("longitude", out var lon) || !lon.TryGetDouble(out var lo) || !double.IsFinite(lo) || Math.Abs(lo) > 180) return null;
                var name = r.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() ?? "" : "";
                var country = r.TryGetProperty("country", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
                return new WeatherPlace(CleanCity(name), country == null ? null : CleanCity(country), la, lo);
            }
            return null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>A forecast answer as a report fetched at <paramref name="fetchedAt"/>; null when anything essential is missing.</summary>
    public static WeatherReport? ParseReport(string? json, DateTime fetchedAt)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            if (!doc.RootElement.TryGetProperty("current", out var current) || current.ValueKind != JsonValueKind.Object) return null;
            if (!Number(current, "temperature_2m", out var temp)) return null;
            var apparent = Number(current, "apparent_temperature", out var a) ? a : temp;
            var humidity = Number(current, "relative_humidity_2m", out var h) ? (int)Math.Round(Math.Clamp(h, 0, 100)) : 0;
            var code = Number(current, "weather_code", out var wc) ? (int)wc : 0;
            var isDay = !Number(current, "is_day", out var d) || d >= 0.5;
            double? max = null, min = null;
            if (doc.RootElement.TryGetProperty("daily", out var daily) && daily.ValueKind == JsonValueKind.Object)
            {
                max = First(daily, "temperature_2m_max");
                min = First(daily, "temperature_2m_min");
            }
            return new WeatherReport(temp, apparent, humidity, code, isDay, max, min, fetchedAt);
        }
        catch (JsonException)
        {
            return null;
        }

        static bool Number(JsonElement e, string name, out double value)
        {
            value = 0;
            return e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number && p.TryGetDouble(out value) && double.IsFinite(value);
        }

        static double? First(JsonElement e, string name) =>
            e.TryGetProperty(name, out var arr) && arr.ValueKind == JsonValueKind.Array && arr.GetArrayLength() > 0
            && arr[0].ValueKind == JsonValueKind.Number && arr[0].TryGetDouble(out var v) && double.IsFinite(v) ? v : null;
    }

    /// <summary>WMO weather interpretation codes (as Open-Meteo reports them) as tile kinds.</summary>
    public static WeatherKind KindOf(int code) => code switch
    {
        0 => WeatherKind.Clear,
        1 or 2 => WeatherKind.PartlyCloudy,
        3 => WeatherKind.Cloudy,
        45 or 48 => WeatherKind.Fog,
        51 or 53 or 55 or 56 or 57 => WeatherKind.Drizzle,
        61 or 63 or 65 or 66 or 67 or 80 or 81 or 82 => WeatherKind.Rain,
        71 or 73 or 75 or 77 or 85 or 86 => WeatherKind.Snow,
        95 or 96 or 99 => WeatherKind.Thunder,
        _ => WeatherKind.Cloudy,
    };

    /// <summary>The short word under the tile ("晴", "多雲", "Rain"); a clear night says so.</summary>
    public static string Label(WeatherKind kind, bool isDay, string language) =>
        CoreText.Get(kind == WeatherKind.Clear && !isDay ? "Weather.ClearNight" : "Weather." + kind, language);

    public static double ToFahrenheit(double celsius) => celsius * 9 / 5 + 32;

    /// <summary>"21°" (°C) or "70°" (°F), rounded; "--" when unknown.</summary>
    public static string Degrees(double? celsius, bool fahrenheit)
    {
        if (celsius is not { } c || !double.IsFinite(c)) return "--";
        var value = fahrenheit ? ToFahrenheit(c) : c;
        return Math.Round(value, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + "°";
    }

    /// <summary>Whether a report fetched at <paramref name="fetchedAt"/> should be fetched again at <paramref name="now"/>.</summary>
    public static bool IsStale(DateTime? fetchedAt, DateTime now) => fetchedAt is not { } f || now - f >= RefreshInterval || now < f;
}
