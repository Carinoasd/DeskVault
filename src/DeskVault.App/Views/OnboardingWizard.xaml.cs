using System.ComponentModel;
using System.Windows;
using DeskVault.App.Services;
using DeskVault.App.ViewModels;

namespace DeskVault.App.Views;

/// <summary>30-second welcome wizard shown on first start (and on demand from Settings).</summary>
public partial class OnboardingWizard
{
    private readonly OnboardingViewModel _vm;
    private bool _finished;

    public OnboardingWizard()
    {
        _vm = new OnboardingViewModel();
        DataContext = _vm;
        InitializeComponent();
        _vm.PropertyChanged += OnVmChanged;
        UpdateDots();
    }

    public static OnboardingWizard? Current { get; private set; }

    public OnboardingViewModel ViewModel => _vm;

    public static void ShowWizard()
    {
        if (Current != null)
        {
            Current.Activate();
            return;
        }
        Current = new OnboardingWizard();
        Current.Closed += (_, _) => Current = null;
        Current.Show();
        Current.Activate();
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(OnboardingViewModel.Step)) UpdateDots();
    }

    private void UpdateDots()
    {
        Dot1.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, _vm.Step >= 1 ? "DV.Accent" : "DV.Track");
        Dot2.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, _vm.Step >= 2 ? "DV.Accent" : "DV.Track");
        Dot3.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, _vm.Step >= 3 ? "DV.Accent" : "DV.Track");
    }

    /// <summary>Applies the choices; used by the "Start" button and by the sandbox demo.</summary>
    public void FinishWizard()
    {
        var placed = _vm.Finish();
        _finished = true;
        Close();
        ToastService.ShowInfo(Loc.T("S.Onb.DoneTitle"), Loc.F("S.Onb.DoneDetail", placed, AppHost.Current.Settings.HotkeySearch));
    }

    private void OnFinish(object sender, RoutedEventArgs e) => FinishWizard();

    private void OnSkip(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_finished) OnboardingViewModel.CompleteWithDefaults();
        base.OnClosing(e);
    }
}
