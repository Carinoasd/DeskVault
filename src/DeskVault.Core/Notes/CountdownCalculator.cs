using DeskVault.Core.Models;

namespace DeskVault.Core.Notes;

/// <summary>Countdown maths: days remaining, warning level, progress and period roll-over.</summary>
public static class CountdownCalculator
{
    public const int WarningDays = 7;
    public const int CriticalDays = 3;

    public static int DaysRemaining(CountdownItem item, DateTime today) => (item.TargetDate.Date - today.Date).Days;

    public static CountdownSeverity Severity(CountdownItem item, DateTime today)
    {
        var days = DaysRemaining(item, today);
        if (days <= AlertDaysOf(item)) return CountdownSeverity.Critical;
        if (days <= WarnDaysOf(item)) return CountdownSeverity.Warning;
        return CountdownSeverity.Normal;
    }

    /// <summary>Days before the date when the item turns orange: its own setting, else <see cref="WarningDays"/>.</summary>
    public static int WarnDaysOf(CountdownItem item) => item.WarnDays > 0 ? Math.Min(item.WarnDays, 3650) : WarningDays;

    /// <summary>Days before the date when the item turns red (never more than the orange days).</summary>
    public static int AlertDaysOf(CountdownItem item) => Math.Min(item.AlertDays > 0 ? item.AlertDays : CriticalDays, WarnDaysOf(item));

    /// <summary>Elapsed fraction of the current period (0..1).</summary>
    public static double Progress(CountdownItem item, DateTime today)
    {
        var end = item.TargetDate.Date;
        var start = item.Recurrence switch
        {
            Recurrence.Monthly => PreviousOccurrence(end, Recurrence.Monthly, AnchorOf(item)),
            Recurrence.Yearly => PreviousOccurrence(end, Recurrence.Yearly, AnchorOf(item)),
            _ => (item.LastCompletedAt ?? item.CreatedAt).Date,
        };
        if (start >= end) return today.Date >= end ? 1 : 0;
        var total = (end - start).TotalDays;
        var elapsed = (today.Date - start).TotalDays;
        return Math.Clamp(elapsed / total, 0, 1);
    }

    public static int AnchorOf(CountdownItem item) => item.AnchorDay is >= 1 and <= 31 ? item.AnchorDay : item.TargetDate.Day;

    public static DateTime NextOccurrence(DateTime current, Recurrence recurrence, int anchorDay)
    {
        return recurrence switch
        {
            Recurrence.Monthly => WithDay(current.AddMonths(1), anchorDay),
            Recurrence.Yearly => WithDay(new DateTime(current.Year + 1, current.Month, 1), anchorDay),
            _ => current,
        };
    }

    public static DateTime PreviousOccurrence(DateTime current, Recurrence recurrence, int anchorDay)
    {
        return recurrence switch
        {
            Recurrence.Monthly => WithDay(new DateTime(current.Year, current.Month, 1).AddMonths(-1), anchorDay),
            Recurrence.Yearly => WithDay(new DateTime(current.Year - 1, current.Month, 1), anchorDay),
            _ => current,
        };
    }

    private static DateTime WithDay(DateTime monthDate, int anchorDay)
    {
        var day = Math.Min(Math.Max(1, anchorDay), DateTime.DaysInMonth(monthDate.Year, monthDate.Month));
        return new DateTime(monthDate.Year, monthDate.Month, day);
    }

    /// <summary>
    /// "Done / renewed": one-off items are marked completed; recurring items roll forward to the next period
    /// (repeating until the new date is today or later).
    /// </summary>
    public static void Complete(CountdownItem item, DateTime today)
    {
        item.LastCompletedAt = today.Date;
        if (item.Recurrence == Recurrence.Once)
        {
            item.IsCompleted = true;
            return;
        }
        var anchor = AnchorOf(item);
        item.AnchorDay = anchor;
        var next = NextOccurrence(item.TargetDate.Date, item.Recurrence, anchor);
        var guard = 0;
        while (next < today.Date && guard++ < 1200) next = NextOccurrence(next, item.Recurrence, anchor);
        item.TargetDate = next;
        item.IsCompleted = false;
    }

    /// <summary>Items that need attention at start-up (≤ 7 days left or overdue).</summary>
    public static IReadOnlyList<CountdownItem> DueSoon(IEnumerable<CountdownItem> items, DateTime today, int withinDays = WarningDays) =>
        items.Where(i => !i.IsCompleted && DaysRemaining(i, today) <= withinDays)
            .OrderBy(i => i.TargetDate)
            .ToList();
}

public static class ChecklistOps
{
    public static void Toggle(ChecklistItem item, bool done, DateTime now)
    {
        item.IsDone = done;
        item.DoneAt = done ? now : null;
    }

    /// <summary>Returns the ids of completed items that "clean up completed" removes.</summary>
    public static IReadOnlyList<long> CompletedIds(IEnumerable<ChecklistItem> items) =>
        items.Where(i => i.IsDone).Select(i => i.Id).ToList();
}
