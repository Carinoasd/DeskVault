using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DeskVault.App.Services;
using DeskVault.App.Views;
using DeskVault.Core.Models;

namespace DeskVault.App.ViewModels.Dashboard;

public sealed record WorkspaceRow(WorkspaceProfile Profile, string Name, string Summary, Brush Brush);

/// <summary>Dashboard page: one-click workspaces (create, capture windows, edit, launch, delete).</summary>
public sealed partial class WorkspacesPageViewModel : ObservableObject, IDisposable
{
    private readonly EventSubscriptions _events = new();

    public WorkspacesPageViewModel()
    {
        Load();
        var repo = AppHost.Current.Repository;
        _events.Add(h => repo.WorkspacesChanged += h, h => repo.WorkspacesChanged -= h, (_, _) => Application.Current?.Dispatcher.BeginInvoke(Load));
        _events.Add(h => Loc.LanguageChanged += h, h => Loc.LanguageChanged -= h, (_, _) => Load());
    }

    /// <summary>The dashboard closed: no more reloads for this page.</summary>
    public void Dispose() => _events.Dispose();

    public ObservableCollection<WorkspaceRow> Workspaces { get; } = new();

    [ObservableProperty] private bool _hasWorkspaces;

    private void Load()
    {
        Workspaces.Clear();
        foreach (var p in AppHost.Current.Repository.GetWorkspaces())
            Workspaces.Add(new WorkspaceRow(p, p.Name, Summary(p), BrushFor(p.Color)));
        HasWorkspaces = Workspaces.Count > 0;
    }

    public static string Summary(WorkspaceProfile p) =>
        Loc.F("S.Ws.Summary", p.Entries.Count(e => e.Kind == WorkspaceEntryKind.Program), p.Entries.Count(e => e.Kind == WorkspaceEntryKind.Folder),
            p.Entries.Count(e => e.Kind == WorkspaceEntryKind.Url));

    public static Brush BrushFor(string color)
    {
        try
        {
            return ThemeService.Brush(color);
        }
        catch (FormatException)
        {
            return ThemeService.Brush(Core.Theming.AccentPalette.DefaultHex);
        }
    }

    [RelayCommand]
    private void New() => WorkspaceEditDialog.Edit(null);

    [RelayCommand]
    private void Edit(WorkspaceRow? row)
    {
        if (row != null) WorkspaceEditDialog.Edit(row.Profile);
    }

    [RelayCommand]
    private void Delete(WorkspaceRow? row)
    {
        if (row == null) return;
        if (!InputDialog.Confirm(Loc.F("S.Ws.DeleteConfirm", row.Name), null, Loc.T("S.Common.Delete"), danger: true)) return;
        AppHost.Current.Repository.DeleteWorkspace(row.Profile.Id);
        WorkspaceLauncher.MarkReviewed(row.Profile.Id);
    }

    [RelayCommand]
    private void Launch(WorkspaceRow? row)
    {
        if (row != null) _ = WorkspaceLauncher.LaunchAsync(row.Profile);
    }
}
