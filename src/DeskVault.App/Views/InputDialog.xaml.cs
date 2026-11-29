using System.Windows;
using System.Windows.Input;
using DeskVault.App.Services;
using Microsoft.Win32;

namespace DeskVault.App.Views;

/// <summary>Small Fluent dialog for text input and confirmations.</summary>
public partial class InputDialog
{
    private InputDialog(string title, string prompt, string? message, string? initial, bool confirmOnly, string? okText, bool danger)
    {
        InitializeComponent();
        Title = title;
        TitleBarControl.Title = title;
        PromptText.Text = prompt;
        if (!string.IsNullOrWhiteSpace(message))
        {
            MessageText.Text = message;
            MessageText.Visibility = Visibility.Visible;
        }
        if (confirmOnly) InputBox.Visibility = Visibility.Collapsed;
        else InputBox.Text = initial ?? "";
        if (okText != null) OkButton.Content = okText;
        // White text on a deep red (DV.DangerButton), never WPF-UI's black on bright red.
        if (danger)
        {
            OkButton.Style = (Style)FindResource("DV.DangerButton");
            // The XAML sets Primary locally, which would win over the style: back to Secondary so the red applies.
            OkButton.Appearance = Wpf.Ui.Controls.ControlAppearance.Secondary;
        }
        Loaded += (_, _) =>
        {
            Activate();
            if (!confirmOnly)
            {
                InputBox.Focus();
                InputBox.SelectAll();
            }
        };
    }

    public string Value => InputBox.Text.Trim();

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (InputBox.Visibility == Visibility.Visible && Value.Length == 0) return;
        DialogResult = true;
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private void OnInputKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) OnOk(sender, e);
    }

    public static string? Ask(string prompt, string? initial = null, string? title = null)
    {
        var d = new InputDialog(title ?? "DeskVault", prompt, null, initial, false, null, false);
        return d.ShowDialog() == true ? d.Value : null;
    }

    public static bool Confirm(string prompt, string? message = null, string? okText = null, bool danger = false)
    {
        var d = new InputDialog("DeskVault", prompt, message, null, true, okText, danger);
        return d.ShowDialog() == true;
    }

    /// <summary>
    /// Sandbox walkthrough: a danger confirmation on screen without waiting for an answer (for its screenshot; the
    /// walkthrough closes it, nothing is ever confirmed).
    /// </summary>
    internal static InputDialog DemoConfirm(string prompt, string? message, string? okText)
    {
        var d = new InputDialog("DeskVault", prompt, message, null, true, okText, true);
        d.Show();
        return d;
    }

    public static string? PickFolder(string? initial = null)
    {
        var dlg = new OpenFolderDialog { Title = Loc.T("S.Dialog.PickFolder") };
        if (!string.IsNullOrWhiteSpace(initial) && System.IO.Directory.Exists(initial)) dlg.InitialDirectory = initial;
        return dlg.ShowDialog() == true ? dlg.FolderName : null;
    }

    public static string? PickProgram()
    {
        var dlg = new OpenFileDialog
        {
            Title = Loc.T("S.Dialog.PickProgram"),
            Filter = Loc.T("S.Dialog.ProgramFilter") + "|*.exe;*.bat;*.cmd;*.lnk|" + Loc.T("S.Dialog.AllFiles") + "|*.*",
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }
}
