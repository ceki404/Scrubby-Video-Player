using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace FramePlayer.Ui;

/// <summary>The design system's icon tile: a rounded 28 x 28 square in a tile colour with an icon in "on-tile".</summary>
public sealed class IconTile : Border
{
    private readonly Icon _icon = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private string _color = "";

    public IconTile()
    {
        Width = Height = Metrics.TileSize;
        CornerRadius = Metrics.RadiusSm;
        _icon.SetResourceReference(Ui.Icon.ForegroundProperty, "on-tile");
        Child = _icon;
        Color = "sand";
    }

    /// <summary>Name of an icon of Icons.xaml.</summary>
    public string? Icon { get => _icon.Kind; set => _icon.Kind = value; }

    /// <summary>One of Theme.TileNames: "sand", "sage", "sky", "lavender", "rose", "honey".</summary>
    public string Color
    {
        get => _color;
        set
        {
            _color = value;
            SetResourceReference(BackgroundProperty, "tile-" + value);
        }
    }
}

/// <summary>A tag's flag (DESIGN.md 2.20): the icon "flag" at 12 x 12 in the tag's colour, which is an accent of the current theme.</summary>
public sealed class TagFlag : FrameworkElement
{
    private static readonly DependencyProperty FillProperty = DependencyProperty.Register("Fill", typeof(Brush), typeof(TagFlag),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private string _color = "";
    private double _size = 12;

    public TagFlag() => Color = Theme.DefaultAccent;

    /// <summary>One of Theme.TagColors, e.g. "mint".</summary>
    public string Color
    {
        get => _color;
        set
        {
            _color = value;
            SetResourceReference(FillProperty, "accent-" + value);
        }
    }

    /// <summary>Width and height.</summary>
    public double Size { get => _size; set { _size = value; InvalidateMeasure(); InvalidateVisual(); } }

    internal Brush? Fill => (Brush?)GetValue(FillProperty);

    protected override Size MeasureOverride(Size availableSize) => new(_size, _size);

    protected override void OnRender(DrawingContext dc)
    {
        dc.PushTransform(new ScaleTransform(_size / 20, _size / 20));
        dc.DrawGeometry(Fill, null, Theme.Icon("flag"));
        dc.Pop();
    }
}

/// <summary>The round reset button (DESIGN.md 2.7): 28 across, its icon at 16 in "accent". Label is its tooltip: "Reset to A".</summary>
public sealed class RoundButton : IconButton
{
    public RoundButton() => Icon = "reset";
}

/// <summary>
/// The tick box (DESIGN.md 2.13), 20 x 20. It sits at the right end of a Row as its Trailing, and the whole row
/// toggles it and carries the ring. On its own, a click, Space or Enter flips it; Content is then its label.
/// </summary>
public sealed class TickBox : KitButton
{
    public static readonly DependencyProperty IsCheckedProperty = DependencyProperty.Register(nameof(IsChecked), typeof(bool), typeof(TickBox),
        new PropertyMetadata(false, (d, e) => UIElementAutomationPeer.FromElement((TickBox)d)?
            .RaisePropertyChangedEvent(TogglePatternIdentifiers.ToggleStateProperty, State((bool)e.OldValue), State((bool)e.NewValue))));

    /// <summary>The user flipped it; IsChecked has its new value. Not raised when IsChecked is set by code.</summary>
    public event EventHandler? Toggled;

    public bool IsChecked { get => (bool)GetValue(IsCheckedProperty); set => SetValue(IsCheckedProperty, value); }

    /// <summary>What a click does.</summary>
    internal void Flip()
    {
        IsChecked = !IsChecked;
        Toggled?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnClick()
    {
        Flip();
        base.OnClick();
    }

    private static ToggleState State(bool on) => on ? ToggleState.On : ToggleState.Off;

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(TickBox owner) : ButtonAutomationPeer(owner), IToggleProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.CheckBox;
        protected override string GetNameCore() => base.GetNameCore() is { Length: > 0 } name ? name : ((TickBox)Owner).Content as string ?? "";
        public ToggleState ToggleState => State(((TickBox)Owner).IsChecked);
        public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.Toggle ? this : base.GetPattern(pattern);

        public void Toggle()
        {
            if (!IsEnabled()) throw new ElementNotEnabledException();
            ((TickBox)Owner).OnClick();
        }
    }
}

public enum LinkKind
{
    /// <summary>Words inside a sentence that lead somewhere in the app: the size of the text around them, no icon.</summary>
    InApp,
    /// <summary>Leaves the app (browser, File Explorer): "note" size, a small arrow up and to the right after the text.</summary>
    External,
}

/// <summary>
/// A link in "accent", underlined under the pointer (DESIGN.md 2.14). The two kinds look different on purpose, so it
/// is clear which ones leave the app. An External link opens Url (http or https only) in the browser; both raise
/// Click. A link that is a whole row of a block is a Row with Tone = Accent instead. A link never looks like a button.
/// </summary>
public sealed class Link : KitButton
{
    private readonly TextBlock _text = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly Ui.Icon _arrow = new() { Kind = "external", Size = 16, Margin = new Thickness(Metrics.Space1, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private LinkKind _kind;

    public Link()
    {
        _text.SetResourceReference(TextBlock.ForegroundProperty, "accent");
        _arrow.SetResourceReference(Ui.Icon.ForegroundProperty, "accent");
        Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { _text, _arrow } };
        Kind = LinkKind.InApp;
    }

    /// <summary>What opens a web address. The tests replace it.</summary>
    public static Action<string> OpenUrl { get; set; } = url => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();

    public string Text
    {
        get => _text.Text;
        set
        {
            _text.Text = value;
            AutomationProperties.SetName(this, value);
        }
    }

    public LinkKind Kind
    {
        get => _kind;
        set
        {
            _kind = value;
            bool external = value == LinkKind.External;
            if (external) _text.SetResourceReference(StyleProperty, "note"); else _text.ClearValue(StyleProperty);
            _arrow.Visibility = external ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetHelpText(this, external ? "Opens outside Scrubby" : "");
        }
    }

    /// <summary>The web address of an External link.</summary>
    public string? Url { get; set; }

    internal TextBlock TextElement => _text;
    internal Ui.Icon ArrowElement => _arrow;

    protected override void OnClick()
    {
        base.OnClick();
        if (_kind == LinkKind.External && Uri.TryCreate(Url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https") OpenUrl(uri.AbsoluteUri);
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        _text.TextDecorations = TextDecorations.Underline;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _text.TextDecorations = null;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(Link owner) : ButtonAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Hyperlink;
    }
}

/// <summary>
/// The sixteen accents as swatches (DESIGN.md 6.5), eight to a line, the chosen one ticked and outlined. The grid is
/// one stop for the Tab key; arrow keys move to the next swatch and choose it at once, as does a click. It only
/// reports the choice: the owner calls Theme.Apply and stores it. Put it into a Block as a row.
/// </summary>
public sealed class AccentPicker : Panel
{
    private const int PerLine = 8;

    private string _selected = Theme.DefaultAccent;

    public AccentPicker()
    {
        Margin = new Thickness(Metrics.Space4, Metrics.Space3, Metrics.Space4, Metrics.Space4);
        foreach (string name in Theme.AccentNames)
        {
            var swatch = new Swatch(name);
            swatch.Click += (_, _) => Choose(name);
            Children.Add(swatch);
        }
        ShowSelected();
        IsEnabledChanged += (_, _) => Opacity = IsEnabled ? 1 : 0.45;
    }

    /// <summary>The user chose another accent; Selected has its name.</summary>
    public event EventHandler? SelectionChanged;

    /// <summary>One of Theme.AccentNames.</summary>
    public string Selected
    {
        get => _selected;
        set
        {
            _selected = Theme.AccentNames.Contains(value) ? value : Theme.DefaultAccent;
            ShowSelected();
        }
    }

    internal IEnumerable<Swatch> Swatches => Children.OfType<Swatch>();

    private void Choose(string name)
    {
        if (name == _selected) return;
        Selected = name;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ShowSelected()
    {
        foreach (var swatch in Swatches) swatch.IsSelected = swatch.Accent == _selected;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is not Swatch swatch || Keyboard.Modifiers != ModifierKeys.None) return;
        int index = Children.IndexOf(swatch);
        int target = e.Key switch
        {
            Key.Left => index - 1,
            Key.Right => index + 1,
            Key.Up => index - PerLine,
            Key.Down => index + PerLine,
            Key.Home => 0,
            Key.End => Children.Count - 1,
            _ => -1,
        };
        if (e.Key is not (Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End)) return;
        e.Handled = true;
        if (target < 0 || target >= Children.Count) return;
        var next = (Swatch)Children[target];
        Choose(next.Accent);
        next.Focus();
    }

    /// <summary>Eight equal columns with 12 between them: 40.5 in a block of 440.</summary>
    private static double Side(double width) => double.IsInfinity(width) ? 40.5 : Math.Max((width - (PerLine - 1) * Metrics.Space3) / PerLine, 16);

    protected override Size MeasureOverride(Size available)
    {
        double side = Side(available.Width);
        foreach (UIElement child in InternalChildren) child.Measure(new Size(side, side));
        int lines = (InternalChildren.Count + PerLine - 1) / PerLine;
        return new Size(PerLine * side + (PerLine - 1) * Metrics.Space3, lines * side + (lines - 1) * Metrics.Space3);
    }

    protected override Size ArrangeOverride(Size size)
    {
        double side = Side(size.Width);
        for (int i = 0; i < InternalChildren.Count; i++)
            InternalChildren[i].Arrange(new Rect(i % PerLine * (side + Metrics.Space3), i / PerLine * (side + Metrics.Space3), side, side));
        return size;
    }

    /// <summary>
    /// One accent: a square with radius 8 in that accent's colour of the current theme. The chosen one carries the
    /// "check" icon in "on-accent" and a 2 px outline in "text", 2 away, which is also its focus ring.
    /// </summary>
    internal sealed class Swatch : KitButton
    {
        private static readonly DependencyProperty FillProperty = Paint("Fill"), RingProperty = Paint("Ring"), TickProperty = Paint("Tick");
        private bool _selected;

        public Swatch(string accent)
        {
            Accent = accent;
            Template = null; // drawn by hand
            FocusVisualStyle = null;
            IsTabStop = false;
            SetResourceReference(FillProperty, "accent-" + accent);
            SetResourceReference(RingProperty, "text");
            SetResourceReference(TickProperty, "on-accent");
            Tip.SetText(this, Theme.AccentLabel(accent));
            AutomationProperties.SetName(this, Theme.AccentLabel(accent));
        }

        public string Accent { get; }

        public bool IsSelected
        {
            get => _selected;
            set
            {
                if (_selected == value) return;
                _selected = value;
                IsTabStop = value;
                UIElementAutomationPeer.FromElement(this)?.RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, !value, value);
                InvalidateVisual();
            }
        }

        internal Brush? Fill => (Brush?)GetValue(FillProperty);

        protected override void OnRender(DrawingContext dc)
        {
            var box = new Rect(RenderSize);
            double radius = Metrics.RadiusMd.TopLeft;
            dc.DrawRoundedRectangle(Fill, null, box, radius, radius);
            if (!_selected) return;
            box.Inflate(3, 3); // 2 away, and half the line
            dc.DrawRoundedRectangle(null, new Pen((Brush?)GetValue(RingProperty), 2), box, radius + 3, radius + 3);
            dc.PushTransform(new TranslateTransform((RenderSize.Width - Metrics.IconSize) / 2, (RenderSize.Height - Metrics.IconSize) / 2));
            dc.DrawGeometry(null, new Pen((Brush?)GetValue(TickProperty), 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round },
                Theme.Icon("check"));
            dc.Pop();
        }

        private static DependencyProperty Paint(string name) =>
            DependencyProperty.Register(name, typeof(Brush), typeof(Swatch), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        private sealed class Peer(Swatch owner) : ButtonAutomationPeer(owner), ISelectionItemProvider
        {
            private Swatch Swatch => (Swatch)Owner;
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.RadioButton;
            public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.SelectionItem ? this : base.GetPattern(pattern);
            public bool IsSelected => Swatch.IsSelected;
            public IRawElementProviderSimple? SelectionContainer => null;
            public void Select() => Swatch.OnClick();
            public void AddToSelection() => Select();
            public void RemoveFromSelection() { }
        }
    }
}
