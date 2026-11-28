using DeskVault.App.ViewModels.Dashboard;

namespace DeskVault.App.Views.Pages;

public partial class RadarPage
{
    public RadarPage()
    {
        DataContext = new RadarPageViewModel();
        InitializeComponent();
    }
}
