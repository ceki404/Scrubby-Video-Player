using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace FramePlayer.Ui;

/// <summary>
/// One row of the "…" menu (DESIGN.md 5.1): 36 high, side padding 16, an optional 20 box before the label, something
/// at the right. The menu draws its own ring on the row, because the keyboard focus stays on the video while the menu
/// is open.
/// </summary>
internal sealed class MoreRow : Grid
{
    private readonly StateFill _fill = new() { IsHitTestVisible = false };
    private readonly Rectangle _ring = new() { Margin = new Thickness(2), RadiusX = 6, RadiusY = 6, StrokeThickness = 2, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
    private readonly Border _line = new() { Height = 1, VerticalAlignment = VerticalAlignment.Top, IsHitTestVisible = false };
    private string _labelColor = "text";
    private bool _pressed;

    /// <param name="key">Names the row for the ring and the tests: "show", "track", "track:1", "delay", "playlist:ID", "new", "tag:2", "setup".</param>
    /// <param name="leading">Stands in a 20 box before the label, 8 before it.</param>
    /// <param name="trailing">Stands at the right end.</param>
    /// <param name="indent">The label starts this much further right.</param>
    /// <param name="wholeRow">A click anywhere on the row uses it, and it has hover and pressed fills.</param>
    /// <param name="trailingTakesRoom">The label is as wide as its text and the trailing part gets the rest (a value that may be long).</param>
    public MoreRow(string key, string label, FrameworkElement? leading = null, FrameworkElement? trailing = null, double indent = 0, bool wholeRow = false, bool trailingTakesRoom = false)
    {
        (Key, WholeRow) = (key, wholeRow);
        SetResourceReference(HeightProperty, "row-h-dense");
        Background = Brushes.Transparent;
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = trailingTakesRoom ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = trailingTakesRoom ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });

        foreach (var under in new FrameworkElement[] { _fill, _line })
        {
            SetColumnSpan(under, 3);
            Children.Add(under);
        }

        double start = Metrics.Space4 + indent;
        if (leading != null)
        {
            leading.HorizontalAlignment = HorizontalAlignment.Center;
            leading.VerticalAlignment = VerticalAlignment.Center;
            Children.Add(new Grid { Width = Metrics.IconSize, Margin = new Thickness(start, 0, Metrics.Space2, 0), Children = { leading } });
            start += Metrics.IconSize + Metrics.Space2;
        }
        Label = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(leading is null ? start : 0, 0, 0, 0) };
        Label.SetResourceReference(StyleProperty, "body");
        SetColumn(Label, 1);
        Children.Add(Label);
        if (trailing != null)
        {
            trailing.VerticalAlignment = VerticalAlignment.Center;
            trailing.HorizontalAlignment = HorizontalAlignment.Right;
            trailing.Margin = new Thickness(Metrics.Space3, 0, Metrics.Space4, 0);
            SetColumn(trailing, 2);
            Children.Add(trailing);
        }

        // A separator on top of every row except the first of its section: from where the label starts to 16 before the right edge.
        _line.Margin = new Thickness(start, 0, Metrics.Space4, 0);
        _line.SetResourceReference(Border.BackgroundProperty, "separator");
        _ring.SetResourceReference(Shape.StrokeProperty, "focus");
        SetColumnSpan(_ring, 3);
        Children.Add(_ring);

        IsEnabledChanged += (_, _) => ShowEnabled();
        ShowEnabled();
    }

    public string Key { get; }
    public TextBlock Label { get; }
    public bool WholeRow { get; }
    /// <summary>Enter with the ring on the row, and a click when the whole row is clickable. Null: the ring skips the row.</summary>
    public Action? Use { get; set; }
    /// <summary>Left (-1) and Right (+1) with the ring on the row.</summary>
    public Action<int>? Step { get; set; }
    /// <summary>The label keeps this colour while the row is enabled: "accent" for a link row.</summary>
    public string LabelColor { get => _labelColor; set { _labelColor = value; ShowEnabled(); } }

    public bool IsStop => IsEnabled && Use != null && Visibility == Visibility.Visible;
    public bool HasRing { get => _ring.Visibility == Visibility.Visible; set => _ring.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }
    public bool HasLine { get => _line.Visibility == Visibility.Visible; set => _line.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }
    internal double LineStart => _line.Margin.Left;

    private void ShowEnabled()
    {
        Label.SetResourceReference(TextBlock.ForegroundProperty, IsEnabled ? LabelColor : "text-disabled");
        ShowFill();
    }

    private void ShowFill() => (_fill.IsHot, _fill.IsDown) = (WholeRow && IsEnabled && Use != null && IsMouseOver, _pressed);

    protected override void OnMouseEnter(MouseEventArgs e) => ShowFill();

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        _pressed = false;
        ShowFill();
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!WholeRow || Use is null) return;
        e.Handled = true;
        _pressed = true;
        ShowFill();
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_pressed) return;
        e.Handled = true;
        _pressed = false;
        ShowFill();
        Use?.Invoke();
    }
}
