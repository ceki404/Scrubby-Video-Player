using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace FramePlayer.Ui;

/// <summary>
/// The design system's block (DESIGN.md 2.3): rows in a rounded panel on "block", divided by hairlines, with an
/// optional section title above and, below, an error sentence, a note and an outside link. Rows are usually Row, but
/// any element works. Blocks of one group stand 24 apart. Never a block inside a block.
/// </summary>
public class Block : Decorator
{
    private readonly TextBlock _title = new() { Margin = new Thickness(Metrics.Space4, 0, Metrics.Space4, Metrics.Space2), Visibility = Visibility.Collapsed };
    private readonly TextBlock _note = new() { Margin = new Thickness(Metrics.Space4, Metrics.Space2, Metrics.Space4, 0), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly TextBlock _error = new() { Margin = new Thickness(Metrics.Space4, Metrics.Space2, Metrics.Space4, 0), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly Border _link = new() { Margin = new Thickness(Metrics.Space4, Metrics.Space2, Metrics.Space4, 0), HorizontalAlignment = HorizontalAlignment.Left, Visibility = Visibility.Collapsed };
    private readonly BlockRows _rows = new();

    public Block()
    {
        SetResourceReference(MaxWidthProperty, "block-w");
        foreach (var (text, style, color) in new[] { (_title, "section", "text-muted"), (_note, "note", "text-muted"), (_error, "note", "danger") })
        {
            text.SetResourceReference(StyleProperty, style);
            text.SetResourceReference(TextBlock.ForegroundProperty, color);
        }
        Child = new StackPanel { Children = { _title, _rows, _error, _note, _link } };
    }

    /// <summary>The section title above the block; null = none.</summary>
    public string? Title { get => Shown(_title); set => Show(_title, value); }
    /// <summary>The note below the block, at most two sentences; null = none.</summary>
    public string? Note { get => Shown(_note); set => Show(_note, value); }
    /// <summary>One sentence in "danger" below the block, before the note; null = none.</summary>
    public string? Error { get => Shown(_error); set => Show(_error, value); }
    /// <summary>The outside link below the block or its note; null = none.</summary>
    public Link? Link
    {
        get => _link.Child as Link;
        set
        {
            _link.Child = value;
            _link.Visibility = value is null ? Visibility.Collapsed : Visibility.Visible;
        }
    }
    /// <summary>The rows, top to bottom. A collapsed row leaves no hairline behind.</summary>
    public UIElementCollection Rows => _rows.Children;
    /// <summary>Rows 36 high instead of 44: for long lists.</summary>
    public bool IsDense { get => _rows.IsDense; set { _rows.IsDense = value; _rows.InvalidateMeasure(); } }

    internal TextBlock TitleElement => _title;
    internal TextBlock NoteElement => _note;
    internal TextBlock ErrorElement => _error;
    internal BlockRows RowsPanel => _rows;

    private static string? Shown(TextBlock text) => text.Visibility == Visibility.Visible ? text.Text : null;

    private static void Show(TextBlock text, string? value)
    {
        text.Text = value ?? "";
        text.Visibility = value is null ? Visibility.Collapsed : Visibility.Visible;
    }
}

/// <summary>The rounded container of a block: stacks its rows and draws the hairlines over them.</summary>
internal sealed class BlockRows : Panel
{
    private static readonly DependencyProperty LineProperty = DependencyProperty.Register("Line", typeof(Brush), typeof(BlockRows),
        new PropertyMetadata(null, (d, _) => ((BlockRows)d).DrawLines()));

    private readonly DrawingVisual _lines = new();
    private readonly List<double> _lineTops = [];

    public BlockRows()
    {
        AddVisualChild(_lines);
        SetResourceReference(BackgroundProperty, "block");
        Surface.SetOn(this, SurfaceKind.Block);
        SetResourceReference(LineProperty, "separator");
    }

    public bool IsDense { get; set; }

    /// <summary>For the tests: where the hairlines are, from the top; and where they begin, from the left.</summary>
    internal IReadOnlyList<double> LineTops => _lineTops;
    internal double LineInset { get; private set; }

    protected override int VisualChildrenCount => base.VisualChildrenCount + 1;
    protected override Visual GetVisualChild(int index) => index < base.VisualChildrenCount ? base.GetVisualChild(index) : _lines;

    protected override Size MeasureOverride(Size available)
    {
        double width = 0, height = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (child is Row row) row.IsDense = IsDense;
            child.Measure(new Size(available.Width, double.PositiveInfinity));
            width = Math.Max(width, child.DesiredSize.Width);
            height += child.DesiredSize.Height;
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size size)
    {
        double y = 0;
        _lineTops.Clear();
        foreach (UIElement child in InternalChildren)
        {
            if (child.Visibility == Visibility.Collapsed) continue;
            if (y > 0) _lineTops.Add(y);
            child.Arrange(new Rect(0, y, size.Width, child.DesiredSize.Height));
            y += child.DesiredSize.Height;
        }
        // Past the icon or tile, so the hairline begins where the text begins.
        double lead = InternalChildren.OfType<Row>().Select(r => r.LeadWidth).DefaultIfEmpty(0).Max();
        LineInset = Metrics.Space4 + (lead > 0 ? lead + Metrics.Space3 : 0);
        Clip = new RectangleGeometry(new Rect(size), Metrics.RadiusLg.TopLeft, Metrics.RadiusLg.TopLeft);
        DrawLines(size.Width);
        return size;
    }

    private void DrawLines() => DrawLines(ActualWidth);

    private void DrawLines(double width)
    {
        using var dc = _lines.RenderOpen();
        if (GetValue(LineProperty) is not Brush brush) return;
        foreach (double top in _lineTops)
            dc.DrawRectangle(brush, null, new Rect(LineInset, top, Math.Max(width - LineInset - Metrics.Space4, 0), 1));
    }
}

/// <summary>The colour of a row's label: accent for an in-app link (its text ends in "…"), danger for what removes.</summary>
public enum RowTone { Normal, Accent, Danger }

/// <summary>
/// One row of a block (DESIGN.md 2.4), 44 high (36 in a dense block). Left: an optional icon (Icon) or icon tile
/// (Icon and Tile), then Title with an optional Subtitle below it. Right, in this order: Value (a value or a status
/// word, muted), Trailing (a switch, tick box, buttons, a field, a stepper), chevron. With IsClickable the whole row
/// hovers, takes the ring and clicks (Click). A row whose Trailing is a TickBox is clickable by itself and toggles
/// the box; a row with a Switch is not: only the switch is. A row with a Stepper takes the ring, and Left and Right
/// step.
/// </summary>
public class Row : KitButton
{
    public static readonly DependencyProperty IsClickableProperty = DependencyProperty.Register(nameof(IsClickable), typeof(bool), typeof(Row),
        new PropertyMetadata(false, (d, _) => ((Row)d).ShowClickable()));

    private readonly Border _lead = new() { Margin = new Thickness(0, 0, Metrics.Space3, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly TextBlock _title = new() { TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _subtitle = new() { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly TextBlock _value = new() { Margin = new Thickness(Metrics.Space3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Visibility = Visibility.Collapsed };
    private readonly Border _trailing = new() { Margin = new Thickness(Metrics.Space3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly Ui.Icon _chevron = new() { Kind = "chevron-right", Margin = new Thickness(Metrics.Space2, 0, -4, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly StackPanel _texts;
    private string? _tile;
    private RowTone _tone;
    private bool _dense;

    public Row()
    {
        Focusable = false;
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        _title.SetResourceReference(StyleProperty, "body");
        _subtitle.SetResourceReference(StyleProperty, "note");
        _subtitle.SetResourceReference(TextBlock.ForegroundProperty, "text-muted");
        IsEnabledChanged += (_, _) => ShowTone();
        _value.SetResourceReference(StyleProperty, "body");
        _value.SetResourceReference(TextBlock.ForegroundProperty, "text-muted");
        _chevron.SetResourceReference(Ui.Icon.ForegroundProperty, "text-muted");
        _texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _title, _subtitle } };

        var grid = new Grid();
        var parts = new FrameworkElement[] { _lead, _texts, _value, _trailing, _chevron };
        for (int i = 0; i < parts.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = i == 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            Grid.SetColumn(parts[i], i);
            grid.Children.Add(parts[i]);
        }
        Content = grid;
    }

    public string Title
    {
        get => _title.Text;
        set
        {
            _title.Text = value;
            AutomationProperties.SetName(this, value);
        }
    }

    /// <summary>Help text below the title, in "note" style; the row grows with it. Null = none.</summary>
    public string? Subtitle
    {
        get => Shown(_subtitle);
        set
        {
            Show(_subtitle, value);
            _texts.Margin = new Thickness(0, value is null ? 0 : Metrics.Space2, 0, value is null ? 0 : Metrics.Space2);
        }
    }

    /// <summary>Colour name of the icon tile ("sand", "sage", "sky", "lavender", "rose", "honey"); null draws Icon plainly.</summary>
    public string? Tile { get => _tile; set { _tile = value; ShowLead(); } }

    /// <summary>Muted text at the right: a value, or a status of one or two words. Never coloured.</summary>
    public string? Value { get => Shown(_value); set => Show(_value, value); }

    public RowTone Tone { get => _tone; set { _tone = value; ShowTone(); } }

    /// <summary>The chevron of a row that opens a page.</summary>
    public bool ShowsChevron { get => _chevron.Visibility == Visibility.Visible; set => _chevron.Visibility = value ? Visibility.Visible : Visibility.Collapsed; }

    /// <summary>The control at the right end: Switch, TickBox, Stepper, TextField, a button, or a panel of two buttons.</summary>
    public UIElement? Trailing
    {
        get => _trailing.Child;
        set
        {
            _trailing.Child = value;
            _trailing.Visibility = value is null ? Visibility.Collapsed : Visibility.Visible;
            ShowClickable();
        }
    }

    /// <summary>The whole row hovers, takes the ring and clicks. For rows that open a page, in-app links and danger rows.</summary>
    public bool IsClickable { get => (bool)GetValue(IsClickableProperty); set => SetValue(IsClickableProperty, value); }

    /// <summary>In a dense block: 36 high instead of the 44 of its style.</summary>
    internal bool IsDense
    {
        set
        {
            if (value == _dense) return;
            _dense = value;
            if (value) SetResourceReference(MinHeightProperty, "row-h-dense"); else ClearValue(MinHeightProperty);
        }
    }

    internal TextBlock TitleElement => _title;
    internal TextBlock SubtitleElement => _subtitle;
    internal TextBlock ValueElement => _value;
    internal Ui.Icon ChevronElement => _chevron;
    /// <summary>Width of icon or tile; 0 without.</summary>
    internal double LeadWidth => _lead.Child is FrameworkElement lead ? lead.Width : 0;

    protected override void OnClick()
    {
        if (!IsClickable) return;
        if (Trailing is TickBox { IsEnabled: true } box) box.Flip();
        base.OnClick();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Trailing is Stepper stepper && e.Key is Key.Left or Key.Right && Keyboard.Modifiers == ModifierKeys.None)
        {
            stepper.Step(e.Key == Key.Left ? -1 : 1);
            e.Handled = true;
            return;
        }
        base.OnKeyDown(e);
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IconProperty) ShowLead();
    }

    private void ShowLead()
    {
        if (Icon is null) _lead.Child = null;
        else if (_tile != null) _lead.Child = new IconTile { Icon = Icon, Color = _tile };
        else
        {
            var icon = new Ui.Icon { Kind = Icon, Width = Metrics.IconSize };
            icon.SetResourceReference(Ui.Icon.ForegroundProperty, "text-muted");
            _lead.Child = icon;
        }
        _lead.Visibility = _lead.Child is null ? Visibility.Collapsed : Visibility.Visible;
        (VisualTreeHelper.GetParent(this) as UIElement)?.InvalidateArrange(); // the block's hairlines begin after the icon
    }

    private void ShowTone()
    {
        _title.SetResourceReference(TextBlock.ForegroundProperty, !IsEnabled ? "text-disabled" : _tone switch { RowTone.Accent => "accent", RowTone.Danger => "danger", _ => "text" });
    }

    private void ShowClickable()
    {
        // One stop for the keyboard: the row toggles its tick box, and steps its stepper.
        if (Trailing is TickBox box)
        {
            box.Focusable = box.IsHitTestVisible = false;
            IsClickable = true;
        }
        Focusable = IsClickable || Trailing is Stepper;
    }

    private static string? Shown(TextBlock text) => text.Visibility == Visibility.Visible ? text.Text : null;

    private static void Show(TextBlock text, string? value)
    {
        text.Text = value ?? "";
        text.Visibility = value is null ? Visibility.Collapsed : Visibility.Visible;
    }
}

/// <summary>A block of running text: paragraphs in "body" style, 8 apart. For About.</summary>
public sealed class ProseBlock : Block
{
    private readonly StackPanel _stack = new() { Margin = new Thickness(Metrics.Space4, Metrics.Space3, Metrics.Space4, Metrics.Space3) };
    private IReadOnlyList<string> _paragraphs = [];

    public ProseBlock() => Rows.Add(_stack);

    public IReadOnlyList<string> Paragraphs
    {
        get => _paragraphs;
        set
        {
            _paragraphs = value;
            _stack.Children.Clear();
            foreach (string paragraph in value)
            {
                var text = new TextBlock { Text = paragraph, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, _stack.Children.Count == 0 ? 0 : Metrics.Space2, 0, 0) };
                text.SetResourceReference(StyleProperty, "body");
                _stack.Children.Add(text);
            }
        }
    }
}
