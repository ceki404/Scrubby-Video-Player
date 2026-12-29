using System.Windows;
using System.Windows.Controls;

namespace FramePlayer.Ui;

/// <summary>The "popup" fill and shadow-popup shared by tooltips, menus, the error bubble and the notice window.</summary>
public sealed class PopupFrame : ContentControl
{
    public static readonly DependencyProperty CornerRadiusProperty =
        DependencyProperty.Register(nameof(CornerRadius), typeof(CornerRadius), typeof(PopupFrame), new PropertyMetadata(Metrics.RadiusLg));

    static PopupFrame()
    {
        FocusableProperty.OverrideMetadata(typeof(PopupFrame), new FrameworkPropertyMetadata(false));
        IsTabStopProperty.OverrideMetadata(typeof(PopupFrame), new FrameworkPropertyMetadata(false));
    }

    public CornerRadius CornerRadius { get => (CornerRadius)GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
}
