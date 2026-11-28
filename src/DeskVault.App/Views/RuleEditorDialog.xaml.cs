using System.Windows;
using DeskVault.App.Services;
using DeskVault.App.ViewModels;
using DeskVault.Core.Models;

namespace DeskVault.App.Views;

public partial class RuleEditorDialog
{
    private readonly RuleEditorViewModel _vm;
    private readonly bool _isNew;

    private RuleEditorDialog(TidyRule rule, bool isNew)
    {
        _vm = new RuleEditorViewModel(rule);
        _isNew = isNew;
        DataContext = _vm;
        InitializeComponent();
        // The test box evaluates the rule as it is being edited, live.
        TestBox.Rules = () => new[] { _vm.Draft() };
        _vm.DraftChanged += (_, _) => TestBox.Evaluate();
    }

    /// <returns>True when the rule was saved.</returns>
    public static bool Edit(TidyRule rule, bool isNew)
    {
        var dlg = new RuleEditorDialog(rule, isNew);
        return dlg.ShowDialog() == true;
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (!_vm.TryApply()) return;
        var repo = AppHost.Current.Repository;
        if (_isNew) repo.InsertRule(_vm.Rule);
        else repo.UpdateRule(_vm.Rule);
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
