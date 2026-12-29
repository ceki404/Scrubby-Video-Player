using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>
/// Running time or time left beside the timeline (DESIGN.md 4.3), in "code" style and text-muted. Every digit gets the
/// width of the widest one, so nothing shifts. A new time only redraws the text: no measuring, no layout.
/// </summary>
public sealed class ClockText : FrameworkElement
{
    /// <summary>The real minus sign in front of the time left.</summary>
    public const char Minus = '\u2212';
    private const double LineHeight = 18;

    private readonly bool _countsDown;
    private readonly DrawingVisual _glyphs = new();
    private int _seconds = -1, _total;
    private double _width;

    static ClockText() => TextElement.ForegroundProperty.OverrideMetadata(typeof(ClockText),
        new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits, (d, _) => ((ClockText)d).Draw()));

    /// <param name="countsDown">Time left: with a minus sign, and set against the timeline on its left.</param>
    public ClockText(bool countsDown)
    {
        _countsDown = countsDown;
        AddVisualChild(_glyphs);
        IsHitTestVisible = false;
        SetResourceReference(StyleProperty, "code");
        SetResourceReference(TextElement.ForegroundProperty, "text-muted");
    }

    /// <summary>The whole second of the video's last frame. Fixes the width.</summary>
    public int Total
    {
        get => _total;
        set
        {
            _total = value;
            _seconds = -1;
            InvalidateMeasure();
        }
    }

    /// <summary>The whole second of the frame on screen.</summary>
    public int Second
    {
        set
        {
            if (value == _seconds) return;
            _seconds = value;
            Text = Format(_countsDown ? _total - value : value);
            Draw();
        }
    }

    internal string Text { get; private set; } = "";
    /// <summary>For the tests: where the text stands inside the control, and how often the text was drawn anew.</summary>
    internal Rect Ink => VisualTreeHelper.GetContentBounds(_glyphs);
    internal int Drawings { get; private set; }

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _glyphs;

    protected override Size MeasureOverride(Size availableSize) => new(Math.Ceiling(WidthOf(Format(_total))), LineHeight);

    protected override Size ArrangeOverride(Size finalSize)
    {
        _width = finalSize.Width;
        Draw();
        return finalSize;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) => Draw();

    private string Format(int seconds) => (_countsDown ? Minus.ToString() : "") + VideoFiles.FormatDuration(TimeSpan.FromSeconds(seconds));

    private double FontSize => TextElement.GetFontSize(this);
    private GlyphTypeface? Face => Theme.Face(TextElement.GetFontFamily(this), TextElement.GetFontWeight(this));

    private static double Cell(GlyphTypeface face, double size, char c) =>
        char.IsDigit(c) ? "0123456789".Max(d => Glyphs.Width(face, size, [d])) : Glyphs.Width(face, size, [c]);

    private double WidthOf(string text) => Face is { } face ? text.Sum(c => Cell(face, FontSize, c)) : 0;

    private void Draw()
    {
        Drawings++;
        using var dc = _glyphs.RenderOpen();
        if (Face is not { } face) return;
        double x = _countsDown ? 0 : _width - WidthOf(Text), size = FontSize;
        foreach (char c in Text)
        {
            double cell = Cell(face, size, c);
            dc.PushTransform(new TranslateTransform(x + (cell - Glyphs.Width(face, size, [c])) / 2, 0));
            Glyphs.Draw(dc, face, size, c.ToString(), TextElement.GetForeground(this), LineHeight, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.Pop();
            x += cell;
        }
    }
}
