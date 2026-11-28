using DeskVault.App.Views;
using DeskVault.Core.Models;

namespace DeskVault.App.Services;

/// <summary>Result toasts for file operations, always offering a one-click undo.</summary>
public static class UndoToasts
{
    public static void ShowBatch(HistoryBatch batch, string title)
    {
        if (batch.Entries.Count == 0) return;
        var message = Loc.F("S.Toast.BatchSummary", batch.DoneCount, batch.SkippedCount);
        var actions = new List<ToastAction>();
        if (batch.DoneCount > 0 && batch.Id > 0) actions.Add(new ToastAction(Loc.T("S.Toast.Undo"), () => Undo(batch.Id), true));
        actions.Add(new ToastAction(Loc.T("S.Toast.ViewHistory"), () => DashboardLauncher.Show(DashboardPage.History)));
        ToastService.Show(title, message, actions, TimeSpan.FromSeconds(8));
    }

    public static void Undo(long batchId)
    {
        var result = AppHost.Current.Executor.UndoBatch(batchId);
        var message = Loc.F("S.Toast.UndoSummary", result.Restored, result.Failed);
        if (result.Messages.Count > 0) message += "\n" + string.Join("\n", result.Messages.Take(3));
        ToastService.ShowInfo(Loc.T("S.Toast.UndoDone"), message);
    }
}
