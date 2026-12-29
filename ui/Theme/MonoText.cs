using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace FramePlayer.Ui;

/// <summary>
/// One line of text for the read-out and the timeline label. Changing Text only redraws the glyphs: no measuring, no
/// layout, as long as the width stays (Roboto's digits are all equally wide). The width is that of the text, or of
/// Reserve when that is wider.
/// </summary>
public sealed class MonoText : FrameworkElement
{
    private readonly DrawingVisual _glyphs = new();
    private string _text = "", _reserve = "";
    private GlyphTypeface? _face;

    static MonoText()
    {
        foreach (var property in new[] { TextElement.FontFamilyProperty, TextElement.FontSizeProperty, TextElement.FontWeightProperty })
            property.OverrideMetadata(typeof(MonoText), new FrameworkPropertyMetadata(property.DefaultMetadata.DefaultValue,
                FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsMeasure, (d, _) => ((MonoText)d).Refresh()));
        TextElement.ForegroundProperty.OverrideMetadata(typeof(MonoText), new FrameworkPropertyMetadata(Brushes.Black,
            FrameworkPropertyMetadataOptions.Inherits, (d, _) => ((MonoText)d).Draw()));
    }

    public MonoText()
    {
        AddVisualChild(_glyphs);
        IsHitTestVisible = false;
    }

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value) return;
            double before = TextWidth;
            _text = value;
            Draw();
            double now = TextWidth;
            if (now != before && Math.Max(now, before) > ReserveWidth) InvalidateMeasure();
        }
    }

    /// <summary>The widest text to expect, with the same letters and any digits; keeps the width fixed.</summary>
    public string Reserve
    {
        get => _reserve;
        set
        {
            if (_reserve == value) return;
            _reserve = value;
            InvalidateMeasure();
        }
    }

    /// <summary>Width of the current text.</summary>
    public double TextWidth => WidthOf(_text);

    internal GlyphTypeface? Face => _face ??= Theme.Face(TextElement.GetFontFamily(this), TextElement.GetFontWeight(this));

    private double FontSize => TextElement.GetFontSize(this);
    private double ReserveWidth => WidthOf(_reserve);
    private double WidthOf(string text) => Face is { } face ? Glyphs.Width(face, FontSize, text) : 0;

    protected override int VisualChildrenCount => 1;
    protected override Visual GetVisualChild(int index) => _glyphs;

    protected override Size MeasureOverride(Size availableSize)
    {
        double line = System.Windows.Documents.Block.GetLineHeight(this);
        return new Size(Math.Max(TextWidth, ReserveWidth), double.IsNaN(line) ? FontSize * 1.3 : line);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        Draw(finalSize.Height);
        return finalSize;
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) => Draw();

    private void Refresh()
    {
        _face = null;
        Draw();
    }

    private void Draw() => Draw(ActualHeight);

    private void Draw(double height)
    {
        using var dc = _glyphs.RenderOpen();
        if (_text.Length == 0 || Face is not { } face) return;
        Glyphs.Draw(dc, face, FontSize, _text, TextElement.GetForeground(this), height, VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }
}
