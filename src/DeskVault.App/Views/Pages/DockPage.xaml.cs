using DeskVault.App.ViewModels.Dashboard;

namespace DeskVault.App.Views.Pages;

public partial class DockPage
{
    public DockPage()
    {
        DataContext = new DockPageViewModel();
        InitializeComponent();
    }
}
