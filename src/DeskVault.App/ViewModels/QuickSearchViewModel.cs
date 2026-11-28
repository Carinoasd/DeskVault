using System.Collections.ObjectModel;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using DeskVault.App.Services;
using DeskVault.Core.Search;

namespace DeskVault.App.ViewModels;

public enum QuickRowKind { Calculator, Conversion, Command, Message }

/// <summary>An Alt+Q row that is not a file: a calculation, a conversion, a command or a message.</summary>
/// <param name="CopyText">What Enter copies (calculations and conversions).</param>
/// <param name="Run">What Enter runs (commands).</param>
public sealed record QuickRow(QuickRowKind Kind, string Title, string Subtitle, string Badge, string Glyph, string? CopyText = null, Action? Run = null);

public sealed partial class SearchResultViewModel : ObservableObject
{
    public SearchResultViewModel(SearchResult result)
    {
        Result = result;
    }

    public SearchResultViewModel(QuickRow row)
    {
        Row = row;
    }

    /// <summary>The file, shelf item or workspace found (null for a calculation, conversion or command row).</summary>
    public SearchResult? Result { get; }

    public QuickRow? Row { get; }

    public bool IsSpecial => Row != null;
    public string Name => Row?.Title ?? (string.IsNullOrWhiteSpace(Result!.Candidate.Alias) ? Result.Candidate.Name : Result.Candidate.Alias!);
    public string Path => Row?.Subtitle ?? Result!.Candidate.Path;
    public string SourceText => Row?.Badge ?? Loc.T("S.Search.Source." + Result!.Candidate.Source);
    public bool RunAsAdmin => Result?.Candidate.RunAsAdmin == true;
    public bool IsWorkspace => Result?.Candidate.Source == SearchSourceKind.Workspace;
    public string? Glyph => Row?.Glyph;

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

    /// <summary>
    /// "= 1+2" calculates, "&gt; lock" lists commands, "0x1F" or "512 GB" adds conversion rows first; anything else is a
    /// search over shelves, the desktop, archived files and workspaces.
    /// </summary>
    public void Search()
    {
        Results.Clear();
        var rows = QuickRows.For(Query);
        foreach (var row in rows) Results.Add(new SearchResultViewModel(row));
        if (!QuickRows.IsOwnMode(Query))
        {
            foreach (var r in _service.Engine.Search(Query, 30))
            {
                var vm = new SearchResultViewModel(r);
                Results.Add(vm);
                if (!vm.IsWorkspace) AppHost.Current.Icons.Request(r.Candidate.Path, 32, img => vm.Icon = img);
            }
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
        // A calculation or conversion: Enter (or Ctrl+C) copies the value; a command runs.
        if (Selected.Row is { } row)
        {
            if (row.Run != null && action is QuickAction.Open or QuickAction.OpenAdmin) row.Run();
            else if (row.CopyText != null && action is QuickAction.Open or QuickAction.CopyPath)
            {
                ShellActions.CopyPath(row.CopyText);
                ToastService.ShowInfo(Loc.T("S.Calc.Copied"), row.CopyText);
            }
            return;
        }
        var c = Selected.Result!.Candidate;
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
