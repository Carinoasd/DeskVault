using System.Windows;
using DeskVault.App.Services;
using DeskVault.Core.Models;

namespace DeskVault.App.Views;

/// <summary>Create / edit a due-date or recurring reminder card.</summary>
public partial class CountdownEditDialog
{
    private readonly CountdownItem _item;
    private readonly bool _isNew;

    private CountdownEditDialog(CountdownItem? existing, long noteId)
    {
        InitializeComponent();
        _isNew = existing == null;
        _item = existing ?? new CountdownItem { NoteId = noteId, TargetDate = DateTime.Today.AddDays(30), CreatedAt = DateTime.Today };
        TitleBox.Text = _item.Title;
        MemoBox.Text = _item.Memo ?? "";
        DateBox.SelectedDate = _item.TargetDate;
        RecurrenceBox.SelectedIndex = (int)_item.Recurrence;
        Loaded += (_, _) =>
        {
            Activate();
            TitleBox.Focus();
        };
    }

    /// <returns>The saved item, or null when cancelled.</returns>
    public static CountdownItem? Edit(CountdownItem? existing, long noteId)
    {
        var dlg = new CountdownEditDialog(existing, noteId);
        return dlg.ShowDialog() == true ? dlg._item : null;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var title = TitleBox.Text.Trim();
        if (title.Length == 0)
        {
            TitleBox.Focus();
            return;
        }
        var date = (DateBox.SelectedDate ?? DateTime.Today).Date;
        var recurrence = (Recurrence)Math.Max(0, RecurrenceBox.SelectedIndex);
        var dateChanged = date != _item.TargetDate.Date || recurrence != _item.Recurrence;
        _item.Title = title;
        _item.Memo = string.IsNullOrWhiteSpace(MemoBox.Text) ? null : MemoBox.Text.Trim();
        _item.TargetDate = date;
        _item.Recurrence = recurrence;
        if (dateChanged)
        {
            _item.AnchorDay = date.Day;
            _item.IsCompleted = false;
            if (!_isNew) _item.CreatedAt = DateTime.Today;
        }
        var repo = AppHost.Current.Repository;
        if (_isNew) repo.InsertCountdown(_item);
        else repo.UpdateCountdown(_item);
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
