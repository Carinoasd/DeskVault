using System.Globalization;
using System.Text;
using DeskVault.Core.Models;

namespace DeskVault.Core.Notes;

/// <summary>Localised words used in an exported note.</summary>
/// <param name="DaysFormat">"{0} days left" style text for a date in the future.</param>
/// <param name="OverdueFormat">"{0} days overdue" style text for a date in the past.</param>
public sealed record NoteMarkdownLabels(string Untitled, string Checklist, string Countdowns, string Today, string DaysFormat, string OverdueFormat);

/// <summary>A note as a Markdown file: title, memo, to-do list with check boxes, and the dates with their days left.</summary>
public static class NoteMarkdown
{
    public static string Export(StickyNote note, IReadOnlyList<ChecklistItem> checklist, IReadOnlyList<CountdownItem> countdowns, DateTime today,
        NoteMarkdownLabels labels)
    {
        var sb = new StringBuilder();
        var title = OneLine(note.Title);
        sb.Append("# ").Append(title.Length > 0 ? title : labels.Untitled).Append('\n');
        var body = note.BodyText.Replace("\r\n", "\n").TrimEnd();
        if (body.Length > 0) sb.Append('\n').Append(body).Append('\n');
        if (checklist.Count > 0)
        {
            sb.Append("\n## ").Append(labels.Checklist).Append("\n\n");
            foreach (var item in checklist.OrderBy(c => c.SortOrder).ThenBy(c => c.Id))
                sb.Append(item.IsDone ? "- [x] " : "- [ ] ").Append(OneLine(item.Text)).Append('\n');
        }
        if (countdowns.Count > 0)
        {
            sb.Append("\n## ").Append(labels.Countdowns).Append("\n\n");
            foreach (var c in countdowns.OrderBy(c => c.TargetDate).ThenBy(c => c.Id))
            {
                var days = CountdownCalculator.DaysRemaining(c, today);
                var when = days == 0 ? labels.Today
                    : days > 0 ? string.Format(CultureInfo.CurrentCulture, labels.DaysFormat, days)
                    : string.Format(CultureInfo.CurrentCulture, labels.OverdueFormat, -days);
                sb.Append("- ").Append(c.IsCompleted ? "~~" : "").Append(OneLine(c.Title)).Append(c.IsCompleted ? "~~" : "")
                    .Append(" — ").Append(c.TargetDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append(" (").Append(when).Append(')');
                if (!string.IsNullOrWhiteSpace(c.Memo)) sb.Append(" · ").Append(OneLine(c.Memo));
                sb.Append('\n');
            }
        }
        return sb.ToString();
    }

    /// <summary>A safe file name for the export (the note title, or the fallback).</summary>
    public static string FileName(StickyNote note, string fallback)
    {
        var name = OneLine(note.Title);
        foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        name = name.Trim().TrimEnd('.');
        if (name.Length > 80) name = name[..80];
        return (name.Length > 0 ? name : fallback) + ".md";
    }

    private static string OneLine(string? text) => (text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
}
