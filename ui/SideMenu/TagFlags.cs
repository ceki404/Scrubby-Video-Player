using System.Windows;
using System.Windows.Controls;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>
/// The tag flags left of a video's name (DESIGN.md 2.20): one 12 x 12 flag per tag in the tag's colour, 2 apart, in
/// tag order, then 6 before the name. At most three; more are three flags and "+2". Its tooltip names the tags.
/// A video without tags takes no room.
/// </summary>
public sealed class TagFlags : StackPanel
{
    public const int Most = 3;

    public static readonly DependencyProperty TagsProperty = DependencyProperty.Register(nameof(Tags), typeof(IReadOnlyList<TagDefinition>), typeof(TagFlags),
        new PropertyMetadata(null, (d, _) => ((TagFlags)d).Show()));

    public TagFlags()
    {
        Orientation = Orientation.Horizontal;
        Background = System.Windows.Media.Brushes.Transparent; // the tooltip also between the flags
    }

    public IReadOnlyList<TagDefinition>? Tags { get => (IReadOnlyList<TagDefinition>?)GetValue(TagsProperty); set => SetValue(TagsProperty, value); }

    /// <summary>The name of a tag colour as the theme knows it: "mint" for accent-mint.</summary>
    public static string ColorName(TagColour colour) => colour.ToString().ToLowerInvariant();

    /// <summary>For the tests: the colours of the flags drawn, and the text after them ("+2" or "").</summary>
    internal IReadOnlyList<string> ShownColors => [.. Children.OfType<TagFlag>().Select(f => f.Color)];
    internal string MoreText => Children.OfType<TextBlock>().FirstOrDefault()?.Text ?? "";

    private void Show()
    {
        Children.Clear();
        var tags = Tags ?? [];
        Margin = new Thickness(0, 0, tags.Count == 0 ? 0 : 6, 0);
        if (tags.Count == 0) return;
        foreach (var tag in tags.Take(Most))
            Children.Add(new TagFlag { Color = ColorName(tag.Colour), Margin = new Thickness(Children.Count == 0 ? 0 : 2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        if (tags.Count > Most)
        {
            var more = new TextBlock { Text = $"+{tags.Count - Most}", Margin = new Thickness(2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            more.SetResourceReference(StyleProperty, "caption");
            more.SetResourceReference(TextBlock.ForegroundProperty, "text-muted");
            Children.Add(more);
        }
        Tip.SetText(this, string.Join(", ", tags.Select(t => t.Name))); // never taken away again: without flags there is nothing to point at
    }
}
