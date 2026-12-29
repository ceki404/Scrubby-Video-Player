using System.Windows;
using System.Windows.Media;

namespace FramePlayer.Ui;

/// <summary>What a control sits on. It decides the fills under the pointer and while pressed (DESIGN.md 2.1).</summary>
public enum SurfaceKind { Bg, Block, Popup }

/// <summary>
/// Marks an element as a surface: everything inside it gets that surface's hover and pressed fills, until an element
/// further in says otherwise. Unmarked means "bg"; Block marks its panel, PopupFrame is "popup".
/// </summary>
public static class Surface
{
    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached("On", typeof(SurfaceKind?), typeof(Surface),
        new PropertyMetadata(null, (d, e) => { if (e.NewValue is SurfaceKind kind) Set((FrameworkElement)d, kind); }));
    /// <summary>The fill under the pointer on the surface around an element. Inherited; set through On.</summary>
    public static readonly DependencyProperty HoverFillProperty = DependencyProperty.RegisterAttached("HoverFill", typeof(Brush), typeof(Surface),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));
    public static readonly DependencyProperty PressedFillProperty = DependencyProperty.RegisterAttached("PressedFill", typeof(Brush), typeof(Surface),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));

    public static SurfaceKind? GetOn(DependencyObject d) => (SurfaceKind?)d.GetValue(OnProperty);
    public static void SetOn(DependencyObject d, SurfaceKind? value) => d.SetValue(OnProperty, value);
    public static Brush? GetHoverFill(DependencyObject d) => (Brush?)d.GetValue(HoverFillProperty);
    public static Brush? GetPressedFill(DependencyObject d) => (Brush?)d.GetValue(PressedFillProperty);

    /// <summary>The token of the hover fill on a surface.</summary>
    public static string HoverToken(SurfaceKind kind) => kind switch { SurfaceKind.Bg => "block", SurfaceKind.Block => "block-hover", _ => "popup-hover" };
    public static string PressedToken(SurfaceKind kind) => kind switch { SurfaceKind.Bg => "block-hover", SurfaceKind.Block => "block-pressed", _ => "popup-pressed" };

    private static void Set(FrameworkElement element, SurfaceKind kind)
    {
        element.SetResourceReference(HoverFillProperty, HoverToken(kind));
        element.SetResourceReference(PressedFillProperty, PressedToken(kind));
    }
}
