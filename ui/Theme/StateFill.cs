using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FramePlayer.Ui;

/// <summary>
/// A rounded background that shows the rest, hover or pressed fill, at once. Hover and pressed are those of the
/// surface it sits on (Surface; "bg" where none is marked) unless set; null = nothing drawn. A disabled control shows only its rest fill.
/// </summary>
public sealed class StateFill : Border
{
    public static readonly DependencyProperty RestFillProperty = DependencyProperty.Register(nameof(RestFill), typeof(Brush), typeof(StateFill), new PropertyMetadata(null, Update));
    public static readonly DependencyProperty HoverFillProperty = Surface.HoverFillProperty.AddOwner(typeof(StateFill),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits, Update));
    public static readonly DependencyProperty PressedFillProperty = Surface.PressedFillProperty.AddOwner(typeof(StateFill),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits, Update));
    public static readonly DependencyProperty IsHotProperty = DependencyProperty.Register(nameof(IsHot), typeof(bool), typeof(StateFill), new PropertyMetadata(false, Update));
    public static readonly DependencyProperty IsDownProperty = DependencyProperty.Register(nameof(IsDown), typeof(bool), typeof(StateFill), new PropertyMetadata(false, Update));

    public StateFill() => IsEnabledChanged += (_, e) => Update(this, e);

    public Brush? RestFill { get => (Brush?)GetValue(RestFillProperty); set => SetValue(RestFillProperty, value); }
    public Brush? HoverFill { get => (Brush?)GetValue(HoverFillProperty); set => SetValue(HoverFillProperty, value); }
    public Brush? PressedFill { get => (Brush?)GetValue(PressedFillProperty); set => SetValue(PressedFillProperty, value); }
    public bool IsHot { get => (bool)GetValue(IsHotProperty); set => SetValue(IsHotProperty, value); }
    public bool IsDown { get => (bool)GetValue(IsDownProperty); set => SetValue(IsDownProperty, value); }

    private static void Update(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var fill = (StateFill)d;
        fill.Background = !fill.IsEnabled ? fill.RestFill
            : fill.IsDown ? fill.Of(PressedFillProperty, SurfaceKind.Bg, pressed: true)
            : fill.IsHot ? fill.Of(HoverFillProperty, SurfaceKind.Bg, pressed: false)
            : fill.RestFill;
    }

    /// <summary>The whole rectangle takes the mouse, also at rest, when nothing is drawn: what lights up is what reacts.</summary>
    protected override HitTestResult HitTestCore(PointHitTestParameters hitTestParameters) => new PointHitTestResult(this, hitTestParameters.HitPoint);

    /// <summary>The fill set or inherited; where no surface is marked at all, that of "bg".</summary>
    private Brush? Of(DependencyProperty property, SurfaceKind fallback, bool pressed)
    {
        if (GetValue(property) is Brush brush) return brush;
        if (DependencyPropertyHelper.GetValueSource(this, property).BaseValueSource != BaseValueSource.Default) return null;
        return TryFindResource(pressed ? Surface.PressedToken(fallback) : Surface.HoverToken(fallback)) as Brush;
    }
}
