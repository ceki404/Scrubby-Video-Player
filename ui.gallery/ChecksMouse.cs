using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FramePlayer.Core;

namespace FramePlayer.Ui.Gallery;

/// <summary>What a real click does: it reaches the choice in an open list, and a button takes it over the whole rectangle that lights up.</summary>
internal static partial class Checks
{
    private static async Task MouseChecks()
    {
        await Part("Mouse: choices of open lists", ListClicks);
        await Part("Mouse: buttons react over their whole rectangle", WholeRectangles);
    }

    private static async Task ListClicks()
    {
        var drop = Pages.Formats();
        var window = await Drive.HostActive(new Block { Rows = { drop }, Margin = new Thickness(24), VerticalAlignment = VerticalAlignment.Top }, 488, 400);
        int changed = 0;
        bool leaked = false;
        drop.SelectionChanged += (_, _) => changed++;
        // A press the row acts on makes it take the mouse, and the option never sees the release. A button marks the
        // press as handled before anyone else hears of it; what shows is that it is not focusable while it acts on it.
        drop.FocusableChanged += (_, _) => leaked = true;
        drop.IsOpen = true;
        Drive.Pump();
        var option = drop.ListRows.ElementAt(2);
        Drive.MouseButton(option, down: true);
        Same("a press on an option stays in the list", (leaked, drop.IsMouseCaptured, drop.IsOpen), (false, false, true));
        Drive.MouseButton(option, down: false);
        Same("the release chooses it and closes the list", (drop.IsOpen, drop.SelectedIndex, changed), (false, 2, 1));
        Drive.MouseButton(drop, down: true);
        Check("a press on the row itself still arrives", leaked);
        drop.ReleaseMouseCapture();
        window.Close();

        var demo = OpenSettings("clicks");
        var view = SectionOf<AppearanceSection>(demo, SettingsSection.Appearance);
        var button = view.TagRows[0].ColourButton;
        bool pressed = false;
        button.FocusableChanged += (_, _) => pressed = true;
        button.IsOpen = true;
        Drive.Pump();
        var chip = button.Chips.First(c => c.CanChoose && !c.IsOwn);
        Drive.MouseButton(chip, down: true);
        Same("a press on a tag colour stays in its list", (pressed, button.IsMouseCaptured, button.IsOpen), (false, false, true));
        Drive.MouseButton(chip, down: false);
        Same("the release chooses the colour", (button.IsOpen, demo.Settings.Current.Tags[0]!.Colour), (false, chip.Colour));
        Drive.MouseButton(button, down: true);
        Check("a press on the colour button itself still arrives", pressed);
        CloseSettings(demo);
    }

    private static async Task WholeRectangles()
    {
        var bar = Shots.Bar(b => b.Parts = AllParts);
        var window = await Drive.HostActive(bar, 1280, Metrics.ControlsBarHeight);
        Reacts("controls bar", window);
        Theme.KeepDark(bar);
        Drive.Pump();
        Reacts("controls bar in fullscreen", window);
        window.Close();

        window = Drive.Host(new StackPanel
        {
            Children =
            {
                new TopBar(), new RoundButton { Label = "Reset", HorizontalAlignment = HorizontalAlignment.Left }, new Stepper { HorizontalAlignment = HorizontalAlignment.Left },
                new KitButton { Content = "Open…", HorizontalAlignment = HorizontalAlignment.Left },
                new KitButton { Content = "Undo", Style = Theme.Style("button-small-quiet"), HorizontalAlignment = HorizontalAlignment.Left },
            },
        }, 900, 400);
        Reacts("top bar and buttons", window);
        window.Close();

        var demo = OpenSettings("rectangles");
        foreach (var section in Enum.GetValues<SettingsSection>())
        {
            SectionOf<SectionView>(demo, section);
            Reacts($"settings, {section}", demo.Window);
        }
        CloseSettings(demo);
    }

    /// <summary>
    /// Every button on screen that lights up under the pointer takes the mouse near its four corners and beside its icon.
    /// The first and last row of a block are cut to the block's round corners, and so is what lights up: there the
    /// point is the first one inside the corner, on the way to the middle.
    /// </summary>
    private static void Reacts(string where, Window window)
    {
        var root = (FrameworkElement)window.Content;
        int looked = 0;
        foreach (var button in Drive.Find<KitButton>(root).Where(b => b.IsVisible && b.IsEnabled && Drive.Find<StateFill>(b).Any()).ToList())
        {
            var (w, h) = (button.ActualWidth, button.ActualHeight);
            var box = button.TransformToAncestor(root).TransformBounds(new Rect(0, 0, w, h));
            if (!new Rect(root.RenderSize).Contains(box)) continue; // scrolled out
            looked++;
            var block = Surrounding<BlockRows>(button);
            foreach (var probe in new Point[] { new(2, 2), new(w - 2, 2), new(2, h - 2), new(w - 2, h - 2), new(w / 2, 2), new(2, h / 2) })
            {
                var point = probe;
                for (int i = 0; i < 3 && block?.Clip is { } shape && !shape.FillContains(button.TranslatePoint(point, block)); i++)
                    point += new Vector(Math.Sign(w / 2 - point.X), Math.Sign(h / 2 - point.Y));
                var at = button.TranslatePoint(point, root);
                bool inside = false;
                for (var hit = root.InputHitTest(at) as DependencyObject; hit != null && !inside; hit = System.Windows.Media.VisualTreeHelper.GetParent(hit)) inside = hit == button;
                if (inside) continue;
                // Partly under the edge of a scrolling column.
                if (Drive.Find<ThinScrollViewer>(root).Any(s => s.IsAncestorOf(button) && !new Rect(s.RenderSize).Contains(button.TranslatePoint(point, s)))) continue;
                Check($"{where}: {button.GetType().Name} \"{(button as IconButton)?.Label ?? button.Content}\" reacts at {point}", false);
            }
        }
        Check($"{where}: buttons were looked at", looked > 0);
    }

    private static T? Surrounding<T>(DependencyObject element) where T : DependencyObject
    {
        var at = System.Windows.Media.VisualTreeHelper.GetParent(element);
        while (at is not null and not T) at = System.Windows.Media.VisualTreeHelper.GetParent(at);
        return at as T;
    }
}
