using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeskVault.App.Services;
using DeskVault.App.Views;
using DeskVault.Core.Models;
using DeskVault.Core.Notes;

namespace DeskVault.App.ViewModels.Dashboard;

public sealed record NoteRow(StickyNote Note, string Title, string Detail);

public sealed record UpcomingRow(CountdownItem Item, string Title, string NoteTitle, string DaysText, string DateText, CountdownSeverity Severity, string CompleteText);

/// <summary>Dashboard page 3: sticky notes, due-date overview and the edge drop shelf.</summary>
public sealed partial class NotesPageViewModel : ObservableObject, IDisposable
{
    private readonly EventSubscriptions _events = new();
    private bool _loading;

    public NotesPageViewModel()
    {
        Load();
        _events.Add(h => CountdownEvents.Changed += h, h => CountdownEvents.Changed -= h,
            (_, _) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(LoadLists));
        _events.Add(h => Loc.LanguageChanged += h, h => Loc.LanguageChanged -= h, (_, _) => LoadLists());
        // The clipboard switch can also be turned on from the drop shelf.
        _events.Add(h => AppHost.Current.SettingsChanged += h, h => AppHost.Current.SettingsChanged -= h, (_, _) => SyncClipboard());
    }

    /// <summary>The dashboard closed: no more reloads for this page.</summary>
    public void Dispose() => _events.Dispose();

    private void SyncClipboard()
    {
        var wasLoading = _loading;
        _loading = true;
        try
        {
            var s = AppHost.Current.Settings;
            ClipboardEnabled = s.ClipboardHistoryEnabled;
            ClipboardImages = s.ClipboardCaptureImages;
            ClipboardMaxItems = Core.Clipboard.ClipboardPolicy.ClampMaxItems(s.ClipboardMaxItems);
        }
        finally
        {
            _loading = wasLoading;
        }
    }

    [ObservableProperty] private bool _clipboardEnabled;
    [ObservableProperty] private bool _clipboardImages;
    [ObservableProperty] private double _clipboardMaxItems;

    partial void OnClipboardEnabledChanged(bool value)
    {
        if (_loading) return;
        AppHost.Current.Settings.ClipboardHistoryEnabled = value;
        Save();
    }

    partial void OnClipboardImagesChanged(bool value)
    {
        if (_loading) return;
        AppHost.Current.Settings.ClipboardCaptureImages = value;
        Save();
    }

    partial void OnClipboardMaxItemsChanged(double value)
    {
        if (_loading) return;
        AppHost.Current.Settings.ClipboardMaxItems = Core.Clipboard.ClipboardPolicy.ClampMaxItems((int)Math.Round(value));
        Save();
        AppHost.Current.ClipboardHistory?.Prune();
    }

    [RelayCommand]
    private void OpenClipboard() => AppHost.Current.DropShelf?.ShowClipboard();

    public ObservableCollection<NoteRow> Notes { get; } = new();
    public ObservableCollection<UpcomingRow> Upcoming { get; } = new();

    [ObservableProperty] private bool _notesEnabled;
    [ObservableProperty] private bool _reminderOnStartup;
    [ObservableProperty] private bool _dropShelfEnabled;
    [ObservableProperty] private DropShelfEdge _edge;
    [ObservableProperty] private string _dropHotkey = "";

    private void Load()
    {
        _loading = true;
        var s = AppHost.Current.Settings;
        NotesEnabled = s.NotesEnabled;
        ReminderOnStartup = s.CountdownReminderOnStartup;
        DropShelfEnabled = s.DropShelfEnabled;
        Edge = s.DropShelfEdge;
        DropHotkey = s.HotkeyDropShelf;
        _loading = false;
        SyncClipboard();
        LoadLists();
    }

    public void LoadLists()
    {
        var repo = AppHost.Current.Repository;
        var notes = repo.GetNotes();
        var titles = notes.ToDictionary(n => n.Id, n => n.Title);
        Notes.Clear();
        foreach (var n in notes)
        {
            var todos = repo.GetChecklist(n.Id);
            var cds = repo.GetCountdowns(n.Id);
            Notes.Add(new NoteRow(n, n.Title, Loc.F("S.Dash.NoteDetail", todos.Count(t => !t.IsDone), cds.Count(c => !c.IsCompleted))));
        }
        Upcoming.Clear();
        var today = DateTime.Today;
        foreach (var c in repo.GetAllCountdowns().Where(c => !c.IsCompleted).OrderBy(c => c.TargetDate))
        {
            var days = CountdownCalculator.DaysRemaining(c, today);
            var daysText = days > 0 ? Loc.F("S.Count.DaysLeft", days) : days == 0 ? Loc.T("S.Count.DueToday") : Loc.F("S.Count.Overdue", -days);
            Upcoming.Add(new UpcomingRow(c, c.Title, titles.GetValueOrDefault(c.NoteId, ""), daysText, c.TargetDate.ToString("d"),
                CountdownCalculator.Severity(c, today), c.Recurrence == Recurrence.Once ? Loc.T("S.Count.MarkDone") : Loc.T("S.Count.MarkRenewed")));
        }
    }

    private void Save() => AppHost.Current.SaveSettings();

    partial void OnNotesEnabledChanged(bool value)
    {
        if (_loading) return;
        AppHost.Current.Settings.NotesEnabled = value;
        Save();
    }

    partial void OnReminderOnStartupChanged(bool value)
    {
        if (_loading) return;
        AppHost.Current.Settings.CountdownReminderOnStartup = value;
        Save();
    }

    partial void OnDropShelfEnabledChanged(bool value)
    {
        if (_loading) return;
        AppHost.Current.Settings.DropShelfEnabled = value;
        Save();
    }

    partial void OnEdgeChanged(DropShelfEdge value)
    {
        if (_loading) return;
        AppHost.Current.Settings.DropShelfEdge = value;
        Save();
    }

    [RelayCommand]
    private void NewNote()
    {
        if (NoteCommands.CreateInteractive() != null) LoadLists();
    }

    [RelayCommand]
    private void RenameNote(NoteRow? row)
    {
        if (row == null) return;
        NoteCommands.Rename(row.Note);
        LoadLists();
    }

    [RelayCommand]
    private void DeleteNote(NoteRow? row)
    {
        if (row == null) return;
        NoteCommands.Delete(row.Note);
        LoadLists();
    }

    [RelayCommand]
    private void AddCountdown(NoteRow? row)
    {
        var note = row?.Note ?? AppHost.Current.Repository.GetNotes().FirstOrDefault() ?? NoteCommands.Create();
        if (CountdownEditDialog.Edit(null, note.Id) != null) CountdownEvents.RaiseChanged();
    }

    [RelayCommand]
    private void CompleteCountdown(UpcomingRow? row)
    {
        if (row == null) return;
        CountdownCalculator.Complete(row.Item, DateTime.Today);
        AppHost.Current.Repository.UpdateCountdown(row.Item);
        CountdownEvents.RaiseChanged();
    }

    [RelayCommand]
    private void EditCountdown(UpcomingRow? row)
    {
        if (row != null && CountdownEditDialog.Edit(row.Item, row.Item.NoteId) != null) CountdownEvents.RaiseChanged();
    }

    [RelayCommand]
    private void OpenDropShelf() => AppHost.Current.DropShelf?.ShowPinned();
}
