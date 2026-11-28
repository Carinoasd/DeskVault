using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DeskVault.App.Services;
using DeskVault.App.ViewModels.Dashboard;

namespace DeskVault.App.Views.Pages;

public partial class SettingsPage
{
    public SettingsPage()
    {
        DataContext = new SettingsPageViewModel();
        InitializeComponent();
    }

    /// <summary>Opens the onboarding wizard (wired at start-up).</summary>
    public static Action OpenOnboarding { get; set; } = OnboardingWizard.ShowWizard;

    /// <summary>Hotkey boxes record the pressed combination instead of typing text.</summary>
    private void OnHotkeyKeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not TextBox box) return;
        e.Handled = true;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.Back or Key.Delete)
        {
            box.Text = "";
            return;
        }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.Tab) return;
        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.None) return;
        var parts = new List<string>();
        if (mods.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (mods.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (mods.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (mods.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        var name = key.ToString();
        if (name.Length == 2 && name[0] == 'D' && char.IsDigit(name[1])) name = name[1..];
        parts.Add(name);
        box.Text = string.Join("+", parts);
    }

    private void OnOnboarding(object sender, RoutedEventArgs e) => OpenOnboarding();

    /// <summary>Sandbox walkthrough (--demo): the sponsor card opened for the capture.</summary>
    internal void DemoExpandSponsor() => SponsorCard.IsExpanded = true;

    /// <summary>Sandbox walkthrough (--demo): the backup section with the .deskvault association switch.</summary>
    internal void DemoBackupSection() =>
        Dispatcher.BeginInvoke(() => AssociationCard.BringIntoView(new Rect(0, -320, AssociationCard.ActualWidth, AssociationCard.ActualHeight + 400)),
            System.Windows.Threading.DispatcherPriority.Loaded);
}
