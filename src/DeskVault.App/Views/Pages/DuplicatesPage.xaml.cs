using DeskVault.App.ViewModels.Dashboard;

namespace DeskVault.App.Views.Pages;

public partial class DuplicatesPage
{
    public DuplicatesPage()
    {
        DataContext = new DuplicatesPageViewModel();
        InitializeComponent();
    }
}
