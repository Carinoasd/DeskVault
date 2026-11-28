using System.Windows;
using DeskVault.App.Services;
using DeskVault.App.ViewModels;
using DeskVault.Core.Models;

namespace DeskVault.App.Views;

/// <summary>Preview-then-apply dialog for the smart categorisation engine.</summary>
public partial class CategorizePreviewDialog
{
    private readonly CategorizeViewModel _vm = new();

    public CategorizePreviewDialog()
    {
        InitializeComponent();
        Body.DataContext = _vm;
        _vm.Load();
    }

    public static void ShowFor(ShelfBox? box)
    {
        var dlg = new CategorizePreviewDialog();
        if (box != null) dlg._vm.SingleBox = true;
        dlg.Show();
        dlg.Activate();
    }

    private void OnSelectAll(object sender, RoutedEventArgs e) => _vm.SelectAll(true);

    private void OnSelectNone(object sender, RoutedEventArgs e) => _vm.SelectAll(false);

    private void OnApply(object sender, RoutedEventArgs e)
    {
        var placed = _vm.Apply();
        Close();
        if (placed > 0) ToastService.ShowInfo(Loc.T("S.Cat.Done"), Loc.F("S.Cat.DoneDetail", placed));
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();
}
