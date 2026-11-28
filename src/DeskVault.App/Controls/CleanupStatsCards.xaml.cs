using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using DeskVault.App.Services;
using DeskVault.Core.Cleaners;

namespace DeskVault.App.Controls;

/// <summary>
/// Totals at the top of the tidy and history pages: files archived by the rules, the space the clean-ups and archives
/// freed, and the entries the whitelist protects. Read again each time the page is shown.
/// </summary>
public partial class CleanupStatsCards : UserControl
{
    public CleanupStatsCards()
    {
        InitializeComponent();
        Loaded += (_, _) => Refresh();
        IsVisibleChanged += (_, e) =>
        {
            if (e.NewValue is true) Refresh();
        };
    }

    public void Refresh()
    {
        if (!AppHost.IsInitialized) return;
        var stats = AppHost.Current.Repository.GetCleanupStats();
        var s = AppHost.Current.Settings;
        ArchivedValue.Text = stats.ArchivedCount.ToString("#,0", CultureInfo.CurrentCulture);
        FreedValue.Text = LargeFileScanner.FormatSize(stats.FreedBytes);
        ProtectedValue.Text = (s.PinnedPaths.Count + s.WhitelistNames.Count + s.WhitelistExtensions.Count).ToString("#,0", CultureInfo.CurrentCulture);
    }
}
