using System.Windows;
using DeskVault.App.ViewModels.Dashboard;

namespace DeskVault.App.Views.Pages;

public partial class NotesPage
{
    private readonly NotesPageViewModel _vm = new();

    public NotesPage()
    {
        DataContext = _vm;
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _vm.LoadLists();
            UpdateDropLabel();
        };
    }

    private void OnDropToggle(object sender, RoutedEventArgs e) => UpdateDropLabel();

    private void UpdateDropLabel() => DropLabel.SetResourceReference(System.Windows.Controls.TextBlock.TextProperty,
        _vm.DropShelfEnabled ? "S.Common.On" : "S.Common.Off");
}
