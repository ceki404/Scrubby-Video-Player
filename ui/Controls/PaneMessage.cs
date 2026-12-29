using System.Windows;
using System.Windows.Controls;

namespace FramePlayer.Ui;

/// <summary>
/// What the pane shows instead of a video. It stands on the black video area, so it keeps the dark theme's colours.
/// Hide the video window while this is visible.
/// </summary>
public sealed class PaneMessage : UserControl
{
    private readonly Icon _icon = new() { Size = 40, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _title = new() { TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _text = new() { TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
    private readonly StackPanel _stack;

    public PaneMessage()
    {
        Focusable = false;
        _icon.SetResourceReference(Icon.ForegroundProperty, "text-muted");
        _title.SetResourceReference(StyleProperty, "title");
        _text.SetResourceReference(StyleProperty, "body");
        _text.SetResourceReference(TextBlock.ForegroundProperty, "text-muted");
        OpenButton = new KitButton { Content = "Open…", HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
        OpenButton.Click += (_, _) => OpenClicked?.Invoke(this, EventArgs.Empty);
        _stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(16) };
        foreach (var part in new UIElement[] { _icon, _title, _text, OpenButton }) _stack.Children.Add(part);
        var root = new Grid { Children = { _stack } };
        Theme.KeepDark(root);
        root.SetResourceReference(Panel.BackgroundProperty, "video");
        root.SetResourceReference(StyleProperty, "surface");
        Content = root;
        ShowNoVideo();
    }

    public event EventHandler? OpenClicked;

    public KitButton OpenButton { get; }
    internal string TitleText => _title.Text;
    internal string BodyText => _text.Text;

    public void ShowNoVideo() => Show("film", "Drop a video here", "or open one from your PC", "button-primary");

    /// <param name="reason">One line with the file name, e.g. "IMG_1.MOV is damaged."</param>
    public void ShowCannotOpen(string reason) => Show("warning", "Can't open this video", reason, "button");

    /// <summary>For an opening that takes over 2 s: only the title.</summary>
    public void ShowOpening(string fileName) => Show(null, $"Opening {fileName}…", null, null);

    /// <summary>Plain black, from the moment opening begins.</summary>
    public void ShowNothing() => Show(null, null, null, null);

    private void Show(string? icon, string? title, string? text, string? button)
    {
        _icon.Kind = icon;
        _icon.Visibility = Shown(icon);
        _title.Text = title ?? "";
        _title.Visibility = Shown(title);
        _text.Text = text ?? "";
        _text.Visibility = Shown(text);
        OpenButton.Visibility = Shown(button);
        if (button != null) OpenButton.SetResourceReference(StyleProperty, button);
    }

    private static Visibility Shown(object? part) => part is null ? Visibility.Collapsed : Visibility.Visible;
}
