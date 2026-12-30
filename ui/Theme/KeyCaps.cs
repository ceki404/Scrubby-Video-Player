using System.Windows;
using System.Windows.Controls;

namespace FramePlayer.Ui;

/// <summary>
/// Keys drawn as caps next to each other, 4 apart: [Ctrl] [O] (DESIGN.md 2.21). A cap is 22 high and at least as
/// wide, with a 1 px "border" edge and its name in "caption".
/// </summary>
public sealed class KeyCaps : StackPanel
{
    public static readonly DependencyProperty CapsProperty = DependencyProperty.Register(nameof(Caps), typeof(IReadOnlyList<string>), typeof(KeyCaps),
        new PropertyMetadata(null, (d, e) => ((KeyCaps)d).Build((IReadOnlyList<string>?)e.OldValue ?? [], (IReadOnlyList<string>?)e.NewValue ?? [])));

    public KeyCaps() => Orientation = Orientation.Horizontal;

    public IReadOnlyList<string> Caps { get => (IReadOnlyList<string>?)GetValue(CapsProperty) ?? []; set => SetValue(CapsProperty, value); }

    private void Build(IReadOnlyList<string> old, IReadOnlyList<string> value)
    {
        if (old.SequenceEqual(value)) return;
        Children.Clear();
        foreach (string cap in value)
        {
            var text = new TextBlock { Text = cap, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            text.SetResourceReference(StyleProperty, "caption");
            text.SetResourceReference(TextBlock.ForegroundProperty, "text");
            var box = new Border
            {
                Padding = new Thickness(6, 0, 6, 0), CornerRadius = Metrics.RadiusSm, // 6 + 1 border = 7
                BorderThickness = new Thickness(1), Child = text, Margin = new Thickness(Children.Count == 0 ? 0 : 4, 0, 0, 0),
            };
            box.SetResourceReference(HeightProperty, "key-cap-h");
            box.SetResourceReference(MinWidthProperty, "key-cap-h");
            box.SetResourceReference(Border.BorderBrushProperty, "border");
            Children.Add(box);
        }
    }
}
