using System.Windows;
using System.Windows.Input;
using DeskVault.App.Controls;
using DeskVault.App.Services;
using DeskVault.App.ViewModels;
using DeskVault.Core.Models;

namespace DeskVault.App.Views;

/// <summary>Translucent sticky note / to-do / countdown box on the desktop layer.</summary>
public partial class StickyNoteWindow
{
    private readonly StickyNoteViewModel _vm;
    private bool _menuOpen;

    public StickyNoteWindow(StickyNoteViewModel vm)
    {
        _vm = vm;
        DataContext = vm;
        InitializeComponent();
        Deactivated += (_, _) => _vm.Flush();
    }

    public StickyNoteViewModel ViewModel => _vm;

    protected override bool IsBusy => _menuOpen || IsKeyboardFocusWithin;

    public void ApplyOptions(AppSettings settings, StickyNote note)
    {
        GridSnap = settings.GridSnap;
        IsLayoutLocked = settings.LockLayout || note.IsLocked;
        AutoCollapse = note.AutoCollapse;
    }

    protected override void OnGeometryCommitted(PixelRect expandedBounds, bool collapsed)
    {
        _vm.Note.Bounds = expandedBounds;
        _vm.Note.IsCollapsed = collapsed;
        _vm.MarkDirty();
        _vm.Flush();
    }

    protected override void OnCollapsedVisualChanged(bool collapsed)
    {
        _vm.IsCollapsed = collapsed;
        TitleBar.SetResourceReference(System.Windows.Controls.Border.CornerRadiusProperty,
            collapsed ? "Glass.TitleCornerRadiusCollapsed" : "Glass.TitleCornerRadius");
        Body.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        Grips.Visibility = Body.Visibility;
        CollapseButton.Content = collapsed ? "\uE70D" : "\uE70E";
    }

    protected override void OnClosed(EventArgs e)
    {
        _vm.Flush();
        base.OnClosed(e);
    }

    private void OnTitleDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            ToggleCollapse();
            e.Handled = true;
            return;
        }
        BeginMove(e);
    }

    private void OnCollapseClick(object sender, RoutedEventArgs e) => ToggleCollapse();

    private void OnGripDown(object sender, MouseButtonEventArgs e) => OnResizeGripDown(sender, e);

    private void OnTitleRightClick(object sender, MouseButtonEventArgs e)
    {
        ShowMenu(null);
        e.Handled = true;
    }

    private void OnMenuClick(object sender, RoutedEventArgs e) => ShowMenu(MenuButton);

    private void OnTodoKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        _vm.AddTodoCommand.Execute(null);
        e.Handled = true;
    }

    private void OpenMenu(MenuBuilder menu, UIElement? target)
    {
        _menuOpen = true;
        menu.Open(target, () =>
        {
            _menuOpen = false;
            RearmAutoCollapse();
        });
    }

    private void ShowMenu(UIElement? target)
    {
        var note = _vm.Note;
        var material = AppHost.Current.Settings.Material;
        var m = new MenuBuilder()
            .Item("S.Note.Rename", "\uE8AC", () => NoteCommands.Rename(note))
            .Item("S.Count.Add", "\uE787", () => _vm.AddCountdownCommand.Execute(null))
            .Separator()
            .Check("S.Shelf.AutoCollapse", note.AutoCollapse, () => NoteCommands.SetAutoCollapse(note, !note.AutoCollapse))
            .Check("S.Shelf.LockLayout", note.IsLocked, () => NoteCommands.SetLocked(note, !note.IsLocked))
            .Sub("S.Shelf.Material", "\uE790", s =>
            {
                s.Check("S.Material.Frost", material == BoxMaterial.Frost, () => ShelfCommands.SetMaterial(BoxMaterial.Frost));
                s.Check("S.Material.Dark", material == BoxMaterial.Dark, () => ShelfCommands.SetMaterial(BoxMaterial.Dark));
                s.Check("S.Material.Clear", material == BoxMaterial.Clear, () => ShelfCommands.SetMaterial(BoxMaterial.Clear));
            })
            .Separator()
            .Item("S.Note.New", "\uE710", () => NoteCommands.CreateInteractive())
            .Item("S.Note.Delete", "\uE74D", () => NoteCommands.Delete(note))
            .Separator()
            .Item("S.Shelf.HideAll", "\uE7B3", () => AppHost.Current.ToggleDesktopWindows());
        ShelfBoxWindow.DashboardMenuHook?.Invoke(m);
        OpenMenu(m, target);
    }

    private void OnCountdownRightClick(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not CountdownViewModel cd) return;
        e.Handled = true;
        var m = new MenuBuilder()
            .Item("S.Count.Edit", "\uE70F", () => _vm.EditCountdownCommand.Execute(cd))
            .Item(cd.IsCompleted ? "S.Count.Reopen" : "S.Count.MarkDone", "\uE73E", () => _vm.CompleteCountdownCommand.Execute(cd),
                headerOverride: cd.IsCompleted ? null : cd.CompleteText)
            .Separator()
            .Item("S.Common.Delete", "\uE74D", () => _vm.DeleteCountdownCommand.Execute(cd));
        OpenMenu(m, null);
    }
}
