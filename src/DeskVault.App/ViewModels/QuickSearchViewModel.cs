using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using DeskVault.App.Services;
using DeskVault.Core.Search;

namespace DeskVault.App.ViewModels;

public sealed partial class SearchResultViewModel : ObservableObject
{
    public SearchResultViewModel(SearchResult result)
    {
        Result = result;
    }

    public SearchResult Result { get; }
    public string Name => string.IsNullOrWhiteSpace(Result.Candidate.Alias) ? Result.Candidate.Name : Result.Candidate.Alias!;
    public string Path => Result.Candidate.Path;
    public string SourceText => Loc.T("S.Search.Source." + Result.Candidate.Source);
    public bool RunAsAdmin => Result.Candidate.RunAsAdmin;
    public bool IsWorkspace => Result.Candidate.Source == SearchSourceKind.Workspace;

    [ObservableProperty] private ImageSource? _icon;
}

public enum QuickAction { Open = 0, OpenAdmin = 1, Reveal = 2, CopyPath = 3, Preview = 4 }

public sealed partial class QuickSearchViewModel : ObservableObject
{
    private readonly SearchService _service;

    public QuickSearchViewModel(SearchService service) => _service = service;

    public ObservableCollection<SearchResultViewModel> Results { get; } = new();

    [ObservableProperty] private string _query = "";
    [ObservableProperty] private SearchResultViewModel? _selected;
    [ObservableProperty] private bool _showActions;
    [ObservableProperty] private QuickAction _action;

    public bool HasResults => Results.Count > 0;

    public void Search()
    {
        var results = _service.Engine.Search(Query, 30);
        Results.Clear();
        foreach (var r in results)
        {
            var vm = new SearchResultViewModel(r);
            Results.Add(vm);
            if (!vm.IsWorkspace) AppHost.Current.Icons.Request(r.Candidate.Path, 32, img => vm.Icon = img);
        }
        Selected = Results.FirstOrDefault();
        ShowActions = false;
        OnPropertyChanged(nameof(HasResults));
    }

    public void Move(int delta)
    {
        if (Results.Count == 0) return;
        var i = Selected == null ? -1 : Results.IndexOf(Selected);
        i = Math.Clamp(i + delta, 0, Results.Count - 1);
        Selected = Results[i];
    }

    public void Execute(QuickAction action)
    {
        if (Selected == null) return;
        var c = Selected.Result.Candidate;
        // A workspace name: Enter starts the workspace.
        if (WorkspaceSearchSource.TryGetId(c.Path, out var workspaceId))
        {
            if (action is QuickAction.Open or QuickAction.OpenAdmin) WorkspaceLauncher.Launch(workspaceId);
            return;
        }
        var item = c.ShelfItemId > 0 ? AppHost.Current.Repository.GetItem(c.ShelfItemId) : null;
        switch (action)
        {
            case QuickAction.Open:
                ShellActions.Launch(c.Path, item);
                break;
            case QuickAction.OpenAdmin:
                ShellActions.Launch(c.Path, item, forceAdmin: true);
                break;
            case QuickAction.Reveal:
                ShellActions.Reveal(c.Path);
                AppHost.Current.RecordUsage(c.Path);
                break;
            case QuickAction.CopyPath:
                ShellActions.CopyPath(c.Path);
                break;
            case QuickAction.Preview:
                break;
        }
    }
}
