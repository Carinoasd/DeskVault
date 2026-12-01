using DeskVault.Core.Infrastructure;

namespace DeskVault.Core.Dock;

/// <summary>
/// Short month and weekday names for the dock's calendar tile and the top bar clock in the European interface
/// languages. They are written out here instead of taken from the OS culture data, which differs between Windows
/// versions (NLS / ICU), so the dock and the top bar look the same on every computer.
/// </summary>
internal static class DateWords
{
    /// <summary>Month on the calendar tile (nominative in Russian: "май", "июнь").</summary>
    private static readonly Dictionary<string, string[]> CalendarMonths = new(StringComparer.Ordinal)
    {
        [CoreText.German] = new[] { "Jan.", "Feb.", "März", "Apr.", "Mai", "Juni", "Juli", "Aug.", "Sept.", "Okt.", "Nov.", "Dez." },
        [CoreText.Russian] = new[] { "янв.", "февр.", "март", "апр.", "май", "июнь", "июль", "авг.", "сент.", "окт.", "нояб.", "дек." },
        [CoreText.Spanish] = new[] { "ene.", "feb.", "mar.", "abr.", "may.", "jun.", "jul.", "ago.", "sept.", "oct.", "nov.", "dic." },
        [CoreText.BrazilianPortuguese] = new[] { "jan.", "fev.", "mar.", "abr.", "mai.", "jun.", "jul.", "ago.", "set.", "out.", "nov.", "dez." },
        [CoreText.French] = new[] { "janv.", "févr.", "mars", "avr.", "mai", "juin", "juil.", "août", "sept.", "oct.", "nov.", "déc." },
    };

    /// <summary>Month inside a date ("1 дек."; genitive in Russian: "1 мая").</summary>
    private static readonly Dictionary<string, string[]> DateMonths = new(StringComparer.Ordinal)
    {
        [CoreText.German] = CalendarMonths[CoreText.German],
        [CoreText.Russian] = new[] { "янв.", "февр.", "мар.", "апр.", "мая", "июн.", "июл.", "авг.", "сент.", "окт.", "нояб.", "дек." },
        [CoreText.Spanish] = CalendarMonths[CoreText.Spanish],
        [CoreText.BrazilianPortuguese] = CalendarMonths[CoreText.BrazilianPortuguese],
        [CoreText.French] = CalendarMonths[CoreText.French],
    };

    /// <summary>Weekdays, Sunday first.</summary>
    private static readonly Dictionary<string, string[]> Weekdays = new(StringComparer.Ordinal)
    {
        [CoreText.Japanese] = new[] { "日", "月", "火", "水", "木", "金", "土" },
        [CoreText.Korean] = new[] { "일", "월", "화", "수", "목", "금", "토" },
        [CoreText.German] = new[] { "So.", "Mo.", "Di.", "Mi.", "Do.", "Fr.", "Sa." },
        [CoreText.Russian] = new[] { "вс", "пн", "вт", "ср", "чт", "пт", "сб" },
        [CoreText.Spanish] = new[] { "dom.", "lun.", "mar.", "mié.", "jue.", "vie.", "sáb." },
        [CoreText.BrazilianPortuguese] = new[] { "dom.", "seg.", "ter.", "qua.", "qui.", "sex.", "sáb." },
        [CoreText.French] = new[] { "dim.", "lun.", "mar.", "mer.", "jeu.", "ven.", "sam." },
    };

    public static string CalendarMonth(string language, int month) => CalendarMonths[language][month - 1];

    public static string DateMonth(string language, int month) => DateMonths[language][month - 1];

    public static string Weekday(string language, DayOfWeek day) => Weekdays[language][(int)day];
}
