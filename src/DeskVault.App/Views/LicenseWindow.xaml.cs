using System.IO;
using System.Windows;
using DeskVault.App.Services;

namespace DeskVault.App.Views;

/// <summary>Shows the embedded THIRD-PARTY-NOTICES.txt and the GNU GPL v3 license text.</summary>
public partial class LicenseWindow
{
    private static LicenseWindow? _open;

    private LicenseWindow()
    {
        InitializeComponent();
        var title = Loc.T("S.About.Licenses");
        Title = title;
        TitleBarControl.Title = title;
        LicenseText.Text = ReadEmbedded("DeskVault.THIRD-PARTY-NOTICES.txt");
    }

    public static void ShowWindow()
    {
        if (_open == null)
        {
            _open = new LicenseWindow();
            _open.Closed += (_, _) => _open = null;
            _open.Show();
        }
        _open.Activate();
    }

    /// <summary>Text of a resource embedded in DeskVault.exe (empty when missing).</summary>
    public static string ReadEmbedded(string name)
    {
        using var stream = typeof(LicenseWindow).Assembly.GetManifestResourceStream(name);
        if (stream == null) return "";
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Replace("\r\n", "\n").Replace("\n", Environment.NewLine);
    }

    private void OnTabChanged(object sender, RoutedEventArgs e)
    {
        if (LicenseText == null) return;
        LicenseText.Text = ReadEmbedded(LicenseTab.IsChecked == true ? "DeskVault.LICENSE.txt" : "DeskVault.THIRD-PARTY-NOTICES.txt");
        LicenseText.ScrollToHome();
    }
}
