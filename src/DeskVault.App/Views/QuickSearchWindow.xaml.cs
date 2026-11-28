using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using DeskVault.App.Services;
using DeskVault.App.ViewModels;
using DeskVault.Core.Engine;
using DeskVault.Win32;

namespace DeskVault.App.Views;

/// <summary>Alt+Q search bar: pinyin initials + fuzzy + frecency over shelves, desktop and archived files.</summary>
public partial class QuickSearchWindow
{
    private readonly QuickSearchViewModel _vm;
    private readonly Debouncer _debouncer;
    private readonly Wpf.Ui.Controls.Button[] _actionButtons;
    /// <summary>True after ↑ / ↓ picked a result: Space then previews it instead of typing a space.</summary>
    private bool _navigating;

    public QuickSearchWindow(SearchService service)
    {
        _vm = new QuickSearchViewModel(service);
        DataContext = _vm;
        InitializeComponent();
        _debouncer = new Debouncer(TimeSpan.FromMilliseconds(120), () => Dispatcher.BeginInvoke(_vm.Search));
        _actionButtons = new[]
        {
            MakeAction("S.Search.ActOpen", QuickAction.Open),
            MakeAction("S.Search.ActAdmin", QuickAction.OpenAdmin),
            MakeAction("S.Search.ActReveal", QuickAction.Reveal),
            MakeAction("S.Search.ActCopy", QuickAction.CopyPath),
            MakeAction("S.Search.ActPreview", QuickAction.Preview),
        };
        foreach (var b in _actionButtons) ActionBar.Items.Add(b);
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(QuickSearchViewModel.Action) or nameof(QuickSearchViewModel.ShowActions)) HighlightAction();
            if (e.PropertyName == nameof(QuickSearchViewModel.Selected) && _vm.Selected != null) ResultList.ScrollIntoView(_vm.Selected);
        };
    }

    private Wpf.Ui.Controls.Button MakeAction(string key, QuickAction action)
    {
        var b = new Wpf.Ui.Controls.Button { Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(12, 5, 12, 6) };
        b.SetResourceReference(ContentProperty, key);
        b.Click += (_, _) => Run(action);
        return b;
    }

    private void HighlightAction()
    {
        for (var i = 0; i < _actionButtons.Length; i++)
            _actionButtons[i].Appearance = _vm.ShowActions && i == (int)_vm.Action
                ? Wpf.Ui.Controls.ControlAppearance.Primary
                : Wpf.Ui.Controls.ControlAppearance.Secondary;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DesktopLayerHelper.ApplyToolWindowStyle(new WindowInteropHelper(this).Handle);
    }

    /// <summary>Shows the bar centred in the upper third of the monitor under the cursor.</summary>
    public void ShowBar(string? initialQuery = null)
    {
        _vm.Query = initialQuery ?? "";
        _vm.Search();
        Show();
        var cursor = DesktopLayerHelper.GetCursorPosition();
        var monitor = DesktopLayerHelper.MonitorFromPhysicalPoint(cursor.X, cursor.Y);
        if (monitor != null)
        {
            var scale = monitor.DpiScale;
            var w = ActualWidth * scale;
            var hwnd = new WindowInteropHelper(this).Handle;
            var rect = new Core.Models.PixelRect(monitor.WorkArea.Left + (monitor.WorkArea.Width - w) / 2,
                monitor.WorkArea.Top + monitor.WorkArea.Height * 0.18, w, ActualHeight * scale);
            DesktopLayerHelper.SetWindowBounds(hwnd, rect, keepZOrder: false);
        }
        Activate();
        QueryBox.Focus();
        Keyboard.Focus(QueryBox);
    }

    public void HideBar()
    {
        _debouncer.Cancel();
        Hide();
    }

    /// <summary>Loses focus: hides, except while its own quick preview is open (it comes back when the preview closes).</summary>
    private void OnDeactivated(object? sender, EventArgs e)
    {
        if (QuickPreviewWindow.IsOpen) return;
        HideBar();
    }

    private void OnQueryChanged(object sender, TextChangedEventArgs e)
    {
        _navigating = false;
        _debouncer.Trigger();
    }

    /// <summary>Space-bar preview of the selected result, stepping through the result list.</summary>
    private void PreviewSelected()
    {
        if (_vm.Selected == null) return;
        var paths = _vm.Results.Select(r => r.Path).Where(p => System.IO.File.Exists(p) || System.IO.Directory.Exists(p)).ToList();
        var index = paths.FindIndex(p => string.Equals(p, _vm.Selected.Path, StringComparison.OrdinalIgnoreCase));
        if (index < 0) return;
        QuickPreviewWindow.ShowFor(paths, index, () =>
        {
            if (!IsVisible) return;
            Activate();
            QueryBox.Focus();
        });
    }

    private void OnResultDoubleClick(object sender, MouseButtonEventArgs e) => Run(QuickAction.Open);

    private void Run(QuickAction action)
    {
        _debouncer.Flush();
        if (_vm.Selected == null) return;
        // A message row (an expression the calculator cannot read) does nothing; the bar stays open to fix it.
        if (_vm.Selected.Row is { Run: null, CopyText: null }) return;
        if (action == QuickAction.Preview)
        {
            _vm.ShowActions = false;
            PreviewSelected();
            return;
        }
        _vm.Execute(action);
        if (action != QuickAction.CopyPath) HideBar();
        else _vm.ShowActions = false;
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        var shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        switch (e.Key)
        {
            case Key.Escape:
                if (_vm.ShowActions) _vm.ShowActions = false;
                else HideBar();
                e.Handled = true;
                break;
            case Key.Down:
                _debouncer.Flush();
                _vm.Move(1);
                _navigating = true;
                e.Handled = true;
                break;
            case Key.Up:
                _debouncer.Flush();
                _vm.Move(-1);
                _navigating = true;
                e.Handled = true;
                break;
            case Key.Space when (_navigating || _vm.Query.Length == 0) && _vm.Selected != null && !_vm.ShowActions:
                PreviewSelected();
                e.Handled = true;
                break;
            case Key.Tab:
                _debouncer.Flush();
                if (_vm.Selected is { IsSpecial: false })
                {
                    _vm.ShowActions = !_vm.ShowActions;
                    _vm.Action = QuickAction.Open;
                }
                e.Handled = true;
                break;
            case Key.Left when _vm.ShowActions:
                _vm.Action = (QuickAction)Math.Max(0, (int)_vm.Action - 1);
                e.Handled = true;
                break;
            case Key.Right when _vm.ShowActions:
                _vm.Action = (QuickAction)Math.Min(_actionButtons.Length - 1, (int)_vm.Action + 1);
                e.Handled = true;
                break;
            case Key.Enter:
                if (_vm.ShowActions) Run(_vm.Action);
                else if (ctrl) Run(QuickAction.Reveal);
                else if (shift) Run(QuickAction.OpenAdmin);
                else Run(QuickAction.Open);
                e.Handled = true;
                break;
            case Key.C when ctrl && QueryBox.SelectionLength == 0:
                if (_vm.Selected is { } selected)
                {
                    Run(QuickAction.CopyPath);
                    if (!selected.IsSpecial) ToastService.ShowInfo(Loc.T("S.Search.Copied"), selected.Path);
                }
                e.Handled = true;
                break;
        }
    }
}
