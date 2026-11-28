using DeskVault.App.ViewModels.Dashboard;

namespace DeskVault.App.Views.Pages;

public partial class HistoryPage
{
    private readonly HistoryPageViewModel _vm = new();

    public HistoryPage()
    {
        DataContext = _vm;
        InitializeComponent();
        Loaded += (_, _) => _vm.Refresh();
    }
}
