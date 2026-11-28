using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DeskVault.Win32;

namespace DeskVault.App.Views;

public sealed record ToastAction(string Label, Action Execute, bool Primary = false);

/// <summary>
/// Windows 10 LTSC compatible bottom-right notification (no WinRT toast APIs): never takes focus,
/// fades out after 5 s, pauses while hovered and hosts clickable action buttons.
/// </summary>
public partial class FloatingToastWindow : Window
{
    private readonly DispatcherTimer _timer;
    private bool _closing;

    public FloatingToastWindow(string title, string message, IReadOnlyList<ToastAction> actions, TimeSpan? duration = null)
    {
        InitializeComponent();
        TitleText.Text = title;
        MessageText.Text = message;
        MessageText.Visibility = string.IsNullOrWhiteSpace(message) ? Visibility.Collapsed : Visibility.Visible;
        foreach (var action in actions)
        {
            var b = new Wpf.Ui.Controls.Button
            {
                Content = action.Label,
                Margin = new Thickness(0, 0, 8, 0),
                Padding = new Thickness(12, 4, 12, 5),
                Appearance = action.Primary ? Wpf.Ui.Controls.ControlAppearance.Primary : Wpf.Ui.Controls.ControlAppearance.Secondary,
            };
            b.Click += (_, _) =>
            {
                FadeOut();
                action.Execute();
            };
            ActionsPanel.Children.Add(b);
        }
        ActionsPanel.Visibility = actions.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        _timer = new DispatcherTimer { Interval = duration ?? TimeSpan.FromSeconds(5) };
        _timer.Tick += (_, _) => FadeOut();
        MouseEnter += (_, _) => _timer.Stop();
        MouseLeave += (_, _) => { if (!_closing) _timer.Start(); };
        Opacity = 0;
    }

    public event EventHandler? Dismissed;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DesktopLayerHelper.ApplyToolWindowStyle(new WindowInteropHelper(this).Handle, noActivate: true);
    }

    public void SlideIn(double left, double top)
    {
        Left = left;
        Top = top + 24;
        BeginAnimation(TopProperty, new DoubleAnimation(top + 24, top, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        _timer.Start();
    }

    public void MoveTo(double top) =>
        BeginAnimation(TopProperty, new DoubleAnimation(top, TimeSpan.FromMilliseconds(180)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });

    private void OnClose(object sender, RoutedEventArgs e) => FadeOut();

    public void FadeOut()
    {
        if (_closing) return;
        _closing = true;
        _timer.Stop();
        var anim = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(260));
        anim.Completed += (_, _) =>
        {
            Close();
            Dismissed?.Invoke(this, EventArgs.Empty);
        };
        BeginAnimation(OpacityProperty, anim);
    }
}
