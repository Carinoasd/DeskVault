using System.Text.Json;
using DeskVault.Core.Dock;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;

namespace DeskVault.Core.Tests;

/// <summary>1.2 add-on (phases 7–11): fan stacks, the genie curve, top-bar metrics, weather and the new settings.</summary>
public class FanLayoutTests
{
    private static readonly PixelRect Work = new(0, 0, 1920, 1040);

    [Theory]
    [InlineData(DockStackStyle.Auto, 1, true)]
    [InlineData(DockStackStyle.Auto, 8, true)]
    [InlineData(DockStackStyle.Auto, 9, false)]
    [InlineData(DockStackStyle.Fan, 24, true)]
    [InlineData(DockStackStyle.Grid, 3, false)]
    public void UseFan_FollowsTheStyle_OnABottomDock(DockStackStyle style, int count, bool fan) =>
        Assert.Equal(fan, DockFanLayout.UseFan(style, count, DockEdge.Bottom));

    [Theory]
    [InlineData(DockEdge.Left)]
    [InlineData(DockEdge.Right)]
    public void SideDocks_UseTheGrid(DockEdge edge)
    {
        Assert.False(DockFanLayout.UseFan(DockStackStyle.Fan, 3, edge));
        Assert.False(DockFanLayout.UseFan(DockStackStyle.Auto, 3, edge));
    }

    [Fact]
    public void Arc_RisesFromTheDock_TiltingAndBendingSmoothly()
    {
        var fan = DockFanLayout.Layout(8, 1500, 980, DockEdge.Bottom, Work, 200);
        Assert.True(fan.Fits);
        Assert.Equal(8, fan.Items.Count);
        var all = fan.Items.Append(fan.Button).ToList();
        for (var i = 1; i < all.Count; i++)
        {
            Assert.True(all[i].Y < all[i - 1].Y, "each entry sits above the previous one");
            Assert.Equal(DockFanLayout.DefaultSpacing, all[i - 1].Y - all[i].Y, 6);
            Assert.True(Math.Abs(all[i].AngleDeg) > Math.Abs(all[i - 1].AngleDeg), "the tilt grows along the arc");
            Assert.True(Math.Abs(all[i].X - 1500) >= Math.Abs(all[i - 1].X - 1500), "the arc bends away steadily");
        }
        Assert.All(all, s => Assert.InRange(Math.Abs(s.AngleDeg), 0, DockFanLayout.MaxAngleDeg));
        Assert.All(all, s => Assert.Equal(Math.Sign(fan.BendSign), Math.Sign(s.AngleDeg)));
        Assert.Equal(DockFanLayout.MaxAngleDeg, Math.Abs(fan.Button.AngleDeg), 6);
    }

    [Theory]
    [InlineData(60)]
    [InlineData(400)]
    [InlineData(960)]
    [InlineData(1700)]
    [InlineData(1880)]
    public void IconsAndNameCapsules_StayInsideTheWorkArea(double anchorX)
    {
        var fan = DockFanLayout.Layout(8, anchorX, 980, DockEdge.Bottom, Work, 220);
        Assert.True(fan.Bounds.Left >= Work.Left - 0.001 && fan.Bounds.Right <= Work.Right + 0.001, $"{anchorX}: {fan.Bounds}");
        Assert.True(fan.Bounds.Top >= Work.Top);
        // Capsules on the roomier side; the arc bends the other way.
        Assert.Equal(anchorX >= 960, fan.LabelsBefore);
        Assert.Equal(fan.LabelsBefore ? 1 : -1, fan.BendSign);
    }

    [Fact]
    public void AShortScreen_TightensTheSpacing_OrReportsThatItDoesNotFit()
    {
        var shortWork = new PixelRect(0, 0, 1366, 520);
        var fan = DockFanLayout.Layout(8, 600, 500, DockEdge.Bottom, shortWork, 200);
        Assert.True(fan.Spacing < DockFanLayout.DefaultSpacing && fan.Spacing >= DockFanLayout.MinSpacing, fan.Spacing.ToString());
        Assert.True(fan.Fits);
        Assert.True(fan.Bounds.Top >= shortWork.Top - 0.001, fan.Bounds.ToString());
        var tiny = DockFanLayout.Layout(8, 600, 200, DockEdge.Bottom, new PixelRect(0, 0, 1366, 220), 200);
        Assert.False(tiny.Fits);
        Assert.Equal(DockFanLayout.MinSpacing, tiny.Spacing);
    }

    [Fact]
    public void CountIsClamped_AndSideDocksGrowInwards()
    {
        Assert.Equal(DockFanLayout.MaxItems, DockFanLayout.Layout(20, 960, 980, DockEdge.Bottom, Work, 100).Items.Count);
        Assert.Empty(DockFanLayout.Layout(0, 960, 980, DockEdge.Bottom, Work, 100).Items);
        var left = DockFanLayout.Layout(4, 80, 500, DockEdge.Left, Work, 100);
        Assert.True(left.Items.Zip(left.Items.Skip(1)).All(p => p.Second.X > p.First.X));
        var right = DockFanLayout.Layout(4, 1840, 500, DockEdge.Right, Work, 100);
        Assert.True(right.Items.Zip(right.Items.Skip(1)).All(p => p.Second.X < p.First.X));
    }
}

public class GenieMeshTests
{
    private const int N = GenieMeshMath.VertexCount;
    private static readonly PixelRect Window = new(400, 120, 800, 600);

    private static (double[] X, double[] Y) Mesh(double t, DockEdge edge = DockEdge.Bottom, PixelRect? source = null, double tx = 960, double ty = 1050)
    {
        var xs = new double[N];
        var ys = new double[N];
        GenieMeshMath.Compute(source ?? Window, tx, ty, edge, t, xs, ys);
        return (xs, ys);
    }

    [Fact]
    public void AtTheStart_TheGridIsExactlyTheWindow()
    {
        var (xs, ys) = Mesh(0);
        for (var r = 0; r <= GenieMeshMath.Rows; r++)
            for (var c = 0; c <= GenieMeshMath.Columns; c++)
            {
                var i = r * (GenieMeshMath.Columns + 1) + c;
                Assert.Equal(400 + 800.0 * c / GenieMeshMath.Columns, xs[i], 6);
                Assert.Equal(120 + 600.0 * r / GenieMeshMath.Rows, ys[i], 6);
            }
    }

    [Theory]
    [InlineData(DockEdge.Bottom, 960, 1050)]
    [InlineData(DockEdge.Left, 20, 500)]
    [InlineData(DockEdge.Right, 1900, 500)]
    public void AtTheEnd_EveryVertexIsInTheDockSlot(DockEdge edge, double tx, double ty)
    {
        var (xs, ys) = Mesh(1, edge, null, tx, ty);
        Assert.All(xs, x => Assert.Equal(tx, x, 6));
        Assert.All(ys, y => Assert.Equal(ty, y, 6));
    }

    [Fact]
    public void TheFunnel_NarrowsTowardsTheDock_RowsStayInOrder()
    {
        var (xs, ys) = Mesh(0.45);
        double Width(int row) => xs[row * (GenieMeshMath.Columns + 1) + GenieMeshMath.Columns] - xs[row * (GenieMeshMath.Columns + 1)];
        Assert.True(Width(GenieMeshMath.Rows) < Width(0), "the side nearest the dock is narrower");
        for (var r = 1; r <= GenieMeshMath.Rows; r++)
        {
            Assert.True(ys[r * (GenieMeshMath.Columns + 1)] >= ys[(r - 1) * (GenieMeshMath.Columns + 1)] - 1e-9);
            Assert.True(Width(r) <= Width(r - 1) + 1e-9);
        }
        Assert.Equal(1, GenieMeshMath.FunnelProgress(0.5), 9);
        Assert.Equal(0, GenieMeshMath.SlideProgress(0.25), 9);
    }

    [Fact]
    public void TheAnimation_IsContinuous_AndRestoreIsTheSameCurveBackwards()
    {
        var (px, py) = Mesh(0);
        for (var step = 1; step <= 200; step++)
        {
            var (xs, ys) = Mesh(step / 200.0);
            for (var i = 0; i < N; i++)
            {
                Assert.True(Math.Abs(xs[i] - px[i]) < 40 && Math.Abs(ys[i] - py[i]) < 40, $"jump at t={step / 200.0}");
            }
            (px, py) = (xs, ys);
        }
        Assert.Equal(1, GenieMeshMath.Opacity(0));
        Assert.Equal(0, GenieMeshMath.Opacity(1));
    }

    [Fact]
    public void DegenerateInput_NeverProducesNaN_AndAllocatesNothing()
    {
        foreach (var (source, t) in new[]
                 {
                     (new PixelRect(0, 0, 0, 0), 0.5), (new PixelRect(double.NaN, 5, 100, 100), 0.3),
                     (new PixelRect(900, 1000, 200, 100), 0.7), (Window, double.NaN), (Window, -3), (Window, 9),
                 })
        {
            var (xs, ys) = Mesh(t, DockEdge.Bottom, source);
            Assert.All(xs, x => Assert.True(double.IsFinite(x)));
            Assert.All(ys, y => Assert.True(double.IsFinite(y)));
        }
        var bx = new double[N];
        var by = new double[N];
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 500; i++) GenieMeshMath.Compute(Window, 960, 1050, DockEdge.Bottom, i / 500.0, bx, by);
        Assert.Equal(before, GC.GetAllocatedBytesForCurrentThread());
        Assert.Throws<ArgumentException>(() => GenieMeshMath.Compute(Window, 1, 1, DockEdge.Bottom, 0, new double[3], new double[3]));
    }
}

public class SystemMetricsTests
{
    [Theory]
    [InlineData(0, "0 B/s")]
    [InlineData(42, "42 B/s")]
    [InlineData(99.4, "99 B/s")]
    [InlineData(410, "0.4 KB/s")]
    [InlineData(1024, "1.0 KB/s")]
    [InlineData(13107.2, "12.8 KB/s")]
    [InlineData(102297.6, "99.9 KB/s")]
    [InlineData(131072, "128 KB/s")]
    [InlineData(1047552, "1.0 MB/s")]
    [InlineData(1572864, "1.5 MB/s")]
    [InlineData(5e12, "4657 GB/s")]
    [InlineData(-5, "0 B/s")]
    [InlineData(double.NaN, "0 B/s")]
    public void Rates_AreShortAndReadable(double bytes, string expected) => Assert.Equal(expected, SystemMetricsFormatter.FormatRate(bytes));

    [Fact]
    public void Rates_CountersAndPercentages()
    {
        Assert.Equal(1000, SystemMetricsFormatter.Rate(1000, 3000, 2));
        Assert.Equal(0, SystemMetricsFormatter.Rate(5000, 100, 1));
        Assert.Equal(0, SystemMetricsFormatter.Rate(0, 100, 0));
        Assert.Equal("↑ 0.4 KB/s", SystemMetricsFormatter.Upload(410));
        Assert.Equal("↓ 12.8 KB/s", SystemMetricsFormatter.Download(13107.2));
        // Kernel time includes idle time: 1000 kernel (600 of it idle) + 200 user → 600 busy of 1200.
        Assert.Equal(50, SystemMetricsFormatter.CpuPercent(600, 1000, 200));
        Assert.Equal(0, SystemMetricsFormatter.CpuPercent(0, 0, 0));
        Assert.Equal(0, SystemMetricsFormatter.CpuPercent(2000, 1000, 0));
        Assert.Equal(100, SystemMetricsFormatter.ClampPercent(140));
        Assert.Equal(0, SystemMetricsFormatter.ClampPercent(double.NaN));
        Assert.Equal("CPU 14%", SystemMetricsFormatter.Cpu(14));
        Assert.Equal("MEM 46%", SystemMetricsFormatter.Memory(46));
    }

    [Fact]
    public void Clock_InEachLanguage_AndTheNextMinute()
    {
        var t = new DateTime(2026, 11, 29, 8, 45, 30);
        Assert.Equal("11月29日 週日 08:45", SystemMetricsFormatter.Clock(t, "zh-TW"));
        Assert.Equal("11月29日 周日 08:45", SystemMetricsFormatter.Clock(t, "zh-CN"));
        Assert.Equal("Sun Nov 29 08:45", SystemMetricsFormatter.Clock(t, "en"));
        Assert.Equal(TimeSpan.FromSeconds(30), SystemMetricsFormatter.UntilNextMinute(t));
        Assert.Equal(TimeSpan.FromMilliseconds(50), SystemMetricsFormatter.UntilNextMinute(new DateTime(2026, 1, 1, 0, 0, 59, 990)));
    }
}

public class WeatherModelTests
{
    private const string Forecast = @"{""current"":{""time"":""2026-11-29T08:45"",""temperature_2m"":21.3,""apparent_temperature"":22.6,
        ""relative_humidity_2m"":70,""weather_code"":2,""is_day"":1},""daily"":{""temperature_2m_max"":[25.1],""temperature_2m_min"":[18.2]}}";

    [Fact]
    public void Geocoding_FindsTheFirstPlace_AndRefusesNonsense()
    {
        var place = WeatherModel.ParsePlace(@"{""results"":[{""name"":""Taipei"",""latitude"":25.05,""longitude"":121.53,""country"":""Taiwan""}]}");
        Assert.Equal(new WeatherPlace("Taipei", "Taiwan", 25.05, 121.53), place);
        Assert.Null(WeatherModel.ParsePlace(@"{""generationtime_ms"":0.5}"));
        Assert.Null(WeatherModel.ParsePlace(@"{""results"":[]}"));
        Assert.Null(WeatherModel.ParsePlace(@"{""results"":[{""name"":""X"",""latitude"":200,""longitude"":1}]}"));
        Assert.Null(WeatherModel.ParsePlace("not json"));
        Assert.Null(WeatherModel.ParsePlace(""));
        Assert.Null(WeatherModel.ParsePlace(null));
        Assert.Null(WeatherModel.ParsePlace(@"{""results"":[1]}"));
        Assert.Null(WeatherModel.ParsePlace(@"[{""results"":[]}]"));
    }

    [Fact]
    public void Forecast_IsRead_WithTodaysRange()
    {
        var at = new DateTime(2026, 11, 29, 8, 50, 0);
        var r = WeatherModel.ParseReport(Forecast, at)!;
        Assert.Equal((21.3, 22.6, 70, 2, true, at), (r.TemperatureC, r.ApparentC, r.Humidity, r.Code, r.IsDay, r.FetchedAt));
        Assert.Equal(25.1, r.MaxC);
        Assert.Equal(18.2, r.MinC);
        Assert.Equal(WeatherKind.PartlyCloudy, r.Kind);
        Assert.Null(WeatherModel.ParseReport(@"{""current"":{""weather_code"":1}}", at));
        Assert.Null(WeatherModel.ParseReport("[1,2]", at));
        var bare = WeatherModel.ParseReport(@"{""current"":{""temperature_2m"":-3}}", at)!;
        Assert.Equal((-3d, -3d, 0, true), (bare.ApparentC, bare.TemperatureC, bare.Humidity, bare.IsDay));
        Assert.Null(bare.MaxC);
    }

    [Theory]
    [InlineData(0, WeatherKind.Clear)]
    [InlineData(2, WeatherKind.PartlyCloudy)]
    [InlineData(3, WeatherKind.Cloudy)]
    [InlineData(45, WeatherKind.Fog)]
    [InlineData(53, WeatherKind.Drizzle)]
    [InlineData(63, WeatherKind.Rain)]
    [InlineData(81, WeatherKind.Rain)]
    [InlineData(75, WeatherKind.Snow)]
    [InlineData(95, WeatherKind.Thunder)]
    [InlineData(12345, WeatherKind.Cloudy)]
    public void WmoCodes_MapToTiles(int code, WeatherKind kind) => Assert.Equal(kind, WeatherModel.KindOf(code));

    [Fact]
    public void EveryKind_HasAWordInEveryLanguage()
    {
        foreach (var kind in Enum.GetValues<WeatherKind>())
            foreach (var lang in CoreText.SupportedLanguages)
            {
                var word = WeatherModel.Label(kind, true, lang);
                Assert.False(string.IsNullOrWhiteSpace(word));
                Assert.NotEqual("Weather." + kind, word);
                // Written in the language's own script.
                if (lang is "zh-TW" or "zh-CN" or "ja") Assert.Contains(word, w => w >= 0x4E00 && w <= 0x9FFF);
                if (lang == "ko") Assert.Contains(word, w => w >= 0xAC00 && w <= 0xD7A3);
                if (lang == "ru") Assert.Contains(word, w => w >= 0x0400 && w <= 0x04FF);
            }
        Assert.Equal("晴夜", WeatherModel.Label(WeatherKind.Clear, false, "zh-TW"));
        Assert.Equal("Rain", WeatherModel.Label(WeatherKind.Rain, false, "en"));
    }

    [Fact]
    public void Requests_OnlyGoToOpenMeteo_OverHttps_WithTheCityAndNothingElse()
    {
        var geo = WeatherModel.GeocodingUri("  台北 ", "zh-TW")!;
        Assert.Equal("https://geocoding-api.open-meteo.com/v1/search?name=%E5%8F%B0%E5%8C%97&count=1&language=zh&format=json", geo.AbsoluteUri);
        Assert.Null(WeatherModel.GeocodingUri("   ", "en"));
        var forecast = WeatherModel.ForecastUri(25.0478, 121.5319);
        Assert.StartsWith("https://api.open-meteo.com/v1/forecast?latitude=25.0478&longitude=121.5319&current=", forecast.AbsoluteUri);
        Assert.True(WeatherModel.IsAllowed(geo) && WeatherModel.IsAllowed(forecast));
        Assert.False(WeatherModel.IsAllowed(new Uri("http://api.open-meteo.com/v1/forecast")));
        Assert.False(WeatherModel.IsAllowed(new Uri("https://api.open-meteo.com.evil.example/v1")));
        Assert.False(WeatherModel.IsAllowed(new Uri("https://user@api.open-meteo.com/v1")));
        Assert.False(WeatherModel.IsAllowed(new Uri("https://api.open-meteo.com:8443/v1")));
        Assert.False(WeatherModel.IsAllowed(null));
        // A city with characters a URL could be broken with is escaped, and stray control characters are dropped.
        var odd = WeatherModel.GeocodingUri("Tai&pei?x=1#\u0007", "en")!;
        Assert.True(WeatherModel.IsAllowed(odd));
        Assert.Contains("name=Tai%26pei%3Fx%3D1%23&", odd.AbsoluteUri);
        Assert.Equal(WeatherModel.MaxCityLength, WeatherModel.CleanCity(new string('a', 500)).Length);
    }

    [Fact]
    public void Units_Degrees_AndRefreshing()
    {
        Assert.Equal("21°", WeatherModel.Degrees(21.3, false));
        Assert.Equal("70°", WeatherModel.Degrees(21.3, true));
        Assert.Equal("-3°", WeatherModel.Degrees(-2.6, false));
        Assert.Equal("--", WeatherModel.Degrees(null, false));
        Assert.Equal(212, WeatherModel.ToFahrenheit(100));
        var now = new DateTime(2026, 11, 29, 9, 0, 0);
        Assert.True(WeatherModel.IsStale(null, now));
        Assert.False(WeatherModel.IsStale(now.AddMinutes(-29), now));
        Assert.True(WeatherModel.IsStale(now.AddMinutes(-30), now));
        Assert.True(WeatherModel.IsStale(now.AddHours(1), now));
    }
}

public class AddonSettingsTests
{
    [Fact]
    public void NewSettings_HaveTheirDefaults_WhenMissing()
    {
        var s = JsonSerializer.Deserialize<AppSettings>("{}", JsonDefaults.Options)!.Normalize();
        Assert.Equal((DockStackStyle.Auto, DockMinimizeEffect.Genie, true), (s.DockStackStyle, s.DockMinimizeEffect, s.DockShowMinimized));
        Assert.Equal((false, TopBarVisibility.AlwaysShow, false), (s.TopBarEnabled, s.TopBarVisibility, s.TopBarAllMonitors));
        Assert.True(s.TopBarShowNetwork && s.TopBarShowSystem && s.TopBarShowShortcuts && s.TopBarShowClock);
        // Weather is off and has no place until the user turns it on and names a city.
        Assert.Equal((false, "", false), (s.DockShowWeather, s.DockWeatherCity, s.DockWeatherUseFahrenheit));
        Assert.Null(s.DockWeatherLatitude);
    }

    [Fact]
    public void DamagedValues_AreRepaired()
    {
        var s = JsonSerializer.Deserialize<AppSettings>(
            @"{ ""DockStackStyle"": 9, ""DockMinimizeEffect"": -2, ""TopBarVisibility"": 7, ""DockWeatherCity"": ""  Tokyo\u0001  "",
                ""DockWeatherLatitude"": 123, ""DockWeatherLongitude"": 10, ""DockWeatherResolvedFor"": ""Tokyo"", ""DockWeatherResolvedName"": null }",
            JsonDefaults.Options)!.Normalize();
        Assert.Equal((DockStackStyle.Auto, DockMinimizeEffect.Genie, TopBarVisibility.AlwaysShow), (s.DockStackStyle, s.DockMinimizeEffect, s.TopBarVisibility));
        Assert.Equal("Tokyo", s.DockWeatherCity);
        Assert.Null(s.DockWeatherLatitude);
        Assert.Null(s.DockWeatherLongitude);
        Assert.Equal(("", ""), (s.DockWeatherResolvedFor, s.DockWeatherResolvedName));
        var ok = JsonSerializer.Deserialize<AppSettings>(@"{ ""DockWeatherLatitude"": 25.05, ""DockWeatherLongitude"": 121.53, ""DockWeatherResolvedFor"": ""Taipei"" }",
            JsonDefaults.Options)!.Normalize();
        Assert.Equal((25.05, 121.53, "Taipei"), (ok.DockWeatherLatitude!.Value, ok.DockWeatherLongitude!.Value, ok.DockWeatherResolvedFor));
    }
}

public class GenieScaleAndTextureTests
{
    private const int N = GenieMeshMath.VertexCount;
    private static readonly PixelRect Window = new(400, 120, 800, 600);

    [Fact]
    public void ScaleEffect_StartsAsTheWindow_EndsAtTheTarget_KeepingItsShape()
    {
        var xs = new double[N];
        var ys = new double[N];
        GenieMeshMath.ComputeScale(Window, 1500, 1050, 0, xs, ys);
        Assert.Equal(400, xs[0], 6);
        Assert.Equal(120, ys[0], 6);
        Assert.Equal(1200, xs[GenieMeshMath.Columns], 6);
        Assert.Equal(720, ys[N - 1], 6);
        GenieMeshMath.ComputeScale(Window, 1500, 1050, 1, xs, ys);
        Assert.All(xs, x => Assert.Equal(1500, x, 6));
        Assert.All(ys, y => Assert.Equal(1050, y, 6));
        // Half way: still a rectangle in the window's proportions.
        GenieMeshMath.ComputeScale(Window, 1500, 1050, 0.5, xs, ys);
        var width = xs[GenieMeshMath.Columns] - xs[0];
        var height = ys[N - 1] - ys[0];
        Assert.Equal(800.0 / 600, width / height, 6);
        Assert.Equal(xs[0], xs[N - 1 - GenieMeshMath.Columns], 6);
        foreach (var t in new[] { double.NaN, -1, 2 })
        {
            GenieMeshMath.ComputeScale(new PixelRect(double.NaN, 0, -5, 10), double.NaN, 3, t, xs, ys);
            Assert.All(xs, x => Assert.True(double.IsFinite(x)));
        }
        Assert.Throws<ArgumentException>(() => GenieMeshMath.ComputeScale(Window, 0, 0, 0, new double[2], new double[2]));
    }

    [Theory]
    [InlineData(DockEdge.Bottom)]
    [InlineData(DockEdge.Left)]
    [InlineData(DockEdge.Right)]
    public void TheTexture_LinesUpWithTheWindowAtTheStart(DockEdge edge)
    {
        var xs = new double[N];
        var ys = new double[N];
        GenieMeshMath.Compute(Window, 960, 1050, edge, 0, xs, ys);
        for (var r = 0; r <= GenieMeshMath.Rows; r++)
            for (var c = 0; c <= GenieMeshMath.Columns; c++)
            {
                var i = r * (GenieMeshMath.Columns + 1) + c;
                var (u, v) = GenieMeshMath.TextureAt(r, c, edge);
                Assert.Equal((xs[i] - Window.X) / Window.Width, u, 6);
                Assert.Equal((ys[i] - Window.Y) / Window.Height, v, 6);
            }
    }
}

public class MinimizedAreaTests
{
    [Fact]
    public void TheMostRecentlyMinimised_SitsLast_AtMostSix()
    {
        var order = new MinimizedWindowOrder();
        Assert.Equal(new long[] { 10, 20 }, order.Update(new long[] { 10, 20 }));
        // 30 minimised next: listed first by the system or not, it is newer.
        Assert.Equal(new long[] { 10, 20, 30 }, order.Update(new long[] { 30, 10, 20 }));
        // 10 restored, then minimised again: it moves to the end.
        Assert.Equal(new long[] { 20, 30 }, order.Update(new long[] { 20, 30 }));
        Assert.Equal(new long[] { 20, 30, 10 }, order.Update(new long[] { 20, 30, 10 }));
        order.Forget(30);
        Assert.Equal(new long[] { 20, 10 }, order.Update(new long[] { 20, 10 }));
        var many = order.Update(new long[] { 20, 10, 1, 2, 3, 4, 5, 6, 0, 6 });
        Assert.Equal(MinimizedWindowOrder.MaxShown, many.Count);
        Assert.Equal(new long[] { 1, 2, 3, 4, 5, 6 }, many);
        Assert.Equal(8, order.Count);
        Assert.Empty(order.Update(Array.Empty<long>()));
        Assert.Equal(0, order.Count);
    }

    [Fact]
    public void BlackPictures_AreRefused_AndSizesFit()
    {
        Assert.True(GenieFrameCheck.IsNearlyBlack(new byte[400 * 300 * 4]));
        Assert.True(GenieFrameCheck.IsNearlyBlack(ReadOnlySpan<byte>.Empty));
        var dim = Enumerable.Repeat((byte)6, 200 * 4).ToArray();
        Assert.True(GenieFrameCheck.IsNearlyBlack(dim));
        var page = new byte[400 * 300 * 4];
        for (var i = 0; i < page.Length; i += 4) page[i] = page[i + 1] = page[i + 2] = 240;
        Assert.False(GenieFrameCheck.IsNearlyBlack(page));
        // A dark editor with some light text is a real picture.
        var editor = new byte[400 * 300 * 4];
        for (var i = 0; i < editor.Length; i += 4 * 9) editor[i] = editor[i + 1] = editor[i + 2] = 200;
        Assert.False(GenieFrameCheck.IsNearlyBlack(editor));
        // The alpha byte does not count.
        var alphaOnly = new byte[100 * 4];
        for (var i = 3; i < alphaOnly.Length; i += 4) alphaOnly[i] = 255;
        Assert.True(GenieFrameCheck.IsNearlyBlack(alphaOnly));

        Assert.Equal((1280, 800), GenieFrameCheck.FitWithin(2560, 1600, 1280));
        Assert.Equal((400, 225), GenieFrameCheck.FitWithin(1920, 1080, 400));
        Assert.Equal((300, 200), GenieFrameCheck.FitWithin(300, 200, 400));
        Assert.Equal((1, 1), GenieFrameCheck.FitWithin(0, 50, 400));
        Assert.Equal((1, 400), GenieFrameCheck.FitWithin(2, 4000, 400));
    }
}

public class TopBarLayoutTests
{
    [Theory]
    // mode, quiet, maximised, revealed → shown
    [InlineData(TopBarVisibility.AlwaysShow, false, true, false, true)]
    [InlineData(TopBarVisibility.AlwaysShow, true, false, true, false)]
    [InlineData(TopBarVisibility.AutoHide, false, false, false, false)]
    [InlineData(TopBarVisibility.AutoHide, false, false, true, true)]
    [InlineData(TopBarVisibility.AutoHide, true, false, true, false)]
    [InlineData(TopBarVisibility.HideWhenMaximized, false, false, false, true)]
    [InlineData(TopBarVisibility.HideWhenMaximized, false, true, false, false)]
    [InlineData(TopBarVisibility.HideWhenMaximized, false, true, true, true)]
    [InlineData(TopBarVisibility.HideWhenMaximized, true, false, false, false)]
    public void TheBar_FollowsItsMode_AndStepsAsideWhenQuiet(TopBarVisibility mode, bool quiet, bool maximized, bool revealed, bool shown) =>
        Assert.Equal(shown, TopBarLayout.IsShown(mode, quiet, maximized, revealed));

    [Fact]
    public void TheRevealStrip_IsOutOnlyWhenTheBarIsAway_AndLeavesTheCornersFree()
    {
        Assert.False(TopBarLayout.ArmsStrip(TopBarVisibility.AlwaysShow, false, false));
        Assert.True(TopBarLayout.ArmsStrip(TopBarVisibility.AutoHide, false, false));
        Assert.False(TopBarLayout.ArmsStrip(TopBarVisibility.AutoHide, false, true));
        Assert.False(TopBarLayout.ArmsStrip(TopBarVisibility.HideWhenMaximized, true, false));
        var monitor = new PixelRect(-1920, 0, 1920, 1080);
        Assert.Equal(new PixelRect(-1920, 0, 1920, 42), TopBarLayout.BarRect(monitor, 1.5));
        Assert.Equal(new PixelRect(-1920, 0, 1920, 28), TopBarLayout.BarRect(monitor, double.NaN));
        var strip = TopBarLayout.RevealStrip(monitor, 1.5);
        Assert.Equal(-1920 + 108, strip.X);
        Assert.Equal(1920 - 216, strip.Width);
        Assert.Equal(0, strip.Y);
        Assert.Equal(3, strip.Height);
        Assert.Equal(28, TopBarLayout.Height);
    }

    [Fact]
    public void ProgramNames_AreWhatPeopleCallThem()
    {
        Assert.Equal("Google Chrome", TopBarLayout.AppName(" Google Chrome ", "Google Chrome", @"C:\Program Files\Google\Chrome\Application\chrome.exe"));
        Assert.Equal("記事本", TopBarLayout.AppName("記事本", "Microsoft® Windows® Operating System", @"C:\Windows\notepad.exe"));
        Assert.Equal("Tool Suite", TopBarLayout.AppName("  ", "Tool Suite", @"D:\Tools\suite.exe"));
        Assert.Equal("putty", TopBarLayout.AppName(null, null, @"D:\Tools\putty.exe"));
        Assert.Equal("", TopBarLayout.AppName(null, "", null));
        var longName = TopBarLayout.AppName(new string('A', 80), null, null);
        Assert.Equal(TopBarLayout.MaxNameLength + 1, longName.Length);
        Assert.EndsWith("…", longName);
    }
}
