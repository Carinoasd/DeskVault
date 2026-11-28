using DeskVault.App.Views;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Search;

namespace DeskVault.App.Services;

/// <summary>Unified search over shelf tools, desktop entries and archived files (pinyin + frecency).</summary>
public sealed class SearchService
{
    private QuickSearchWindow? _window;

    public SearchService()
    {
        var host = AppHost.Current;
        Engine = new UnifiedSearchService(new ISearchSource[]
        {
            new ShelfSearchSource(() => host.Repository.GetAllItems()),
            new DirectorySearchSource(() => new[] { DataPaths.UserDesktop, DataPaths.PublicDesktop }.Where(p => !string.IsNullOrWhiteSpace(p))),
            new ArchivedFilesSearchSource(() => host.Repository.GetArchivedPaths()),
            new WorkspaceSearchSource(() => host.Repository.GetWorkspaces()),
        }, host.GetUsage);
    }

    public UnifiedSearchService Engine { get; }

    /// <summary>Opens the bar pre-filled with a query.</summary>
    public void ShowWithQuery(string query)
    {
        _window ??= new QuickSearchWindow(this);
        Engine.Invalidate();
        _window.ShowBar(query);
    }

    /// <summary>Alt+Q: shows the search bar (or hides it when already open).</summary>
    public void Toggle()
    {
        _window ??= new QuickSearchWindow(this);
        if (_window.IsVisible) _window.HideBar();
        else
        {
            Engine.Invalidate();
            _window.ShowBar();
        }
    }
}
