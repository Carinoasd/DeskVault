using System.Globalization;

namespace DeskVault.Core.Dock;

/// <summary>
/// Turns the raw counters the top bar reads once a second (system times, memory load, network byte counters) into the
/// short texts it shows: "↑ 0.4 KB/s", "CPU 14%", "MEM 46%", "11月29日 週日 08:45". Pure arithmetic and formatting.
/// </summary>
public static class SystemMetricsFormatter
{
    private static readonly string[] Units = { "B/s", "KB/s", "MB/s", "GB/s" };

    /// <summary>
    /// "0 B/s", "42 B/s", "0.4 KB/s", "12.8 KB/s", "128 KB/s", "1.5 MB/s": bytes below 100, then KB, MB and GB with one
    /// decimal below 100 and none above, never more than three digits before the point (so the bar does not jitter).
    /// </summary>
    public static string FormatRate(double bytesPerSecond)
    {
        if (!double.IsFinite(bytesPerSecond) || bytesPerSecond < 0) bytesPerSecond = 0;
        if (bytesPerSecond < 99.5) return Math.Round(bytesPerSecond).ToString("0", CultureInfo.InvariantCulture) + " " + Units[0];
        var value = bytesPerSecond / 1024;
        var unit = 1;
        while (value >= 999.5 && unit < Units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        var text = value < 99.95 ? value.ToString("0.0", CultureInfo.InvariantCulture) : value.ToString("0", CultureInfo.InvariantCulture);
        return text + " " + Units[unit];
    }

    /// <summary>
    /// Bytes per second between two readings of a byte counter. A counter that went backwards (an adapter that was
    /// reset or removed) or a zero interval gives 0, never a negative or infinite rate.
    /// </summary>
    public static double Rate(long previousBytes, long currentBytes, double seconds)
    {
        if (seconds <= 0 || !double.IsFinite(seconds) || currentBytes < previousBytes) return 0;
        return (currentBytes - previousBytes) / seconds;
    }

    /// <summary>
    /// CPU use in percent from the changes of GetSystemTimes' idle, kernel and user times (kernel time includes idle
    /// time). Clamped to 0–100; 0 when nothing elapsed.
    /// </summary>
    public static int CpuPercent(ulong idleDelta, ulong kernelDelta, ulong userDelta)
    {
        var total = (double)kernelDelta + userDelta;
        if (total <= 0) return 0;
        var busy = total - idleDelta;
        return ClampPercent(busy / total * 100);
    }

    /// <summary>A percentage rounded and clamped to 0–100 (NaN gives 0).</summary>
    public static int ClampPercent(double percent) =>
        double.IsFinite(percent) ? (int)Math.Round(Math.Clamp(percent, 0, 100), MidpointRounding.AwayFromZero) : 0;

    public static string Cpu(int percent) => "CPU " + ClampPercent(percent).ToString(CultureInfo.InvariantCulture) + "%";

    public static string Memory(int percent) => "MEM " + ClampPercent(percent).ToString(CultureInfo.InvariantCulture) + "%";

    public static string Upload(double bytesPerSecond) => "↑ " + FormatRate(bytesPerSecond);

    public static string Download(double bytesPerSecond) => "↓ " + FormatRate(bytesPerSecond);

    /// <summary>
    /// Date, short weekday and 24-hour time as each language writes them: "11月29日 週日 08:45" (Traditional Chinese),
    /// "11月29日 周日 08:45" (Simplified), "Sun Nov 29 08:45" (English), "12月1日(火) 11:34" (Japanese),
    /// "12월 1일 (화) 11:34" (Korean), "Di., 1. Dez. 11:34" (German), "вт, 1 дек. 11:34" (Russian),
    /// "mar., 1 dic. 11:34" (Spanish), "ter., 1 de dez. 11:34" (Portuguese), "mar. 1 déc. 11:34" (French).
    /// </summary>
    public static string Clock(DateTime now, string language)
    {
        var time = now.ToString("HH:mm", CultureInfo.InvariantCulture);
        var lang = Infrastructure.CoreText.Normalize(language);
        string Text(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
        switch (lang)
        {
            case Infrastructure.CoreText.TraditionalChinese:
            case Infrastructure.CoreText.SimplifiedChinese:
                var day = "日一二三四五六"[(int)now.DayOfWeek];
                var week = lang == Infrastructure.CoreText.SimplifiedChinese ? "周" : "週";
                return Text($"{now.Month}月{now.Day}日 {week}{day} {time}");
            case Infrastructure.CoreText.English:
                return now.ToString("ddd MMM d", CultureInfo.InvariantCulture) + " " + time;
        }
        var wd = DateWords.Weekday(lang, now.DayOfWeek);
        return lang switch
        {
            Infrastructure.CoreText.Japanese => Text($"{now.Month}月{now.Day}日({wd}) {time}"),
            Infrastructure.CoreText.Korean => Text($"{now.Month}월 {now.Day}일 ({wd}) {time}"),
            Infrastructure.CoreText.German => Text($"{wd}, {now.Day}. {DateWords.DateMonth(lang, now.Month)} {time}"),
            Infrastructure.CoreText.BrazilianPortuguese => Text($"{wd}, {now.Day} de {DateWords.DateMonth(lang, now.Month)} {time}"),
            Infrastructure.CoreText.French => Text($"{wd} {now.Day} {DateWords.DateMonth(lang, now.Month)} {time}"),
            _ => Text($"{wd}, {now.Day} {DateWords.DateMonth(lang, now.Month)} {time}"), // Russian, Spanish
        };
    }

    /// <summary>Time to the next whole minute (at least 50 ms), so the clock turns over on the minute.</summary>
    public static TimeSpan UntilNextMinute(DateTime now)
    {
        var next = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0, now.Kind).AddMinutes(1);
        var left = next - now;
        return left < TimeSpan.FromMilliseconds(50) ? TimeSpan.FromMilliseconds(50) : left;
    }
}
