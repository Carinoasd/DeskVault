using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using DeskVault.App.Services;
using DeskVault.Core.Cleaners;
using DeskVault.Core.Engine;
using DeskVault.Core.Models;

namespace DeskVault.App.Views;

public sealed partial class PlanRow : ObservableObject
{
    public PlanRow(TidyPlanItem item)
    {
        Item = item;
        _isSelected = item.IsSelected;
    }

    public TidyPlanItem Item { get; }
    public string Name => Item.Name;
    public string From => Path.GetDirectoryName(Item.SourcePath) ?? Item.SourcePath;

    public string To => Item.ActionType switch
    {
        RuleActionType.Recycle => Loc.T("S.Rule.Action.Recycle"),
        RuleActionType.AddToBox => Loc.T("S.Rule.Action.AddToBox"),
        _ => Item.DestinationPath ?? "",
    };

    public string Rule => Item.RuleName;

    [ObservableProperty] private bool _isSelected;

    partial void OnIsSelectedChanged(bool value) => Item.IsSelected = value;
}

/// <summary>Mandatory dry run: every move is listed and can be unticked before anything touches the disk.</summary>
public partial class DryRunPreviewDialog
{
    private readonly ObservableCollection<PlanRow> _rows = new();

    private DryRunPreviewDialog(IReadOnlyList<TidyPlanItem> plan)
    {
        InitializeComponent();
        foreach (var p in plan)
        {
            var row = new PlanRow(p);
            row.PropertyChanged += (_, _) => UpdateSummary();
            _rows.Add(row);
        }
        PlanList.ItemsSource = _rows;
        EmptyText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateSummary();
    }

    private static DryRunPreviewDialog? _open;

    public static void ShowPlan(IReadOnlyList<TidyPlanItem> plan)
    {
        _open?.Close();
        _open = new DryRunPreviewDialog(plan);
        _open.Closed += (_, _) => _open = null;
        _open.Show();
        _open.Activate();
    }

    /// <summary>Suggest mode / tray entry: builds a fresh plan with the cooldown applied.</summary>
    public static void ShowSuggested() => ShowPlan(AppHost.Current.Coordinator.Preview(applyCooldown: true));

    private void UpdateSummary()
    {
        var selected = _rows.Where(r => r.IsSelected).ToList();
        SelectedRun.Text = selected.Count.ToString();
        var bytes = selected.Sum(r => r.Item.Size);
        SummaryText.Text = Loc.F("S.Dry.Summary", _rows.Count, selected.Count, LargeFileScanner.FormatSize(bytes));
        ExecuteButton.IsEnabled = selected.Count > 0;
    }

    private void OnSelectAll(object sender, RoutedEventArgs e)
    {
        foreach (var r in _rows) r.IsSelected = true;
    }

    private void OnSelectNone(object sender, RoutedEventArgs e)
    {
        foreach (var r in _rows) r.IsSelected = false;
    }

    private void OnExecute(object sender, RoutedEventArgs e)
    {
        if (!AppHost.Current.EnsureArchiveRoot()) return;
        var plan = _rows.Select(r => r.Item).ToList();
        var batch = AppHost.Current.Coordinator.ExecuteManual(plan);
        Close();
        UndoToasts.ShowBatch(batch, Loc.T("S.Dry.Done"));
    }

    private void OnCancel(object sender, RoutedEventArgs e) => Close();
}
