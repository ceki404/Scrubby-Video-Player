using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace FramePlayer.Ui;

/// <summary>Line 1.5 with round ends; filled with the same line around it; filled only.</summary>
internal enum IconMode { Stroke, FillAndStroke, Fill }

/// <summary>One of the drawings of Icons.xaml, in the text colour of its surroundings.</summary>
public sealed class Icon : FrameworkElement
{
    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(nameof(Kind), typeof(string), typeof(Icon),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty FilledProperty = DependencyProperty.Register(nameof(Filled), typeof(bool), typeof(Icon),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(nameof(Size), typeof(double), typeof(Icon),
        new FrameworkPropertyMetadata(Metrics.IconSize, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ForegroundProperty = TextElement.ForegroundProperty.AddOwner(typeof(Icon),
        new FrameworkPropertyMetadata(Brushes.Black, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Name as in Icons.xaml without "icon.", e.g. "play"; null draws nothing.</summary>
    public string? Kind { get => (string?)GetValue(KindProperty); set => SetValue(KindProperty, value); }
    /// <summary>Filled as well as outlined: the heart of a liked video.</summary>
    public bool Filled { get => (bool)GetValue(FilledProperty); set => SetValue(FilledProperty, value); }
    public double Size { get => (double)GetValue(SizeProperty); set => SetValue(SizeProperty, value); }
    public Brush Foreground { get => (Brush)GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    /// <summary>How DESIGN.md section 8 draws an icon.</summary>
    internal static IconMode ModeOf(string kind) => kind switch
    {
        "play" or "previous" or "next" or "stop" => IconMode.FillAndStroke,
        "pause" or "flag" or "marker" => IconMode.Fill,
        _ when kind.StartsWith("tile-", StringComparison.Ordinal) => IconMode.Fill,
        _ => IconMode.Stroke,
    };

    protected override Size MeasureOverride(Size availableSize) => new(Size, Size);

    protected override void OnRender(DrawingContext dc)
    {
        if (string.IsNullOrEmpty(Kind)) return;
        double grid = Kind == "marker" ? 8 : 20;
        var mode = ModeOf(Kind);
        Pen? pen = null;
        if (mode != IconMode.Fill)
            pen = new Pen(Foreground, 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        dc.PushTransform(new ScaleTransform(Size / grid, Size / grid));
        dc.DrawGeometry(Filled || mode != IconMode.Stroke ? Foreground : null, pen, Theme.Icon(Kind));
        dc.Pop();
    }
}
