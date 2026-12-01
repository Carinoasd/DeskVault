using System.IO;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using DeskVault.App.Services;
using DeskVault.Win32;

namespace DeskVault.App.Views;

public sealed partial class CapturedWindowRow : ObservableObject
{
    public CapturedWindowRow(AppWindowInfo info)
    {
        Info = info;
        AppHost.Current.Icons.Request(info.ExePath, 32, img => Icon = img);
    }

    public AppWindowInfo Info { get; }
    public string Title => Info.Title;
    public string ExeName => Path.GetFileName(Info.ExePath);
    public string SizeText => $"{(int)Info.Bounds.Width} × {(int)Info.Bounds.Height}";

    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private ImageSource? _icon;
}

/// <summary>"Capture current windows": open application windows (never the shell or DeskVault) to pick for a workspace.</summary>
public partial class WorkspaceCaptureDialog
{
    private readonly List<CapturedWindowRow> _rows;

    private WorkspaceCaptureDialog(IReadOnlyList<AppWindowInfo> windows)
    {
        InitializeComponent();
        var title = Loc.T("S.Ws.Capture");
        Title = title;
        TitleBarControl.Title = title;
        _rows = windows.Select(w => new CapturedWindowRow(w)).ToList();
        WindowsList.ItemsSource = _rows;
    }

    public static IReadOnlyList<AppWindowInfo> Pick(Window owner)
    {
        var windows = WindowEnumerator.GetAppWindows(Environment.ProcessId, includeFrameHosted: false);
        var dialog = new WorkspaceCaptureDialog(windows) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog._rows.Where(r => r.IsChecked).Select(r => r.Info).ToList() : Array.Empty<AppWindowInfo>();
    }

    private void OnAdd(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;
}
