using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace CursedCursor.UI;

/// <summary>
/// A Windows 11 Settings-style row (template in App.xaml). Like the Settings app, the control moves below the
/// text when the card gets narrow, instead of squeezing the text into a thin column.
/// </summary>
public partial class SettingCard : ContentControl
{
    private const double WrapBelowWidth = 500;

    public static readonly DependencyProperty HeaderProperty =
        DependencyProperty.Register(nameof(Header), typeof(string), typeof(SettingCard),
            new PropertyMetadata("", (d, _) => ((SettingCard)d).UpdateAutomation()));

    public static readonly DependencyProperty DescriptionProperty =
        DependencyProperty.Register(nameof(Description), typeof(string), typeof(SettingCard),
            new PropertyMetadata("", (d, _) => { ((SettingCard)d).UpdateParts(); ((SettingCard)d).UpdateAutomation(); }));

    public static readonly DependencyProperty GlyphProperty =
        DependencyProperty.Register(nameof(Glyph), typeof(string), typeof(SettingCard),
            new PropertyMetadata("", (d, _) => ((SettingCard)d).UpdateParts()));

    private FrameworkElement? _description;
    private FrameworkElement? _icon;
    private FrameworkElement? _content;
    private bool? _wrapped;

    public SettingCard()
    {
        DefaultStyleKey = typeof(SettingCard);
        SizeChanged += (_, e) => UpdateLayoutMode(e.NewSize.Width);
    }

    public string Header
    {
        get => (string)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _description = GetTemplateChild("PART_Description") as FrameworkElement;
        _icon = GetTemplateChild("PART_Icon") as FrameworkElement;
        _content = GetTemplateChild("PART_Content") as FrameworkElement;
        _wrapped = null;
        UpdateParts();
        UpdateLayoutMode(ActualWidth);
    }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        UpdateAutomation();
    }

    /// <summary>
    /// Screen readers announce the card's control by the card's title ("Horizontal wrap, toggle switch, on")
    /// instead of an unnamed control. A button with text keeps it, with the title added ("Reset, Reset shortcuts");
    /// buttons showing only an icon, and shortcut buttons, are named by whoever creates them.
    /// </summary>
    private void UpdateAutomation()
    {
        if (Content is not UIElement control) return;
        string? name = control switch
        {
            ShortcutButton => null,
            ButtonBase { Content: string text } => text == Header ? text : $"{text}, {Header}",
            ButtonBase => null,
            _ => Header,
        };
        if (name != null) AutomationProperties.SetName(control, name);
        AutomationProperties.SetHelpText(control, Description);
    }

    private void UpdateParts()
    {
        if (_description != null)
            _description.Visibility = string.IsNullOrEmpty(Description) ? Visibility.Collapsed : Visibility.Visible;
        if (_icon != null)
            _icon.Visibility = string.IsNullOrEmpty(Glyph) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void UpdateLayoutMode(double width)
    {
        if (_content == null || width <= 0) return;
        bool wrap = width < WrapBelowWidth;
        if (wrap == _wrapped) return;
        _wrapped = wrap;

        Grid.SetRow(_content, wrap ? 1 : 0);
        Grid.SetColumn(_content, wrap ? 1 : 2);
        Grid.SetColumnSpan(_content, wrap ? 2 : 1);
        _content.HorizontalAlignment = wrap ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        _content.Margin = wrap ? new Thickness(0, 10, 0, 0) : new Thickness(0);
    }
}
