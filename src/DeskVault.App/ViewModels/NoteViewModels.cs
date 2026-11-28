using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeskVault.App.Services;
using DeskVault.Core.Models;
using DeskVault.Core.Notes;

namespace DeskVault.App.ViewModels;

public sealed partial class ChecklistItemViewModel : ObservableObject
{
    private readonly Action<ChecklistItemViewModel> _changed;

    public ChecklistItemViewModel(ChecklistItem item, Action<ChecklistItemViewModel> changed)
    {
        Item = item;
        _changed = changed;
        _isDone = item.IsDone;
        _text = item.Text;
    }

    public ChecklistItem Item { get; }

    [ObservableProperty] private bool _isDone;
    [ObservableProperty] private string _text;

    partial void OnIsDoneChanged(bool value)
    {
        ChecklistOps.Toggle(Item, value, DateTime.Now);
        _changed(this);
    }

    partial void OnTextChanged(string value)
    {
        Item.Text = value;
        _changed(this);
    }
}

public sealed partial class CountdownViewModel : ObservableObject
{
    public CountdownViewModel(CountdownItem item) => Update(item);

    public CountdownItem Item { get; private set; } = new();

    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string? _memo;
    [ObservableProperty] private string _daysText = "";
    [ObservableProperty] private string _detailText = "";
    [ObservableProperty] private double _progress;
    [ObservableProperty] private CountdownSeverity _severity;
    [ObservableProperty] private string _completeText = "";
    [ObservableProperty] private bool _isCompleted;

    public void Update(CountdownItem item)
    {
        Item = item;
        var today = DateTime.Today;
        var days = CountdownCalculator.DaysRemaining(item, today);
        Title = item.Title;
        Memo = string.IsNullOrWhiteSpace(item.Memo) ? null : item.Memo;
        IsCompleted = item.IsCompleted;
        DaysText = item.IsCompleted ? Loc.T("S.Count.Completed")
            : days > 0 ? Loc.F("S.Count.DaysLeft", days)
            : days == 0 ? Loc.T("S.Count.DueToday")
            : Loc.F("S.Count.Overdue", -days);
        var recurrence = item.Recurrence switch
        {
            Recurrence.Monthly => Loc.F("S.Count.EveryMonth", CountdownCalculator.AnchorOf(item)),
            Recurrence.Yearly => Loc.T("S.Count.EveryYear"),
            _ => Loc.T("S.Count.Once"),
        };
        DetailText = $"{item.TargetDate.ToString("d", CultureInfo.CurrentUICulture)} · {recurrence}";
        Progress = item.IsCompleted ? 1 : CountdownCalculator.Progress(item, today);
        Severity = item.IsCompleted ? CountdownSeverity.Normal : CountdownCalculator.Severity(item, today);
        CompleteText = item.Recurrence == Recurrence.Once ? Loc.T("S.Count.MarkDone") : Loc.T("S.Count.MarkRenewed");
    }
}

/// <summary>One sticky note box: memo text, checklist and countdown cards, all auto-saved to SQLite.</summary>
public sealed partial class StickyNoteViewModel : ObservableObject
{
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(600) };
    private readonly HashSet<ChecklistItemViewModel> _dirtyChecks = new();

    public StickyNoteViewModel(StickyNote note)
    {
        Note = note;
        _saveTimer.Tick += (_, _) => Flush();
        Load(note);
    }

    public StickyNote Note { get; private set; }
    public long Id => Note.Id;

    public ObservableCollection<ChecklistItemViewModel> Checklist { get; } = new();
    public ObservableCollection<CountdownViewModel> Countdowns { get; } = new();

    [ObservableProperty] private string _title = "";
    [ObservableProperty] private string _bodyText = "";
    [ObservableProperty] private NoteSection _section;
    [ObservableProperty] private string _newTodoText = "";
    [ObservableProperty] private bool _isCollapsed;
    [ObservableProperty] private int _completedCount;
    [ObservableProperty] private int _attentionCount;
    [ObservableProperty] private NoteColor _color;

    public System.Windows.Media.Brush? ColorBrush => Controls.NoteColors.Brush(Color);

    public bool HasColor => Color != NoteColor.None;

    partial void OnColorChanged(NoteColor value)
    {
        OnPropertyChanged(nameof(ColorBrush));
        OnPropertyChanged(nameof(HasColor));
    }

    /// <summary>The to-do list was re-ordered by dragging: the new order is saved.</summary>
    public void SaveChecklistOrder()
    {
        var ids = Checklist.Select(c => c.Item.Id).ToList();
        for (var i = 0; i < Checklist.Count; i++) Checklist[i].Item.SortOrder = i + 1;
        AppHost.Current.Repository.ReorderChecklist(ids);
    }

    public bool IsMemo => Section == NoteSection.Memo;
    public bool IsTodo => Section == NoteSection.Todo;
    public bool IsCountdown => Section == NoteSection.Countdown;

    private bool _loading;

    public void Load(StickyNote note)
    {
        _loading = true;
        Note = note;
        Title = note.Title;
        BodyText = note.BodyText;
        Section = note.ActiveSection;
        Color = note.Color;
        ReloadChecklist();
        ReloadCountdowns();
        _loading = false;
    }

    partial void OnSectionChanged(NoteSection value)
    {
        OnPropertyChanged(nameof(IsMemo));
        OnPropertyChanged(nameof(IsTodo));
        OnPropertyChanged(nameof(IsCountdown));
        if (_loading) return;
        Note.ActiveSection = value;
        ScheduleSave();
    }

    partial void OnBodyTextChanged(string value)
    {
        if (_loading) return;
        Note.BodyText = value;
        ScheduleSave();
    }

    private bool _dirty;

    private void ScheduleSave()
    {
        _dirty = true;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    /// <summary>Marks geometry / flags as changed so the next <see cref="Flush"/> persists them.</summary>
    public void MarkDirty() => _dirty = true;

    /// <summary>Writes pending memo / checklist / geometry edits immediately (no-op when nothing changed).</summary>
    public void Flush()
    {
        _saveTimer.Stop();
        if (!_dirty && _dirtyChecks.Count == 0) return;
        var repo = AppHost.Current.Repository;
        // The note and every edited to-do item: one transaction.
        repo.RunInTransaction(() =>
        {
            if (_dirty) repo.UpdateNote(Note);
            foreach (var c in _dirtyChecks) repo.UpdateChecklistItem(c.Item);
        });
        _dirty = false;
        _dirtyChecks.Clear();
    }

    [RelayCommand]
    private void SelectSection(NoteSection section) => Section = section;

    // ---------------------------------------------------------------- checklist

    public void ReloadChecklist()
    {
        Checklist.Clear();
        foreach (var c in AppHost.Current.Repository.GetChecklist(Note.Id)) Checklist.Add(new ChecklistItemViewModel(c, OnCheckChanged));
        CompletedCount = Checklist.Count(c => c.IsDone);
    }

    private void OnCheckChanged(ChecklistItemViewModel vm)
    {
        _dirtyChecks.Add(vm);
        CompletedCount = Checklist.Count(c => c.IsDone);
        ScheduleSave();
    }

    [RelayCommand]
    private void AddTodo()
    {
        var text = NewTodoText.Trim();
        if (text.Length == 0) return;
        var item = new ChecklistItem { NoteId = Note.Id, Text = text };
        AppHost.Current.Repository.InsertChecklistItem(item);
        Checklist.Add(new ChecklistItemViewModel(item, OnCheckChanged));
        NewTodoText = "";
    }

    [RelayCommand]
    private void RemoveTodo(ChecklistItemViewModel? vm)
    {
        if (vm == null) return;
        _dirtyChecks.Remove(vm);
        AppHost.Current.Repository.DeleteChecklistItem(vm.Item.Id);
        Checklist.Remove(vm);
        CompletedCount = Checklist.Count(c => c.IsDone);
    }

    [RelayCommand]
    private void CleanCompleted()
    {
        Flush();
        AppHost.Current.Repository.DeleteCompletedChecklist(Note.Id);
        ReloadChecklist();
    }

    // ---------------------------------------------------------------- countdowns

    public void ReloadCountdowns()
    {
        Countdowns.Clear();
        foreach (var c in AppHost.Current.Repository.GetCountdowns(Note.Id)) Countdowns.Add(new CountdownViewModel(c));
        AttentionCount = Countdowns.Count(c => !c.IsCompleted && c.Severity != CountdownSeverity.Normal);
    }

    /// <summary>Recomputes "X days left" (called on a timer and after midnight).</summary>
    public void RefreshCountdownTexts()
    {
        foreach (var c in Countdowns) c.Update(c.Item);
        AttentionCount = Countdowns.Count(c => !c.IsCompleted && c.Severity != CountdownSeverity.Normal);
    }

    [RelayCommand]
    private void CompleteCountdown(CountdownViewModel? vm)
    {
        if (vm == null) return;
        var item = vm.Item;
        if (item.IsCompleted)
        {
            item.IsCompleted = false;
        }
        else
        {
            CountdownCalculator.Complete(item, DateTime.Today);
        }
        AppHost.Current.Repository.UpdateCountdown(item);
        ReloadCountdowns();
        CountdownEvents.RaiseChanged();
    }

    [RelayCommand]
    private void AddCountdown()
    {
        var item = Views.CountdownEditDialog.Edit(null, Note.Id);
        if (item == null) return;
        ReloadCountdowns();
        Section = NoteSection.Countdown;
        CountdownEvents.RaiseChanged();
    }

    [RelayCommand]
    private void EditCountdown(CountdownViewModel? vm)
    {
        if (vm == null || Views.CountdownEditDialog.Edit(vm.Item, Note.Id) == null) return;
        ReloadCountdowns();
        CountdownEvents.RaiseChanged();
    }

    [RelayCommand]
    private void DeleteCountdown(CountdownViewModel? vm)
    {
        if (vm == null) return;
        if (!Views.InputDialog.Confirm(Loc.F("S.Count.DeleteConfirm", vm.Title), null, Loc.T("S.Common.Delete"), danger: true)) return;
        AppHost.Current.Repository.DeleteCountdown(vm.Item.Id);
        ReloadCountdowns();
        CountdownEvents.RaiseChanged();
    }
}

/// <summary>Notifies dashboard lists when any countdown changes.</summary>
public static class CountdownEvents
{
    public static event EventHandler? Changed;
    public static void RaiseChanged() => Changed?.Invoke(null, EventArgs.Empty);
}
