using System.Windows;
using System.Windows.Controls;

namespace DeskVault.App.Controls;

/// <summary>
/// Start11-style visual selector card: rounded white card with a pure-XAML vector wireframe preview
/// on a soft blue panel, bold title and a short grey description. Checked = 2 px Fluent blue border + ✓.
/// </summary>
public class SelectorCard : RadioButton
{
    static SelectorCard()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(SelectorCard), new FrameworkPropertyMetadata(typeof(SelectorCard)));
    }

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(SelectorCard), new PropertyMetadata(""));

    public static readonly DependencyProperty DescriptionProperty =
        DependencyProperty.Register(nameof(Description), typeof(string), typeof(SelectorCard), new PropertyMetadata(""));

    public static readonly DependencyProperty PreviewProperty =
        DependencyProperty.Register(nameof(Preview), typeof(object), typeof(SelectorCard), new PropertyMetadata(null));

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public object? Preview
    {
        get => GetValue(PreviewProperty);
        set => SetValue(PreviewProperty, value);
    }
}

/// <summary>Page header: 28 px SemiBold title, short guiding subtitle on the left and the module master switch on the right.</summary>
public class PageHeader : Control
{
    static PageHeader()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(PageHeader), new FrameworkPropertyMetadata(typeof(PageHeader)));
    }

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(PageHeader), new PropertyMetadata(""));

    public static readonly DependencyProperty SubtitleProperty =
        DependencyProperty.Register(nameof(Subtitle), typeof(string), typeof(PageHeader), new PropertyMetadata(""));

    public static readonly DependencyProperty ShowSwitchProperty =
        DependencyProperty.Register(nameof(ShowSwitch), typeof(bool), typeof(PageHeader), new PropertyMetadata(false));

    public static readonly DependencyProperty IsOnProperty =
        DependencyProperty.Register(nameof(IsOn), typeof(bool), typeof(PageHeader),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault));

    public static readonly DependencyProperty ExtraContentProperty =
        DependencyProperty.Register(nameof(ExtraContent), typeof(object), typeof(PageHeader), new PropertyMetadata(null));

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public string Subtitle
    {
        get => (string)GetValue(SubtitleProperty);
        set => SetValue(SubtitleProperty, value);
    }

    public bool ShowSwitch
    {
        get => (bool)GetValue(ShowSwitchProperty);
        set => SetValue(ShowSwitchProperty, value);
    }

    public bool IsOn
    {
        get => (bool)GetValue(IsOnProperty);
        set => SetValue(IsOnProperty, value);
    }

    /// <summary>Optional element placed at the top-right (e.g. a "Restart" style action).</summary>
    public object? ExtraContent
    {
        get => GetValue(ExtraContentProperty);
        set => SetValue(ExtraContentProperty, value);
    }
}
