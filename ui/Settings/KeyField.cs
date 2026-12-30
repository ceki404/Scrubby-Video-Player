using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace FramePlayer.Ui;

/// <summary>
/// The key field of a shortcut row (DESIGN.md 6.10): 120 x 36, the key as key caps. It only shows; its row decides
/// what a click and a key press do.
/// </summary>
internal sealed class KeyField : KitButton
{
    // Named by the 0.9.0 style for this class in Styles.xaml, which this field no longer uses.
    public static readonly DependencyProperty IsRingShownProperty =
        DependencyProperty.Register(nameof(IsRingShown), typeof(bool), typeof(KeyField), new PropertyMetadata(false));
    public static readonly DependencyProperty HasKeyProperty =
        DependencyProperty.Register(nameof(HasKey), typeof(bool), typeof(KeyField), new PropertyMetadata(false));

    private readonly Border _back = new() { CornerRadius = Metrics.RadiusMd, BorderThickness = new Thickness(1) };
    private readonly Border _ring = new()
    {
        BorderThickness = new Thickness(Metrics.FocusRing), CornerRadius = new CornerRadius(12), Margin = new Thickness(-(Metrics.FocusRing + Metrics.FocusGap)),
        IsHitTestVisible = false, Visibility = Visibility.Collapsed,
    };
    private readonly KeyCaps _caps = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _text = SettingsParts.Text("", "body", "text-muted");
    private readonly Border _clear;
    private bool _listening, _clash;

    public KeyField()
    {
        var template = new ControlTemplate(typeof(KeyField)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        template.Seal();
        Template = template;
        SetResourceReference(WidthProperty, "key-field-w");
        SetResourceReference(HeightProperty, "control-h");
        FocusVisualStyle = null; // the ring is drawn here: it also shows while listening after a click
        Padding = new Thickness(0);
        VerticalAlignment = VerticalAlignment.Center;
        InputMethod.SetIsInputMethodEnabled(this, false);

        _ring.SetResourceReference(Border.BorderBrushProperty, "focus");
        _text.VerticalAlignment = VerticalAlignment.Center;
        var cross = new Ui.Icon { Kind = "close", Size = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        cross.SetResourceReference(Ui.Icon.ForegroundProperty, "text-muted");
        // Stands on the field's own colour, so it covers a cap below it.
        _clear = new Border { Width = 24, Height = 24, Margin = new Thickness(0, 0, 4, 0), HorizontalAlignment = HorizontalAlignment.Right, CornerRadius = Metrics.RadiusSm, Child = cross, Visibility = Visibility.Collapsed };
        _clear.SetResourceReference(Border.BackgroundProperty, "field");
        _clear.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true; // the cross, not the field
            ClearClicked?.Invoke();
        };
        // Long combinations shrink to fit.
        var shown = new Viewbox
        {
            StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(8, 2, 8, 2), HorizontalAlignment = HorizontalAlignment.Center,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _caps, _text } },
        };
        Content = new Grid { Children = { _back, shown, _clear, _ring } };
        IsKeyboardFocusedChanged += (_, _) => ShowState();
        ShowKey([], false);
    }

    /// <summary>The cross was clicked: the key is to be taken away.</summary>
    public event Action? ClearClicked;

    public bool IsRingShown { get => (bool)GetValue(IsRingShownProperty); private set => SetValue(IsRingShownProperty, value); }
    public bool HasKey { get => (bool)GetValue(HasKeyProperty); private set => SetValue(HasKeyProperty, value); }

    internal IReadOnlyList<string> Caps => _caps.Caps;
    internal string Text => _text.Text;
    internal bool IsListening => _listening;
    internal bool ShowsClash => _clash;
    internal bool ShowsClear => _clear.Visibility == Visibility.Visible;
    internal string FillToken { get; private set; } = "field";
    internal string OutlineToken { get; private set; } = "border";
    internal void ClickClear() => ClearClicked?.Invoke();

    /// <summary>At rest: the key as caps, or "None".</summary>
    public void ShowKey(IReadOnlyList<string> caps, bool clash) => Show(caps, caps.Count == 0 ? "None" : "", false, clash);

    /// <summary>Listening: "Press a key", or the modifiers held so far followed by "…".</summary>
    public void ShowListening(IReadOnlyList<string> modifiers) => Show(modifiers, modifiers.Count == 0 ? "Press a key" : "…", true, false);

    private void Show(IReadOnlyList<string> caps, string text, bool listening, bool clash)
    {
        (_listening, _clash) = (listening, clash);
        _caps.Caps = caps;
        _text.Text = text;
        _text.Margin = new Thickness(caps.Count > 0 && text.Length > 0 ? 4 : 0, 0, 0, 0);
        foreach (var cap in _caps.Children.OfType<Border>())
        {
            cap.SetResourceReference(Border.BorderBrushProperty, clash ? "danger" : "border");
            (cap.Child as TextBlock)?.SetResourceReference(TextBlock.ForegroundProperty, clash ? "danger" : "text");
        }
        HasKey = caps.Count > 0 && !listening;
        AutomationProperties.SetHelpText(this, caps.Count > 0 ? string.Join("+", caps) + text : text);
        ShowState();
    }

    private void ShowState()
    {
        (FillToken, OutlineToken) = (_listening ? "block-hover" : "field", _clash ? "danger" : "border");
        _back.SetResourceReference(Border.BackgroundProperty, FillToken);
        _back.SetResourceReference(Border.BorderBrushProperty, OutlineToken);
        IsRingShown = IsKeyboardFocused || _listening;
        _ring.Visibility = IsRingShown ? Visibility.Visible : Visibility.Collapsed;
        _clear.Visibility = HasKey && IsMouseOver ? Visibility.Visible : Visibility.Collapsed;
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        ShowState();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        ShowState();
    }
}

/// <summary>The still drawing of a mouse with its three callouts (DESIGN.md 6.11): a canvas of 408 x 184.</summary>
internal sealed class MouseDrawing : Canvas
{
    public const string Words = "Pan: hold the left button and move the mouse. Zoom: turn the wheel. Fine zoom: Ctrl + wheel.";

    public MouseDrawing()
    {
        (Width, Height) = (408, 184);
        Margin = new Thickness(Metrics.Space4);
        IsHitTestVisible = false;
        AutomationProperties.SetName(this, Words);

        const string body = "M162,74 A42,42 0 0 1 246,74 V132 A36,36 0 0 1 210,168 H198 A36,36 0 0 1 162,132 Z";
        Shape(body, fill: "field");
        Shape("M162,92 V74 A42,42 0 0 1 204,32 V92 Z", fill: "separator");
        Shape(body, line: "text-muted", thickness: 1.5);
        Shape("M162,92 H246 M204,32 V48 M204,76 V92", line: "text-muted", thickness: 1.5);
        Shape("M204,32 V14", line: "text-muted", thickness: 1.5);
        Shape("M198,54 A6,6 0 0 1 210,54 V70 A6,6 0 0 1 198,70 Z", fill: "text");
        Shape("M210,56 H256 V44 H264 M210,68 H256 V124 H264 M183,66 H144", line: "text-muted", thickness: 1);
        Shape("M181,66 A2,2 0 1 1 185,66 A2,2 0 1 1 181,66 Z", fill: "text-muted");

        Callout("Pan", "body-strong", "text", 36, right: 138);
        Callout("Hold the left button", "note", "text-muted", 58, right: 138);
        Callout("and move the mouse", "note", "text-muted", 76, right: 138);
        Callout("Zoom", "body-strong", "text", 22, left: 270);
        Callout("Turn the wheel", "note", "text-muted", 44, left: 270);
        Callout("Fine zoom", "body-strong", "text", 102, left: 270);
        Callout("Ctrl + wheel", "note", "text-muted", 124, left: 270);
    }

    internal IEnumerable<TextBlock> Callouts => Children.OfType<TextBlock>();
    internal IEnumerable<Path> Shapes => Children.OfType<Path>();

    private void Shape(string geometry, string? fill = null, string? line = null, double thickness = 0)
    {
        var path = new Path
        {
            Data = Geometry.Parse(geometry), StrokeThickness = thickness,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
        };
        if (fill != null) path.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, fill);
        if (line != null) path.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, line);
        Children.Add(path);
    }

    private void Callout(string text, string style, string colour, double top, double? left = null, double? right = null)
    {
        var line = SettingsParts.Text(text, style, colour);
        SetTop(line, top);
        if (left is { } x) SetLeft(line, x); else SetRight(line, Width - right!.Value);
        Children.Add(line);
    }
}
