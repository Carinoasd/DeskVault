using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using DeskVault.App.ViewModels.Dashboard;

namespace DeskVault.App.Views.Pages;

public partial class TidyPage
{
    private const string RuleFormat = "DeskVault.RuleRow";
    private readonly TidyPageViewModel _vm = new();
    private Point _press;
    private RuleRow? _pressed;

    public TidyPage()
    {
        DataContext = _vm;
        InitializeComponent();
        RuleTest.Rules = () => Services.AppHost.Current.Repository.GetRules();
    }

    /// <summary>Sandbox walkthrough (--demo): the rule test box opened with an example.</summary>
    internal void DemoRuleTest(string name, double sizeMb, double ageDays)
    {
        RuleTestCard.IsExpanded = true;
        RuleTest.Set(name, sizeMb, ageDays);
        // The whole card with some room above its header, once the expanded content has its height.
        Dispatcher.BeginInvoke(() => RuleTestCard.BringIntoView(new Rect(0, -64, RuleTestCard.ActualWidth, RuleTestCard.ActualHeight + 64)),
            System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void OnRuleGripDown(object sender, MouseButtonEventArgs e)
    {
        _pressed = (sender as FrameworkElement)?.DataContext as RuleRow;
        _press = e.GetPosition(this);
    }

    private void OnRuleGripMove(object sender, MouseEventArgs e)
    {
        if (_pressed == null || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(this);
        if (Math.Abs(p.Y - _press.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var row = _pressed;
        _pressed = null;
        DragDrop.DoDragDrop((DependencyObject)sender, new DataObject(RuleFormat, row), DragDropEffects.Move);
    }

    private void OnRuleDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(RuleFormat) ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>Drag-to-reorder: drops before the rule under the cursor.</summary>
    private void OnRuleDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(RuleFormat) is not RuleRow row) return;
        var hit = e.OriginalSource as DependencyObject;
        while (hit != null && !(hit is FrameworkElement { DataContext: RuleRow }))
            hit = VisualTreeHelper.GetParent(hit);
        var target = (hit as FrameworkElement)?.DataContext as RuleRow;
        var index = target == null ? _vm.Rules.Count - 1 : _vm.Rules.IndexOf(target);
        _vm.MoveRuleTo(row, index);
    }
}
