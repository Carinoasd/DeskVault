using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using DeskVault.App.Services;
using DeskVault.App.ViewModels.Dashboard;
using DeskVault.Core.Models;
using DeskVault.Core.Workspaces;

namespace DeskVault.App.Views;

/// <summary>A colour tag choice in the workspace editor.</summary>
public sealed partial class ColorSwatch : ObservableObject
{
    public ColorSwatch(string color)
    {
        Color = color;
        Brush = WorkspacesPageViewModel.BrushFor(color);
    }

    public string Color { get; }
    public Brush Brush { get; }

    [ObservableProperty] private bool _isSelected;
}

/// <summary>One editable workspace entry.</summary>
public sealed partial class WorkspaceEntryRow : ObservableObject
{
    public WorkspaceEntryRow(WorkspaceEntry entry)
    {
        Kind = entry.Kind;
        Target = entry.Target;
        _arguments = entry.Arguments ?? "";
        _runAsAdmin = entry.RunAsAdmin;
        _focusExisting = entry.FocusExisting;
        _bounds = entry.Bounds;
        Monitor = entry.Monitor;
    }

    public WorkspaceEntryKind Kind { get; }
    public string Target { get; }
    public string? Monitor { get; private set; }
    public bool IsProgram => Kind == WorkspaceEntryKind.Program;

    [ObservableProperty] private string _arguments;
    [ObservableProperty] private bool _runAsAdmin;
    [ObservableProperty] private bool _focusExisting;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasPosition), nameof(PositionText))] private PixelRect? _bounds;

    public bool HasPosition => Bounds != null;

    public string PositionText => Bounds is { } b ? Loc.F("S.Ws.Position", (int)b.Width, (int)b.Height) : "";

    public string Display => Kind == WorkspaceEntryKind.Url ? Target : Core.Models.ShelfItem.DisplayNameFor(Target);

    /// <summary>Segoe MDL2: program, folder or globe.</summary>
    public string Glyph => Kind switch
    {
        WorkspaceEntryKind.Folder => "\uE8B7",
        WorkspaceEntryKind.Url => "\uE774",
        _ => "\uE737",
    };

    public void ClearPosition()
    {
        Bounds = null;
        Monitor = null;
    }

    public WorkspaceEntry ToEntry() => new()
    {
        Kind = Kind, Target = Target, Arguments = string.IsNullOrWhiteSpace(Arguments) ? null : Arguments.Trim(), RunAsAdmin = RunAsAdmin,
        FocusExisting = FocusExisting, Bounds = Bounds, Monitor = Monitor,
    };
}

/// <summary>Creates or edits a workspace: name, colour, programs (with arguments, admin, captured position), folders and sites.</summary>
public partial class WorkspaceEditDialog
{
    public static readonly IReadOnlyList<string> Colors = new[] { "#005FB8", "#0F7B0F", "#C239B3", "#D35400", "#C42B1C", "#5C6670" };

    private readonly WorkspaceProfile _profile;
    private readonly ObservableCollection<WorkspaceEntryRow> _rows = new();
    private readonly List<ColorSwatch> _swatches;

    private WorkspaceEditDialog(WorkspaceProfile profile)
    {
        InitializeComponent();
        FluentWindowTheming.Attach(this);
        _profile = profile;
        var title = profile.Id == 0 ? Loc.T("S.Ws.New") : Loc.T("S.Ws.Edit");
        Title = title;
        TitleBarControl.Title = title;
        NameBox.Text = profile.Name;
        _swatches = Colors.Select(c => new ColorSwatch(c) { IsSelected = string.Equals(c, profile.Color, StringComparison.OrdinalIgnoreCase) }).ToList();
        if (!_swatches.Any(s => s.IsSelected)) _swatches[0].IsSelected = true;
        Swatches.ItemsSource = _swatches;
        foreach (var e in profile.Entries.OrderBy(e => e.SortOrder)) _rows.Add(new WorkspaceEntryRow(e));
        EntriesList.ItemsSource = _rows;
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    /// <summary>Opens the editor (a new workspace when <paramref name="profile"/> is null); saves on OK.</summary>
    public static bool Edit(WorkspaceProfile? profile)
    {
        var copy = profile == null
            ? new WorkspaceProfile { Name = Loc.T("S.Ws.DefaultName"), Color = Colors[0] }
            : AppHost.Current.Repository.GetWorkspace(profile.Id) ?? profile;
        var dialog = new WorkspaceEditDialog(copy) { Owner = OwnerWindow() };
        return dialog.ShowDialog() == true;
    }

    /// <summary>Sandbox walkthrough (--demo): the editor shown without blocking.</summary>
    internal static WorkspaceEditDialog DemoShow(WorkspaceProfile profile)
    {
        var dialog = new WorkspaceEditDialog(profile);
        dialog.Show();
        return dialog;
    }

    private static Window? OwnerWindow() =>
        Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w is DashboardWindow && w.IsVisible);

    private void Add(WorkspaceEntry entry)
    {
        if (_rows.Any(r => r.Kind == entry.Kind && string.Equals(r.Target, entry.Target, StringComparison.OrdinalIgnoreCase) && r.Bounds == entry.Bounds)) return;
        _rows.Add(new WorkspaceEntryRow(entry));
        ErrorText.Text = "";
    }

    private void OnAddProgram(object sender, RoutedEventArgs e)
    {
        var program = InputDialog.PickProgram();
        if (program != null) Add(new WorkspaceEntry { Kind = WorkspaceEntryKind.Program, Target = program });
    }

    private void OnAddFolder(object sender, RoutedEventArgs e)
    {
        var folder = InputDialog.PickFolder();
        if (folder != null) Add(new WorkspaceEntry { Kind = WorkspaceEntryKind.Folder, Target = folder });
    }

    private void OnAddUrl(object sender, RoutedEventArgs e)
    {
        var url = InputDialog.Ask(Loc.T("S.Ws.UrlPrompt"), "https://");
        if (url == null) return;
        if (!WorkspaceSafety.IsAllowedUrl(url, out var uri) || uri == null)
        {
            ErrorText.Text = Loc.T("S.Ws.Invalid.Url");
            return;
        }
        Add(new WorkspaceEntry { Kind = WorkspaceEntryKind.Url, Target = uri.AbsoluteUri });
    }

    /// <summary>"Capture current windows": pick open program windows; their executable and exact position are recorded.</summary>
    private void OnCapture(object sender, RoutedEventArgs e)
    {
        var picked = WorkspaceCaptureDialog.Pick(this);
        foreach (var w in picked)
            Add(new WorkspaceEntry { Kind = WorkspaceEntryKind.Program, Target = w.ExePath, Bounds = w.Bounds, Monitor = w.Monitor, FocusExisting = true });
    }

    private static WorkspaceEntryRow? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as WorkspaceEntryRow;

    private void OnMoveUp(object sender, RoutedEventArgs e) => Move(RowOf(sender), -1);

    private void OnMoveDown(object sender, RoutedEventArgs e) => Move(RowOf(sender), 1);

    private void Move(WorkspaceEntryRow? row, int delta)
    {
        if (row == null) return;
        var i = _rows.IndexOf(row);
        var j = i + delta;
        if (i < 0 || j < 0 || j >= _rows.Count) return;
        _rows.Move(i, j);
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (RowOf(sender) is { } row) _rows.Remove(row);
    }

    private void OnClearPosition(object sender, System.Windows.Input.MouseButtonEventArgs e) => RowOf(sender)?.ClearPosition();

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var name = NameBox.Text.Trim();
        if (name.Length == 0)
        {
            ErrorText.Text = Loc.T("S.Ws.NameRequired");
            NameBox.Focus();
            return;
        }
        var entries = _rows.Select(r => r.ToEntry()).ToList();
        foreach (var entry in entries)
        {
            if (WorkspaceSafety.Validate(entry) is { } problem)
            {
                ErrorText.Text = $"{Loc.T(problem)}: {Path.GetFileName(entry.Target)}";
                return;
            }
        }
        _profile.Name = name;
        _profile.Color = _swatches.FirstOrDefault(s => s.IsSelected)?.Color ?? Colors[0];
        _profile.Entries = entries;
        AppHost.Current.Repository.SaveWorkspace(_profile);
        // Saved after looking at every entry: no extra confirmation for an imported workspace.
        WorkspaceLauncher.MarkReviewed(_profile.Id);
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
