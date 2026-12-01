using DeskVault.Core.Infrastructure;
using DeskVault.Core.Models;

namespace DeskVault.Core.Dock;

/// <summary>An open top-level window of a program, as the dock sees it.</summary>
public sealed record DockRunningWindow(IntPtr Handle, string ExePath, string Title, bool IsMinimized);

/// <summary>One icon of the middle section: a pinned entry, a running program, or both.</summary>
public sealed class DockEntry
{
    public DockEntry(DockItem? pinned, string? exePath)
    {
        Pinned = pinned;
        ExePath = exePath;
    }

    public DockItem? Pinned { get; }

    /// <summary>Program whose windows belong to this icon (null for a pinned document or folder).</summary>
    public string? ExePath { get; }

    /// <summary>Open windows, front-most first.</summary>
    public List<DockRunningWindow> Windows { get; } = new();

    public bool IsRunning => Windows.Count > 0;

    /// <summary>One of the windows is the foreground window.</summary>
    public bool IsActive { get; set; }

    /// <summary>What the icon opens: the pinned path, or the program of a running, unpinned icon.</summary>
    public string LaunchPath => Pinned?.Path ?? ExePath ?? "";
}

/// <summary>What a left click on a middle-section icon does.</summary>
public enum DockClickAction { Launch, Activate, Minimize, CycleNext }

/// <summary>
/// The middle section of the dock: pinned entries in their stored order, each with its open windows, followed by
/// running programs that are not pinned (one icon per program, however many windows). Pure and deterministic.
/// </summary>
public static class DockModel
{
    /// <summary>Dragging a pinned icon this far (DIP) outside the dock and letting go unpins it.</summary>
    public const double UnpinDistance = 60;

    /// <param name="pinned">Stored dock items (stacks are ignored here).</param>
    /// <param name="running">Open windows, front-most first.</param>
    /// <param name="resolveExe">The program a pinned path starts (a .lnk's target exe), or null when it is not a program.</param>
    /// <param name="previousRunningOrder">Program paths of the running icons shown before, so they keep their places.</param>
    public static List<DockEntry> Merge(IReadOnlyList<DockItem> pinned, IReadOnlyList<DockRunningWindow> running, IntPtr foreground,
        Func<string, string?> resolveExe, IReadOnlyList<string> previousRunningOrder, bool showRunning)
    {
        var entries = new List<DockEntry>();
        var byExe = new Dictionary<string, DockEntry>(StringComparer.OrdinalIgnoreCase);
        var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in pinned)
        {
            if (item.Kind != DockItemKind.App || string.IsNullOrWhiteSpace(item.Path) || !seenPaths.Add(Normal(item.Path))) continue;
            var exe = IsProgram(item.Path) ? item.Path : resolveExe(item.Path);
            var key = exe == null ? null : Normal(exe);
            var entry = new DockEntry(item, exe);
            entries.Add(entry);
            if (key != null) byExe.TryAdd(key, entry);
        }

        var unpinned = new List<DockEntry>();
        foreach (var w in running)
        {
            if (string.IsNullOrWhiteSpace(w.ExePath)) continue;
            var key = Normal(w.ExePath);
            if (!byExe.TryGetValue(key, out var entry))
            {
                if (!showRunning) continue;
                entry = new DockEntry(null, w.ExePath);
                byExe[key] = entry;
                unpinned.Add(entry);
            }
            if (entry.Windows.All(x => x.Handle != w.Handle)) entry.Windows.Add(w);
        }

        // Running icons keep the place they had; newcomers go to the end in the order they appeared.
        var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < previousRunningOrder.Count; i++) rank.TryAdd(Normal(previousRunningOrder[i]), i);
        var ordered = unpinned
            .Select((e, i) => (e, i))
            .OrderBy(t => rank.TryGetValue(Normal(t.e.ExePath!), out var r) ? r : int.MaxValue)
            .ThenBy(t => t.i)
            .Select(t => t.e);
        entries.AddRange(ordered);

        foreach (var e in entries) e.IsActive = foreground != IntPtr.Zero && e.Windows.Any(w => w.Handle == foreground);
        return entries;
    }

    /// <summary>Program path of each running icon that is not pinned, in dock order (pass back as the previous order).</summary>
    public static List<string> RunningOrder(IEnumerable<DockEntry> entries) =>
        entries.Where(e => e.Pinned == null && e.ExePath != null).Select(e => e.ExePath!).ToList();

    public static DockClickAction ClickAction(DockEntry entry)
    {
        if (!entry.IsRunning) return DockClickAction.Launch;
        if (!entry.IsActive) return DockClickAction.Activate;
        return entry.Windows.Count > 1 ? DockClickAction.CycleNext : entry.Windows[0].IsMinimized ? DockClickAction.Activate : DockClickAction.Minimize;
    }

    /// <summary>The window after <paramref name="current"/> (wrapping around); the first one when it is not in the list.</summary>
    public static DockRunningWindow? NextWindow(IReadOnlyList<DockRunningWindow> windows, IntPtr current)
    {
        if (windows.Count == 0) return null;
        for (var i = 0; i < windows.Count; i++)
            if (windows[i].Handle == current) return windows[(i + 1) % windows.Count];
        return windows[0];
    }

    /// <summary>Order after moving the entry at <paramref name="from"/> to <paramref name="to"/> (both clamped).</summary>
    public static List<long> Move(IReadOnlyList<long> ids, int from, int to)
    {
        var list = ids.ToList();
        if (list.Count == 0 || from < 0 || from >= list.Count) return list;
        var id = list[from];
        list.RemoveAt(from);
        list.Insert(Math.Clamp(to, 0, list.Count), id);
        return list;
    }

    /// <summary>Index a dragged icon lands on from its centre along the row (resting slot length).</summary>
    public static int DropIndex(double position, double slotLength, int count)
    {
        if (count <= 0 || slotLength <= 0 || !double.IsFinite(position)) return 0;
        return Math.Clamp((int)Math.Floor(position / slotLength), 0, count - 1);
    }

    public static bool ShouldUnpin(double distanceOutside) => distanceOutside > UnpinDistance;

    /// <summary>Paths worth pinning when dropped on the dock: programs, shortcuts, scripts and folders.</summary>
    public static bool IsPinnable(string path, bool isDirectory) =>
        isDirectory || Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".lnk" or ".url" or ".bat" or ".cmd" or ".ps1" or ".msc" or ".rdp";

    public static bool IsProgram(string path) => string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase);

    private static string Normal(string path)
    {
        try
        {
            return Path.GetFullPath(path).TrimEnd('\\', '/');
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path.TrimEnd('\\', '/');
        }
    }
}

/// <summary>Number on the dashboard icon's badge: due reminders plus files waiting to be tidied, "99+" above 99.</summary>
public static class DockBadge
{
    public static string? Text(int count) => count <= 0 ? null : count > 99 ? "99+" : count.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>The stack pop-up: the newest entries of a folder first.</summary>
public static class DockStack
{
    public const int MaxEntries = 24;

    /// <summary>Arrow-key move in a grid of <paramref name="count"/> tiles with <paramref name="columns"/> columns (stays put at the edges).</summary>
    public static int MoveInGrid(int current, int count, int columns, Layout.NavDirection direction)
    {
        if (count <= 0) return -1;
        columns = Math.Max(1, columns);
        if (current < 0 || current >= count) return 0;
        var next = direction switch
        {
            Layout.NavDirection.Left => current - 1,
            Layout.NavDirection.Right => current + 1,
            Layout.NavDirection.Up => current - columns,
            Layout.NavDirection.Down => current + columns,
            Layout.NavDirection.Home => 0,
            _ => count - 1,
        };
        if (direction == Layout.NavDirection.Down && next >= count && current / columns < (count - 1) / columns) next = count - 1;
        return next < 0 || next >= count ? current : next;
    }

    public static List<string> Newest(IEnumerable<(string Path, DateTime Modified)> entries, int max = MaxEntries) =>
        entries.OrderByDescending(e => e.Modified).ThenBy(e => e.Path, StringComparer.OrdinalIgnoreCase).Take(max).Select(e => e.Path).ToList();

    /// <summary>Visible entries of a folder (no hidden or system files), newest first; empty when it cannot be read.</summary>
    public static List<string> ReadFolder(string folder, int max = MaxEntries)
    {
        try
        {
            var dir = new DirectoryInfo(folder);
            if (!dir.Exists) return new List<string>();
            var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.System, RecurseSubdirectories = false };
            return Newest(dir.EnumerateFileSystemInfos("*", options).Select(i => (i.FullName, i.LastWriteTime)), max);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
            AppLogger.Warn("Stack folder could not be read: " + folder, ex);
            return new List<string>();
        }
    }
}

/// <summary>The live calendar icon: the month strip text and when the date changes next.</summary>
public static class DockCalendar
{
    /// <summary>
    /// The month strip: "12月" (Chinese, Japanese), "12월" (Korean), "DEC" (English), "Dez." (German), "дек." (Russian),
    /// "dic." (Spanish), "dez." (Portuguese), "déc." (French).
    /// </summary>
    public static string MonthLabel(DateTime date, string language)
    {
        var month = date.Month.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return Infrastructure.CoreText.Normalize(language) switch
        {
            Infrastructure.CoreText.TraditionalChinese or Infrastructure.CoreText.SimplifiedChinese or Infrastructure.CoreText.Japanese => month + "月",
            Infrastructure.CoreText.Korean => month + "월",
            Infrastructure.CoreText.English => date.ToString("MMM", System.Globalization.CultureInfo.InvariantCulture).ToUpperInvariant(),
            var european => DateWords.CalendarMonth(european, date.Month),
        };
    }

    /// <summary>Time until the next midnight (at least one second, so a timer never spins).</summary>
    public static TimeSpan UntilMidnight(DateTime now)
    {
        var left = now.Date.AddDays(1) - now;
        return left < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : left;
    }
}
