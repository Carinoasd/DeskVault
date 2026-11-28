using System.Diagnostics;
using System.Net.Http;
using System.Windows;
using DeskVault.App.Services;
using DeskVault.Core.Infrastructure;
using DeskVault.Core.Updates;

namespace DeskVault.App.Views;

/// <summary>A newer GitHub release: version, release notes, open the download page or update and restart.</summary>
public partial class UpdateDialog
{
    private static UpdateDialog? _open;
    private readonly ReleaseInfo _release;
    private CancellationTokenSource? _download;

    private UpdateDialog(ReleaseInfo release)
    {
        InitializeComponent();
        _release = release;
        var title = Loc.T("S.Update.Title");
        Title = title;
        TitleBarControl.Title = title;
        HeadText.Text = Loc.F("S.Update.Available", release.Version);
        CurrentText.Text = Loc.F("S.Update.Current", UpdateService.CurrentVersion);
        NotesText.Text = UpdatePolicy.NotesSummary(release.Body, 24, 2400);
        var canInstall = UpdateService.CanSelfUpdate && UpdatePolicy.PickAsset(release) != null;
        InstallButton.IsEnabled = canInstall;
        if (!canInstall) ShowStatus(Loc.T("S.Update.ManualOnly"));
    }

    public static void ShowFor(ReleaseInfo release)
    {
        _open?.Close();
        _open = new UpdateDialog(release);
        _open.Closed += (_, _) => _open = null;
        _open.Show();
        _open.Activate();
    }

    private void ShowStatus(string text)
    {
        StatusText.Text = text;
        StatusText.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Only DeskVault's own GitHub releases page is opened.</summary>
    private void OnOpenPage(object sender, RoutedEventArgs e)
    {
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(UpdatePolicy.PageFor(_release).AbsoluteUri) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            AppLogger.Warn("Opening the release page failed", ex);
        }
    }

    private async void OnInstall(object sender, RoutedEventArgs e)
    {
        InstallButton.IsEnabled = false;
        ProgressPanel.Visibility = Visibility.Visible;
        ShowStatus(Loc.T("S.Update.Downloading"));
        _download = new CancellationTokenSource(TimeSpan.FromMinutes(15));
        try
        {
            var progress = new Progress<double>(p => Progress.Value = p);
            await UpdateService.InstallAsync(_release, progress, _download.Token);
            ShowStatus(Loc.T("S.Update.Restarting"));
        }
        catch (Exception ex) when (ex is UpdateSecurityException or HttpRequestException or OperationCanceledException or System.IO.IOException
                                       or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            AppLogger.Warn("Update failed", ex);
            ProgressPanel.Visibility = Visibility.Collapsed;
            ShowStatus(Loc.T("S.Update.Failed") + "  " + ex.Message);
            InstallButton.IsEnabled = true;
        }
    }

    private void OnLater(object sender, RoutedEventArgs e)
    {
        _download?.Cancel();
        Close();
    }
}
