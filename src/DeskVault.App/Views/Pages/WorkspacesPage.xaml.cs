using DeskVault.App.ViewModels.Dashboard;

namespace DeskVault.App.Views.Pages;

public partial class WorkspacesPage
{
    public WorkspacesPage()
    {
        DataContext = new WorkspacesPageViewModel();
        InitializeComponent();
    }
}
