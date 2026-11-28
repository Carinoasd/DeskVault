using DeskVault.App.ViewModels.Dashboard;

namespace DeskVault.App.Views.Pages;

public partial class ShelvesPage
{
    public ShelvesPage()
    {
        DataContext = new ShelvesPageViewModel();
        InitializeComponent();
    }
}
