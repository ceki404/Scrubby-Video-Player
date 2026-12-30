using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace FramePlayer.Ui;

/// <summary>
/// One line of text that is shortened in the middle, keeping the last 8 characters, or at the end or the start. The
/// full text is its tooltip while shortened.
/// </summary>
public sealed class EllipsisText : FrameworkElement
{
    private const int Kept = 8;
    private const string Dots = "…";

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(EllipsisText),
        new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty AtEndProperty = DependencyProperty.Register(nameof(AtEnd), typeof(bool), typeof(EllipsisText),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty AtStartProperty = DependencyProperty.Register(nameof(AtStart), typeof(bool), typeof(EllipsisText),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty HasTipProperty = DependencyProperty.Register(nameof(HasTip), typeof(bool), typeof(EllipsisText),
        new PropertyMetadata(true, (d, _) => ((EllipsisText)d).UpdateTip()));

    private string _shown = "";
    private GlyphTypeface? _face;
    private FormattedText? _line; // only for text that Glyphs cannot draw
    private double _width, _fitted; // of the text as shown; and the room it was last fitted to

    static EllipsisText()
    {
        const FrameworkPropertyMetadataOptions layout = FrameworkPropertyMetadataOptions.Inherits
            | FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender;
        foreach (var property in new[] { TextElement.FontFamilyProperty, TextElement.FontSizeProperty, TextElement.FontWeightProperty })
            property.OverrideMetadata(typeof(EllipsisText), new FrameworkPropertyMetadata(property.DefaultMetadata.DefaultValue, layout));
        TextElement.ForegroundProperty.OverrideMetadata(typeof(EllipsisText), new FrameworkPropertyMetadata(Brushes.Black,
            FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));
    }

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    /// <summary>Shorten at the end instead of in the middle.</summary>
    public bool AtEnd { get => (bool)GetValue(AtEndProperty); set => SetValue(AtEndProperty, value); }
    /// <summary>Shorten at the start: for a folder, whose last part says most.</summary>
    public bool AtStart { get => (bool)GetValue(AtStartProperty); set => SetValue(AtStartProperty, value); }
    /// <summary>False when something else already shows a tooltip here.</summary>
    public bool HasTip { get => (bool)GetValue(HasTipProperty); set => SetValue(HasTipProperty, value); }

    /// <summary>The text as drawn now.</summary>
    public string Shown => _shown;
    public bool IsShortened => _shown != Text;

    protected override Size MeasureOverride(Size availableSize)
    {
        Fit(availableSize.Width);
        double line = System.Windows.Documents.Block.GetLineHeight(this);
        return new Size(Math.Min(_width, availableSize.Width), double.IsNaN(line) ? TextElement.GetFontSize(this) * 1.3 : line);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        // Measured with less or more room than it finally got.
        if (_width > finalSize.Width + 0.5 || (IsShortened && finalSize.Width > _fitted + 0.5)) Fit(finalSize.Width + 0.01);
        return finalSize;
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize)); // so the mouse finds the gaps between letters
        var brush = TextElement.GetForeground(this);
        if (_line is null)
        {
            if (_face != null) Glyphs.Draw(dc, _face, TextElement.GetFontSize(this), _shown, brush, ActualHeight, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            return;
        }
        _line.SetForegroundBrush(brush);
        dc.DrawText(_line, new Point(0, (ActualHeight - _line.Height) / 2));
    }

    private void Fit(double width)
    {
        string text = Text ?? "";
        _fitted = width;
        _face = Theme.Face(TextElement.GetFontFamily(this), TextElement.GetFontWeight(this));
        bool plain = Glyphs.CanDraw(_face, text + Dots);
        Try(text);
        if (_width > width)
        {
            string tail = AtEnd || AtStart || text.Length <= Kept ? "" : text[Cut(text, text.Length - Kept)..];
            int low = 0, high = Math.Max(text.Length - tail.Length - 1, 0); // how many characters stay in front, or at the end with AtStart
            while (low < high)
            {
                int mid = (low + high + 1) / 2;
                Try(Shorten(mid));
                if (_width <= width) low = mid; else high = mid - 1;
            }
            Try(Shorten(low));

            string Shorten(int kept) => AtStart ? Dots + text[CutAfter(text, text.Length - kept)..] : text[..Cut(text, kept)] + Dots + tail;
        }
        UpdateTip();

        void Try(string shown)
        {
            _shown = shown;
            _line = plain ? null : Line(shown);
            _width = _line?.WidthIncludingTrailingWhitespace ?? Glyphs.Width(_face!, TextElement.GetFontSize(this), shown);
        }
    }

    /// <summary>Never between the two halves of an emoji.</summary>
    private static int Cut(string text, int at) => at > 0 && at < text.Length && char.IsLowSurrogate(text[at]) ? at - 1 : at;

    private static int CutAfter(string text, int at) => at > 0 && at < text.Length && char.IsLowSurrogate(text[at]) ? at + 1 : at;

    private void UpdateTip()
    {
        string? tip = HasTip && IsShortened ? Text : null;
        if (Tip.GetText(this) != tip) Tip.SetText(this, tip);
    }

    private FormattedText Line(string text) => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
        new Typeface(TextElement.GetFontFamily(this), FontStyles.Normal, TextElement.GetFontWeight(this), FontStretches.Normal),
        TextElement.GetFontSize(this), Brushes.Black, null, TextFormattingMode.Ideal, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    protected override System.Windows.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(EllipsisText owner) : System.Windows.Automation.Peers.FrameworkElementAutomationPeer(owner)
    {
        protected override string GetNameCore() => AutomationProperties.GetName(Owner) is { Length: > 0 } name ? name : ((EllipsisText)Owner).Text;
        protected override string GetClassNameCore() => nameof(EllipsisText);
        protected override System.Windows.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() =>
            System.Windows.Automation.Peers.AutomationControlType.Text;
    }
}
