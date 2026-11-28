using System.Windows;
using System.Windows.Threading;
using DeskVault.App.Controls;
using DeskVault.App.ViewModels;
using DeskVault.App.Views;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Layout;
using DeskVault.Core.Models;
using DeskVault.Core.Notes;

namespace DeskVault.App.Services;

/// <summary>Owns the sticky note windows; follows Alt+H together with the shelves.</summary>
public sealed class NoteWindowManager : IDisposable
{
    private readonly Dictionary<long, (StickyNoteWindow Window, StickyNoteViewModel Vm)> _open = new();
    private readonly DispatcherTimer _refreshTimer;
    private DateTime _lastDay = DateTime.Today;
    private bool _visible = true;

    public NoteWindowManager()
    {
        _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(5) };
        _refreshTimer.Tick += (_, _) =>
        {
            if (DateTime.Today != _lastDay)
            {
                _lastDay = DateTime.Today;
                foreach (var (_, vm) in _open.Values) vm.RefreshCountdownTexts();
            }
        };
        LayoutService.ExtraWindows.Add(() => _open.Select(kv => ("note", kv.Key, (DesktopGlassWindow)kv.Value.Window)));
        AppHost.Current.SettingsChanged += (_, _) => ApplySettings();
        Loc.LanguageChanged += (_, _) =>
        {
            foreach (var (_, vm) in _open.Values) vm.RefreshCountdownTexts();
        };
        CountdownEvents.Changed += (_, _) =>
        {
            foreach (var (_, vm) in _open.Values) vm.ReloadCountdowns();
        };
    }

    public IEnumerable<StickyNoteViewModel> ViewModels => _open.Values.Select(v => v.Vm);

    public bool AreVisible => _visible;

    public void LoadAll()
    {
        Sync();
        _refreshTimer.Start();
    }

    public void Sync()
    {
        var settings = AppHost.Current.Settings;
        foreach (var (_, openVm) in _open.Values) openVm.Flush();
        var notes = AppHost.Current.Repository.GetNotes().Where(n => n.IsVisible).ToDictionary(n => n.Id);
        foreach (var id in _open.Keys.Where(id => !notes.ContainsKey(id)).ToList())
        {
            _open[id].Window.Close();
            _open.Remove(id);
        }
        foreach (var note in notes.Values)
        {
            if (_open.TryGetValue(note.Id, out var existing))
            {
                existing.Vm.Load(note);
                existing.Window.ApplyOptions(settings, note);
                continue;
            }
            var vm = new StickyNoteViewModel(note);
            var window = new StickyNoteWindow(vm) { OtherBounds = () => OtherBounds(note.Id) };
            window.ApplyOptions(settings, note);
            var monitors = AppHost.Current.Layout?.Monitors;
            var bounds = monitors == null || monitors.Count == 0 ? note.Bounds : ScreenClamp.Clamp(note.Bounds, monitors);
            window.Initialize(bounds, note.IsCollapsed);
            _open[note.Id] = (window, vm);
            if (_visible && settings.NotesEnabled) window.Show();
        }
    }

    private static IEnumerable<PixelRect> OtherBounds(long excludeId) =>
        LayoutService.AllWindows().Where(w => !(w.Kind == "note" && w.Id == excludeId) && w.Window.IsVisible)
            .Select(w => w.Window.CurrentPhysicalBounds());

    public void SetAllVisible(bool visible)
    {
        _visible = visible;
        var enabled = AppHost.Current.Settings.NotesEnabled;
        foreach (var (w, vm) in _open.Values)
        {
            if (visible && enabled) w.Show();
            else
            {
                vm.Flush();
                w.Hide();
            }
        }
    }

    private void ApplySettings()
    {
        var settings = AppHost.Current.Settings;
        foreach (var (w, vm) in _open.Values)
        {
            w.ApplyOptions(settings, vm.Note);
            if (_visible && settings.NotesEnabled && !w.IsVisible) w.Show();
            else if (!settings.NotesEnabled && w.IsVisible) w.Hide();
        }
    }

    /// <summary>Start-up reminder for cards that are due within 7 days or overdue.</summary>
    public void ShowStartupReminder(Action? openDetails)
    {
        if (!AppHost.Current.Settings.CountdownReminderOnStartup) return;
        var due = CountdownCalculator.DueSoon(AppHost.Current.Repository.GetAllCountdowns(), DateTime.Today);
        if (due.Count == 0) return;
        var lines = due.Take(3).Select(c =>
        {
            var days = CountdownCalculator.DaysRemaining(c, DateTime.Today);
            var when = days > 0 ? Loc.F("S.Count.DaysLeft", days) : days == 0 ? Loc.T("S.Count.DueToday") : Loc.F("S.Count.Overdue", -days);
            return $"• {c.Title}　{when}";
        }).ToList();
        if (due.Count > 3) lines.Add(Loc.F("S.Count.AndMore", due.Count - 3));
        var actions = new List<ToastAction>();
        if (openDetails != null) actions.Add(new ToastAction(Loc.T("S.Toast.View"), openDetails, true));
        ToastService.Show(Loc.F("S.Count.ReminderTitle", due.Count), string.Join("\n", lines), actions, TimeSpan.FromSeconds(10));
    }

    public void Dispose()
    {
        _refreshTimer.Stop();
        foreach (var (w, vm) in _open.Values)
        {
            vm.Flush();
            w.Close();
        }
        _open.Clear();
    }
}

/// <summary>Note box operations shared by note windows, shelves and the dashboard.</summary>
public static class NoteCommands
{
    public static StickyNote Create(string? title = null)
    {
        var layout = AppHost.Current.Layout;
        var work = layout?.PrimaryWorkArea ?? new PixelRect(0, 0, 1920, 1040);
        var scale = layout?.PrimaryScale ?? 1;
        var n = AppHost.Current.Repository.GetNotes().Count;
        var note = new StickyNote
        {
            Title = title ?? CoreText.Get("Note.New"),
            Width = 320 * scale,
            Height = 380 * scale,
            X = work.Right - (340 + n * 32) * scale,
            Y = work.Top + (24 + n * 32) * scale,
        };
        AppHost.Current.Repository.InsertNote(note);
        AppHost.Current.Notes?.Sync();
        return note;
    }

    public static StickyNote? CreateInteractive()
    {
        var name = InputDialog.Ask(Loc.T("S.Note.NewPrompt"), CoreText.Get("Note.New"));
        return name == null ? null : Create(name);
    }

    public static void Rename(StickyNote note)
    {
        var name = InputDialog.Ask(Loc.T("S.Note.RenamePrompt"), note.Title);
        if (name == null) return;
        note.Title = name;
        AppHost.Current.Repository.UpdateNote(note);
        AppHost.Current.Notes?.Sync();
    }

    public static void Delete(StickyNote note)
    {
        if (!InputDialog.Confirm(Loc.F("S.Note.DeleteConfirm", note.Title), Loc.T("S.Note.DeleteDetail"), Loc.T("S.Common.Delete"), danger: true)) return;
        AppHost.Current.Repository.DeleteNote(note.Id);
        AppHost.Current.Notes?.Sync();
        CountdownEvents.RaiseChanged();
    }

    /// <summary>The coloured strip along the note's top edge.</summary>
    public static void SetColor(StickyNote note, NoteColor color)
    {
        note.Color = color;
        AppHost.Current.Repository.UpdateNote(note);
        Resync(note);
    }

    /// <summary>Saves the note as a Markdown file (title, memo, to-do list with check boxes, dates with days left).</summary>
    public static void ExportMarkdown(StickyNote note)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Filter = "Markdown (*.md)|*.md",
            FileName = Core.Notes.NoteMarkdown.FileName(note, Loc.T("S.Md.Untitled")),
            Title = Loc.T("S.Note.ExportMd"),
        };
        if (dlg.ShowDialog() != true) return;
        var repo = AppHost.Current.Repository;
        var labels = new Core.Notes.NoteMarkdownLabels(Loc.T("S.Md.Untitled"), Loc.T("S.Md.Checklist"), Loc.T("S.Md.Countdowns"),
            Loc.T("S.Md.Today"), Loc.T("S.Md.DaysLeft"), Loc.T("S.Md.Overdue"));
        var text = Core.Notes.NoteMarkdown.Export(note, repo.GetChecklist(note.Id), repo.GetCountdowns(note.Id), DateTime.Today, labels);
        try
        {
            System.IO.File.WriteAllText(dlg.FileName, text, new System.Text.UTF8Encoding(false));
            ToastService.ShowInfo(Loc.T("S.Note.Exported"), dlg.FileName);
        }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
        {
            Core.Infrastructure.AppLogger.Warn("Note export failed", ex);
            ToastService.ShowInfo(Loc.T("S.Note.ExportFailed"), ex.Message);
        }
    }

    public static void SetAutoCollapse(StickyNote note, bool auto)
    {
        note.AutoCollapse = auto;
        if (auto) note.IsCollapsed = true;
        AppHost.Current.Repository.UpdateNote(note);
        Resync(note);
    }

    public static void SetLocked(StickyNote note, bool locked)
    {
        note.IsLocked = locked;
        AppHost.Current.Repository.UpdateNote(note);
        Resync(note);
    }

    private static void Resync(StickyNote note)
    {
        var mgr = AppHost.Current.Notes;
        if (mgr == null) return;
        mgr.Sync();
        foreach (var (kind, id, w) in LayoutService.AllWindows())
            if (kind == "note" && id == note.Id) w.SetBounds(w.ExpandedBounds, note.IsCollapsed, persist: false);
    }
}
