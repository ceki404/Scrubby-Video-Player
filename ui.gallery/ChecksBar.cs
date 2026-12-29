using System.Diagnostics;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FramePlayer.Core;

namespace FramePlayer.Ui.Gallery;

/// <summary>The checks of the controls bar (DESIGN.md section 4), of its preview (6.6) and of the notices (3.14).</summary>
internal static partial class Checks
{
    private static readonly BarParts AllParts = new(true, true, true, true);
    private static readonly bool[] Both = [true, false];
    private static readonly BarParts[] EverySetup = [.. from a in Both from b in Both from c in Both from d in Both select new BarParts(a, b, c, d)];
    private const double BarHeight = Metrics.ControlsBarHeight;

    private static async Task BarChecks()
    {
        await Part("Bar: layout rule", () => Do(BarLayoutRule));
        await Part("Bar: scaling", () => Do(BarScaling));
        await Part("Bar: buttons", BarButtons);
        await Part("Bar: timeline", TimelineRules);
        await Part("Bar: clocks", () => Do(Clock));
        await Part("Bar: loop range", () => Do(LoopRules));
        await Part("Bar: volume", () => Do(VolumeRules));
        await Part("Bar: stamp and jump box", Readout);
        await Part("Bar: clip progress", ClipRules);
        await Part("Bar: preview", () => Do(PreviewRules));
        await Part("Bar: dark, light, fullscreen", () => Do(BarLooks));
        await Part("Notices", Notices);
    }

    // ---- helpers ----

    private static string Setup(BarParts p) =>
        $"scrubbing {(p.FrameScrubbing ? "on" : "off")}, stamp {(p.FrameStamp ? "on" : "off")}, pan and zoom {(p.PanAndZoom ? "on" : "off")}, clip {(p.ClipOptions ? "on" : "off")}";

    /// <summary>Lays a bar out at a width and a scaling without a window; Relay changes the width.</summary>
    private static Border Lay(ControlsBar bar, double width, double scale = 1)
    {
        var root = new Border { Child = bar, Tag = scale };
        root.SetResourceReference(Border.BackgroundProperty, "bg");
        root.SetResourceReference(FrameworkElement.StyleProperty, "surface");
        VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
        Relay(root, width);
        return root;
    }

    private static void Relay(Border root, double width)
    {
        void Layout()
        {
            root.Width = width;
            root.Measure(new Size(width, BarHeight));
            root.Arrange(new Rect(0, 0, width, BarHeight));
            root.UpdateLayout();
        }
        Layout();
        // Without a window, what a template adds later does not get the root's scaling by itself.
        double scale = (double)root.Tag;
        var parts = Drive.Find<FrameworkElement>(root).ToList();
        if (parts.All(e => VisualTreeHelper.GetDpi(e).DpiScaleX == scale)) return;
        VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
        foreach (var element in parts)
        {
            element.InvalidateMeasure();
            element.InvalidateArrange();
            element.InvalidateVisual();
        }
        Layout();
    }

    private static bool Near(string pixel, Color colour, int slack = 3)
    {
        var got = (Color)ColorConverter.ConvertFromString(pixel);
        return Math.Abs(got.R - colour.R) <= slack && Math.Abs(got.G - colour.G) <= slack && Math.Abs(got.B - colour.B) <= slack;
    }

    private static Color DarkColour(string token) => ((SolidColorBrush)Theme.DarkResources[token]).Color;

    private static Brush? IconBrush(IconButton button)
    {
        button.ApplyTemplate();
        return (button.Template.FindName("PART_Icon", button) as Icon)?.Foreground;
    }

    private static bool IsToken(Brush? brush, string token) => brush is SolidColorBrush { Color: var c } && c == Theme.Color(token);

    /// <summary>
    /// Compares the button row as it stands with what the rule of DESIGN.md 4.6 (BarLayout.Place) says for this layout
    /// and width: which controls are there, where, how wide, the gaps of 4 and 12, the edges, Play/Pause in the centre,
    /// everything on whole screen pixels. Null when all is right, otherwise the first thing that is wrong.
    /// </summary>
    private static string? AgainstRule(ControlsBar bar, BarLayout layout, double width, double scale)
    {
        var want = layout.Place(width, bar.Readout.BoxWidth, bar.Readout.TotalExtra);
        double pixel = 1 / scale, half = pixel / 2 + 1e-6;
        Point At(FrameworkElement e) => e.TranslatePoint(new Point(0, 0), bar);
        bool OnPixel(double x) => Math.Abs(x * scale - Math.Round(x * scale)) < 1e-6;
        string where = $"at {width}: ";
        if (VisualTreeHelper.GetDpi(bar.MoreButton).DpiScaleX != scale || VisualTreeHelper.GetDpi(bar).DpiScaleX != scale)
            return $"{where}the scaling is {VisualTreeHelper.GetDpi(bar).DpiScaleX} for the bar and {VisualTreeHelper.GetDpi(bar.MoreButton).DpiScaleX} for a button, not {scale}";

        var shown = new List<(BarItem Item, double X, double Width)>();
        foreach (var item in Enum.GetValues<BarItem>())
        {
            var element = bar.Element(item);
            var slot = want[item];
            if (element.Visibility == Visibility.Visible != slot.HasValue) return $"{where}{item} is {element.Visibility}, the rule says {(slot.HasValue ? "shown" : "not shown")}";
            if (slot is not { } s) continue;
            var at = At(element);
            if (Math.Abs(at.X - s.X) > half) return $"{where}{item} stands at {at.X}, the rule says {s.X}";
            // Only the stamp has a width that is not a whole number of screen pixels at every scaling; it ends its zone.
            if (Math.Abs(element.ActualWidth - s.Width) > (item == BarItem.FrameStamp ? half : 1e-6)) return $"{where}{item} is {element.ActualWidth} wide, the rule says {s.Width}";
            if (at.Y != 52 || element.ActualHeight != 32) return $"{where}{item} stands at y {at.Y} and is {element.ActualHeight} high";
            if (!OnPixel(at.X)) return $"{where}{item} at {at.X} is not on a whole screen pixel";
            shown.Add((item, at.X, element.ActualWidth));
        }
        for (int i = 1; i < shown.Count; i++)
        {
            var (a, b) = (shown[i - 1], shown[i]);
            double gap = b.X - (a.X + a.Width);
            BarGroup first = BarLayout.GroupOf(a.Item), second = BarLayout.GroupOf(b.Item);
            bool betweenZones = (first <= BarGroup.Stamp && second > BarGroup.Stamp) || (first <= BarGroup.Clip && second > BarGroup.Clip);
            if (betweenZones ? gap < 12 - pixel - 1e-6 : Math.Abs(gap - (first == second ? 4 : 12)) > 1e-6)
                return $"{where}{gap} between {a.Item} and {b.Item}";
        }
        double play = shown.First(s => s.Item == BarItem.PlayPause).X + 16;
        bool exact = OnPixel(width / 2 - 16);
        if (Math.Abs(play - width / 2) > (exact ? 1e-9 : half)) return $"{where}the centre of Play/Pause is at {play}";
        if (shown[0].Item != BarItem.Volume || shown[0].X != 12) return $"{where}the row starts with {shown[0].Item} at {shown[0].X}";
        if (shown[^1].Item != BarItem.More || Math.Abs(shown[^1].X + 32 - (width - 12)) > (OnPixel(width) ? 1e-9 : half)) return $"{where}the row ends with {shown[^1].Item} at {shown[^1].X + 32}";

        if (bar.Volume.ShowsSlider != want.ShowsVolumeSlider) return $"{where}volume slider shown = {bar.Volume.ShowsSlider}";
        if (bar.Volume.Slider.Visibility == Visibility.Visible && (bar.Volume.Slider.ActualWidth != 88 || At(bar.Volume.Slider).X != 48)) return $"{where}the slider is at {At(bar.Volume.Slider).X}, {bar.Volume.Slider.ActualWidth} wide";
        if (want[BarItem.FrameStamp] is { } stamp)
        {
            if (bar.Readout.ShowsTotal != want.ShowsTotal) return $"{where}total shown = {bar.Readout.ShowsTotal}";
            if (bar.Readout.Button.DesiredSize.Width > stamp.Width + 0.01) return $"{where}the stamp needs {bar.Readout.Button.DesiredSize.Width}, its box is {stamp.Width}";
        }

        // The timeline row: left clock, 8, timeline, 8, right clock; with no video the timeline alone.
        var line = At(bar.Timeline);
        if (line.Y != 0 || bar.Timeline.ActualHeight != 44) return $"{where}the timeline stands at y {line.Y} and is {bar.Timeline.ActualHeight} high";
        if (!bar.HasVideo)
            return line.X == 12 && Math.Abs(line.X + bar.Timeline.ActualWidth - (width - 12)) < 1e-6 ? null : $"{where}no video: the timeline runs from {line.X} to {line.X + bar.Timeline.ActualWidth}";
        Point running = At(bar.RunningTime), left = At(bar.TimeLeft);
        if (running.X != 12 || Math.Abs(left.X + bar.TimeLeft.ActualWidth - (width - 12)) > 1e-6) return $"{where}the clocks stand at {running.X} and end at {left.X + bar.TimeLeft.ActualWidth}";
        if (Math.Abs(running.Y - 23) > half || left.Y != running.Y || Math.Abs(bar.RunningTime.ActualHeight - 18) > half) return $"{where}the clocks are not centred on the track: y {running.Y}";
        double before = line.X - (running.X + bar.RunningTime.ActualWidth), after = left.X - (line.X + bar.Timeline.ActualWidth);
        if (Math.Abs(before - 8) > half || Math.Abs(after - 8) > half || !OnPixel(line.X) || !OnPixel(line.X + bar.Timeline.ActualWidth))
            return $"{where}{before} and {after} between the clocks and the timeline, which runs from {line.X} to {line.X + bar.Timeline.ActualWidth}";
        return null;
    }

    // ---- the layout rule ----

    private static void BarLayoutRule()
    {
        var bar = Shots.Bar(b => { b.Parts = AllParts; b.SetFrame(8317); });
        var root = Lay(bar, 1280);
        Same("height", bar.ActualHeight, BarHeight);
        Same("the stamp box of m00s00f000 is 102 wide", bar.Readout.BoxWidth, BarMetrics.StampBox);
        SameList("everything on at 1280", Enum.GetValues<BarItem>().Select(i => $"{i}@{bar.Element(i).TranslatePoint(new Point(0, 0), bar).X}"),
            "Volume@12", "FrameStamp@148", "Repeat@544", "Previous@588", "PlayPause@624", "Next@660", "LoopRange@704", "SaveClip@740",
            "SaveFrame@1004", "Like@1040", "Rotate@1084", "ResetPan@1120", "ResetZoom@1156", "Fullscreen@1192", "More@1236");
        Check("the same as the rule says", bar.Placement.Slots.SequenceEqual(BarLayout.For(AllParts).Place(1280, 102, bar.Readout.TotalExtra).Slots));

        // Every setup at every whole width from the minimum up, and at some wide ones.
        var clock = Stopwatch.StartNew();
        int layouts = 0;
        foreach (var parts in EverySetup)
        {
            bar.Parts = parts;
            string? wrong = null;
            foreach (double width in Enumerable.Range(624, 1100 - 624 + 1).Select(w => (double)w).Concat([1280, 1365, 1599, 1920, 2560, 3840]))
            {
                Relay(root, width);
                layouts++;
                if ((wrong = AgainstRule(bar, BarLayout.For(parts), width, 1)) != null) break;
            }
            Check($"{Setup(parts)}: follows the rule at every width from 624 to 1100 and at six wide ones", wrong is null, wrong);
        }
        Console.WriteLine($"  {layouts} layouts of the bar checked against the rule in {clock.ElapsedMilliseconds} ms");

        // Nothing moves when a part goes: Play/Pause stays, the rest closes up (checked above); here the two extremes.
        bar.Parts = new BarParts(false, false, false, false);
        Relay(root, 1280);
        SameList("everything off at 1280", Enum.GetValues<BarItem>().Where(i => bar.Element(i).Visibility == Visibility.Visible).Select(i => $"{i}@{bar.Element(i).TranslatePoint(new Point(0, 0), bar).X}"),
            "Volume@12", "Repeat@544", "Previous@588", "PlayPause@624", "Next@660", "SaveFrame@1076", "Like@1112", "Rotate@1156", "Fullscreen@1192", "More@1236");

        // The narrow bar of the default setup (DESIGN.md 4.6, table).
        bar.Parts = BarParts.Default;
        string Tools(double width)
        {
            Relay(root, width);
            return string.Join(" ", new[] { BarItem.Rotate, BarItem.ResetPan, BarItem.ResetZoom }.Where(i => bar.Element(i).Visibility == Visibility.Visible));
        }
        Same("default setup, 840: everything", Tools(840), "Rotate ResetPan ResetZoom");
        Same("839: without Reset pan and Reset zoom", Tools(839), "Rotate");
        Same("696: still Rotate", Tools(696), "Rotate");
        Same("695: also without Rotate", Tools(695), "");
        SameList("what was dropped, in order", bar.Placement.Dropped.Select(i => i.ToString()), "ResetPan", "ResetZoom", "Rotate");
        Same("624: the same", Tools(624), "");
        Check("624: the slider is there, nothing else was dropped", bar.Volume.ShowsSlider && bar.Placement.Slots.Count == 11, bar.Placement.Slots.Count);
        Same("a dropped part returns as soon as there is room", Tools(840), "Rotate ResetPan ResetZoom");

        // With the stamp: the total goes first, then the slider.
        bar.Parts = AllParts;
        double total = 2 * (358 + bar.Readout.TotalExtra);
        Console.WriteLine($"  the total beside the stamp needs a bar of {total} (DESIGN.md 4.6: \"454 or so\" for the left half, so 908)");
        Check("the total needs a bar of about 900", total is > 880 and < 930, total);
        Relay(root, total);
        Check("total shown where it just fits", bar.Readout.ShowsTotal && bar.Volume.ShowsSlider);
        Relay(root, total - 1);
        Check("one less: the total goes, the slider stays", !bar.Readout.ShowsTotal && bar.Volume.ShowsSlider);
        Relay(root, 716);
        Check("716: slider still there", bar.Volume.ShowsSlider && !bar.Readout.ShowsTotal);
        Relay(root, 715);
        Check("715: only Mute stands for the volume", !bar.Volume.ShowsSlider && bar.Volume.MuteButton.Visibility == Visibility.Visible && bar.Volume.ActualWidth == 32, bar.Volume.ActualWidth);

        // A video over an hour: the wider stamp.
        bar.SetVideo(FrameTimeline.ConstantRate(3700 * 24, 24, 1));
        Relay(root, 1280);
        Same("over an hour: the stamp box is 128 wide", bar.Readout.BoxWidth, BarMetrics.StampBoxWithHours);
        foreach (var parts in new[] { AllParts, new BarParts(true, true, false, false) })
        {
            bar.Parts = parts;
            string? wrong = null;
            for (double width = 624; width <= 1300 && wrong is null; width += 3)
            {
                Relay(root, width);
                wrong = AgainstRule(bar, BarLayout.For(parts), width, 1);
            }
            Check($"over an hour, {Setup(parts)}: follows the rule from 624 to 1300", wrong is null, wrong);
        }

        // No video: the same rule, the timeline alone in its row.
        bar.SetVideo(null);
        foreach (var parts in new[] { AllParts, BarParts.Default })
        {
            bar.Parts = parts;
            string? wrong = null;
            foreach (double width in new[] { 624.0, 700, 880, 1280 })
            {
                Relay(root, width);
                wrong ??= AgainstRule(bar, BarLayout.For(parts), width, 1);
            }
            Check($"no video, {Setup(parts)}: follows the rule", wrong is null, wrong);
        }
        root.Child = null;
    }

    /// <summary>The rule at 100, 125, 150, 175 and 200 %: bar widths are whole screen pixels there, not whole units.</summary>
    private static void BarScaling()
    {
        foreach (double scale in new[] { 1, 1.25, 1.5, 1.75, 2 })
        {
            var bar = Shots.Bar(b => b.SetFrame(9000));
            var root = Lay(bar, 1000, scale);
            foreach (var parts in EverySetup)
            {
                bar.Parts = parts;
                string? wrong = null;
                for (int pixels = (int)Math.Ceiling(624 * scale); pixels <= 1500 * scale && wrong is null; pixels += 7)
                {
                    Relay(root, pixels / scale);
                    wrong = AgainstRule(bar, BarLayout.For(parts), pixels / scale, scale);
                }
                Check($"{scale * 100} %, {Setup(parts)}: follows the rule from 624 to 1500", wrong is null, wrong);
            }
            root.Child = null;

            bar = Shots.Bar(b => { b.Parts = AllParts; b.SetFrame(9000); });
            var picture = Drive.Picture(bar, 1000, BarHeight, scale);
            string bg = Name(Theme.Color("bg"));
            Check($"{scale * 100} %: no line on top of the bar", Enumerable.Range(0, 3).All(y => Drive.Pixel(picture, (int)(500 * scale), y) == bg && Drive.Pixel(picture, (int)(30 * scale), y) == bg));
            foreach (var element in Drive.Find<FrameworkElement>(bar))
            {
                if (LayoutInformation.GetLayoutClip(element) is { } clip && element.Visibility == Visibility.Visible && element.RenderSize.Width > 0
                    && (clip.Bounds.Width < element.RenderSize.Width - 0.9 || clip.Bounds.Height < element.RenderSize.Height - 0.9))
                    Check($"{scale * 100} %: {element.GetType().Name} is not clipped", false, $"{clip.Bounds} of {element.RenderSize}");
            }
            // The thumb is a sharp 6 x 16 lozenge on whole pixels: its middle column is "text" from top to bottom.
            double x = bar.Timeline.TranslatePoint(new Point(bar.Timeline.PositionOf(9000), 0), bar).X;
            int column = (int)Math.Round(x * scale);
            Check($"{scale * 100} %: the thumb is 16 high around y 32", Drive.Pixel(picture, column, (int)(27 * scale)) == Name(Theme.Color("text")) && Drive.Pixel(picture, column, (int)(36.5 * scale)) == Name(Theme.Color("text"))
                && Drive.Pixel(picture, column, (int)(22 * scale)) == bg && Drive.Pixel(picture, column, (int)(41.5 * scale)) == bg,
                $"x {x}: {Drive.Pixel(picture, column, (int)(27 * scale))} {Drive.Pixel(picture, column, (int)(36.5 * scale))} {Drive.Pixel(picture, column, (int)(22 * scale))} {Drive.Pixel(picture, column, (int)(41.5 * scale))}");
        }
    }

    // ---- buttons ----

    private static async Task BarButtons()
    {
        using var settings = NewSettings("bar");
        Tip.Keys = new KeyBindings(settings);
        var bar = new ControlsBar { Parts = AllParts };
        var window = Drive.Host(bar, 1280, BarHeight);
        Same("height", bar.ActualHeight, BarHeight);
        var all = Drive.Find<IconButton>(bar).ToList();
        SameList("the buttons, in order", all.Select(b => b.Label), "Mute", "Repeat: off", "Previous video", "Play", "Next video", "Loop range", "Set a loop range to save a clip",
            "Save frame", "Like", "Rotate", "Reset pan", "Reset zoom", "Fullscreen", "More");
        Check("all are 32 x 32", all.All(b => b.ActualWidth == 32 && b.ActualHeight == 32));

        // No video (DESIGN.md 4.8).
        SameList("no video: only these are enabled", all.Where(b => b.IsEnabled).Select(b => b.Label), "Mute", "Repeat: off", "Fullscreen");
        Check("no video: timeline off, volume slider on, stamp off and empty", !bar.Timeline.IsEnabled && bar.Volume.Slider.IsEnabled && !bar.Readout.Button.IsEnabled && bar.Readout.Label == "m––s––f–––" && bar.Readout.LabelElement.Text == "m––s––f–––");
        Check("no video: clocks hidden", !bar.RunningTime.IsVisible && !bar.TimeLeft.IsVisible);
        Same("no video: follows the rule", AgainstRule(bar, BarLayout.For(AllParts), bar.ActualWidth, VisualTreeHelper.GetDpi(bar).DpiScaleX), null);
        var clicked = new List<string>();
        bar.PlayPauseClicked += (_, _) => clicked.Add("play");
        bar.SaveFrameClicked += (_, _) => clicked.Add("frame");
        bar.LikeClicked += (_, _) => clicked.Add("like");
        bar.RotateClicked += (_, _) => clicked.Add("rotate");
        bar.ResetPanClicked += (_, _) => clicked.Add("pan");
        bar.ResetZoomClicked += (_, _) => clicked.Add("zoom");
        bar.FullscreenClicked += (_, _) => clicked.Add("full");
        bar.RepeatClicked += (_, _) => clicked.Add("repeat");
        bar.PreviousClicked += (_, _) => clicked.Add("previous");
        bar.NextClicked += (_, _) => clicked.Add("next");
        bar.LoopRangeClicked += (_, _) => clicked.Add("loop");
        bar.SaveClipClicked += (_, _) => clicked.Add("clip");
        bar.CancelClipClicked += (_, _) => clicked.Add("cancel");
        Rect more = default;
        bar.MoreClicked += (_, place) => { clicked.Add("more"); more = place; };
        foreach (var button in all.Skip(1)) Drive.Click(button);
        SameList("no video: only Repeat and Fullscreen raise their events", clicked, "repeat", "full");

        // A video: everything but what the window has to allow.
        bar.SetVideo(Dummy.Video);
        bar.SetFrame(8077);
        window.UpdateLayout();
        SameList("video: these are still disabled", all.Where(b => !b.IsEnabled).Select(b => b.Label), "Previous video", "Next video", "Set a loop range to save a clip", "Reset pan", "Reset zoom");
        Check("video: timeline, stamp and clocks", bar.Timeline.IsEnabled && bar.Readout.Button.IsEnabled && bar.RunningTime.IsVisible && bar.TimeLeft.IsVisible && bar.Readout.Label == "m02s14f037");
        (bar.CanGoPrevious, bar.CanGoNext, bar.CanResetPan, bar.CanResetZoom) = (true, true, true, true);
        bar.Loop = LoopRange.None(18000).Toggle(8077);
        Check("the window allows the rest", all.All(b => b.IsEnabled));
        clicked.Clear();
        foreach (var button in all.Skip(1)) Drive.Click(button);
        SameList("each button raises its event", clicked, "repeat", "previous", "play", "next", "loop", "clip", "frame", "like", "rotate", "pan", "zoom", "full", "more");
        Same("More tells where its button stands", more, new Rect(bar.MoreButton.TranslatePoint(new Point(0, 0), bar), new Size(32, 32)));
        Check("clicks change nothing by themselves: the window sets the states", bar is { Repeat: RepeatMode.Off, IsPlaying: false, IsLiked: false, IsFullscreen: false, ClipProgress: null } && bar.Loop!.IsOn);

        // Tooltips and the keys shown in them (DESIGN.md 4.5).
        var tips = new (FrameworkElement Control, string Text, PlayerAction? Key)[]
        {
            (bar.Volume.MuteButton, "Mute", PlayerAction.Mute), (bar.Readout.Button, "Jump to position", PlayerAction.JumpToPosition),
            (bar.RepeatButton, "Repeat: off", PlayerAction.Repeat), (bar.PreviousButton, "Previous video", PlayerAction.PreviousVideo),
            (bar.PlayPauseButton, "Play", PlayerAction.PlayPause), (bar.NextButton, "Next video", PlayerAction.NextVideo),
            (bar.LoopRangeButton, "Loop range", PlayerAction.LoopRange), (bar.SaveClipButton, "Save clip", PlayerAction.SaveClip),
            (bar.SaveFrameButton, "Save frame", PlayerAction.SaveFrame), (bar.LikeButton, "Like", PlayerAction.Like), (bar.RotateButton, "Rotate", PlayerAction.Rotate),
            (bar.ResetPanButton, "Reset pan", PlayerAction.ResetPan), (bar.ResetZoomButton, "Reset zoom", PlayerAction.ResetZoom),
            (bar.FullscreenButton, "Fullscreen", PlayerAction.Fullscreen), (bar.MoreButton, "More", null),
        };
        foreach (var (control, text, key) in tips)
        {
            Check($"{text}: tooltip and key", Tip.GetText(control) == text && Tip.GetAction(control) == key, $"'{Tip.GetText(control)}' {Tip.GetAction(control)}");
            Check($"{text}: the tooltip also shows while disabled", ToolTipService.GetShowOnDisabled(control));
        }
        Same("volume slider tooltip", Tip.GetText(bar.Volume.Slider), "Volume 100\u00A0%");
        SameList("a tooltip with its key", TipTexts(bar.PlayPauseButton), "Play", "Space");
        SameList("a tooltip without a key", TipTexts(bar.MoreButton), "More");
        Check("the clocks have no tooltip", Tip.GetText(bar.RunningTime) is null && Tip.GetText(bar.TimeLeft) is null && !bar.RunningTime.Focusable);

        // States the window sets.
        bar.IsPlaying = true;
        Check("playing", bar.PlayPauseButton is { Icon: "pause", Label: "Pause" });
        bar.IsPlaying = false;
        Check("paused", bar.PlayPauseButton is { Icon: "play", Label: "Play" });
        bar.IsLiked = true;
        Check("liked", bar.LikeButton is { IsIconFilled: true, Label: "Unlike", Toggled: true } && IsToken(IconBrush(bar.LikeButton), "like"));
        bar.IsLiked = false;
        Check("not liked", bar.LikeButton is { IsIconFilled: false, Label: "Like", Toggled: false } && IsToken(IconBrush(bar.LikeButton), "text"));
        bar.ShowLiked();
        Check("ShowLiked fills the heart", bar.IsLiked);
        bar.IsLiked = false;

        // Repeat: three looks (DESIGN.md 4.7).
        string RepeatValue() => ((IValueProvider)UIElementAutomationPeer.CreatePeerForElement(bar.RepeatButton).GetPattern(PatternInterface.Value)).Value;
        Check("repeat off: greyed icon, but the button works", bar.RepeatButton is { Icon: "repeat", Label: "Repeat: off", IsEnabled: true } && IsToken(IconBrush(bar.RepeatButton), "text-disabled") && RepeatValue() == "off", RepeatValue());
        bar.Repeat = RepeatMode.One;
        Check("repeat one video", bar.RepeatButton is { Icon: "repeat-one", Label: "Repeat: one video" } && IsToken(IconBrush(bar.RepeatButton), "text") && RepeatValue() == "one video", RepeatValue());
        bar.Repeat = RepeatMode.All;
        Check("repeat whole list", bar.RepeatButton is { Icon: "repeat", Label: "Repeat: whole list" } && IsToken(IconBrush(bar.RepeatButton), "text") && RepeatValue() == "whole list", RepeatValue());
        bar.Repeat = RepeatMode.Off;
        Pages.Hot(bar.RepeatButton);
        Check("repeat off has its hover fill", Drive.Find<StateFill>(bar.RepeatButton).First().Background is SolidColorBrush);
        Drive.Find<StateFill>(bar.RepeatButton).First().IsHot = false;

        // Loop range and Save clip.
        Check("range on: icon in accent, Save clip ready", bar.LoopRangeButton is { IsOn: true, Toggled: true, Label: "Loop range" } && IsToken(IconBrush(bar.LoopRangeButton), "accent") && bar.SaveClipButton is { IsEnabled: true, Label: "Save clip", Icon: "save-clip" });
        bar.Loop = bar.Loop!.Toggle(0);
        Check("range off but remembered: icon in text, Save clip says why not", bar.LoopRangeButton is { IsOn: false, Toggled: false } && IsToken(IconBrush(bar.LoopRangeButton), "text") && bar.SaveClipButton is { IsEnabled: false, Label: "Set a loop range to save a clip" });
        bar.Loop = bar.Loop!.Toggle(0);
        bar.CanSaveClips = false;
        Check("no encoder: disabled, says why", bar.SaveClipButton is { IsEnabled: false, Label: "Clips cannot be saved on this PC: no video encoder was found" });
        bar.CanSaveClips = true;
        bar.Loop = null;
        Check("no range yet", bar.LoopRangeButton is { IsOn: false, IsEnabled: true } && !bar.SaveClipButton.IsEnabled);

        // Previous and Next.
        (bar.CanGoPrevious, bar.CanGoNext) = (false, true);
        Check("first of the list: Previous off", !bar.PreviousButton.IsEnabled && bar.NextButton.IsEnabled);
        (bar.CanGoPrevious, bar.CanGoNext) = (true, false);
        Check("last of the list: Next off", bar.PreviousButton.IsEnabled && !bar.NextButton.IsEnabled);

        // More keeps the pressed fill while its menu is open.
        var fill = Drive.Find<StateFill>(bar.MoreButton).First();
        bar.IsMoreOpen = true;
        Check("menu open: pressed fill", fill.Background is SolidColorBrush { Color: var pressed } && pressed == Theme.Color(Surface.PressedToken(SurfaceKind.Bg)), fill.Background);
        bar.IsMoreOpen = false;
        Check("menu closed: no fill", fill.Background is null);

        // Fullscreen: the way out, and always dark.
        bar.IsFullscreen = true;
        Check("fullscreen: icon and tooltip", bar.FullscreenButton is { Icon: "fullscreen-exit", Label: "Leave fullscreen" });
        bar.IsFullscreen = false;
        Check("back: icon and tooltip", bar.FullscreenButton is { Icon: "fullscreen", Label: "Fullscreen" });

        // Saved: a tick for 1.2 s.
        var clock = Stopwatch.StartNew();
        bar.ShowSaved();
        Check("saved: tick, still usable", bar.SaveFrameButton is { IsFlashing: true, FlashIcon: "check", IsEnabled: true });
        await Drive.Until(() => !bar.SaveFrameButton.IsFlashing);
        Check("tick for 1.2 s", clock.ElapsedMilliseconds is > 1150 and < 1500, clock.ElapsedMilliseconds);

        // The Tab key's order (DESIGN.md 13.2); the loop handles are not stops.
        (bar.CanGoPrevious, bar.CanGoNext) = (true, true);
        bar.Loop = LoopRange.None(18000).Toggle(100);
        SameList("tab stops", bar.TabStops.Select(e => e is IconButton b ? b.Label : e.GetType().Name), "TimelineBar", "Mute", "VolumeSlider", "ReadoutButton", "Repeat: off", "Previous video", "Play", "Next video",
            "Loop range", "Save clip", "Save frame", "Like", "Rotate", "Reset pan", "Reset zoom", "Fullscreen", "More");
        var order = new List<DependencyObject>();
        bar.Timeline.Focus();
        for (int i = 0; i < 20 && Keyboard.FocusedElement is UIElement focused && !order.Contains(focused); i++)
        {
            order.Add(focused);
            focused.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        }
        Check("the Tab key really goes that way", order.SequenceEqual(bar.TabStops), string.Join(" ", order.Select(o => o.GetType().Name)));
        bar.Parts = new BarParts(true, false, false, false);
        window.UpdateLayout();
        SameList("parts that are off are no stops", bar.TabStops.Select(e => e is IconButton b ? b.Label : e.GetType().Name), "TimelineBar", "Mute", "VolumeSlider", "Repeat: off", "Previous video", "Play", "Next video",
            "Save frame", "Like", "Rotate", "Fullscreen", "More");

        // Another video: everything that belonged to the old one is forgotten.
        bar.Parts = AllParts;
        (bar.IsPlaying, bar.IsLiked) = (true, true);
        bar.Loop = LoopRange.None(18000).Toggle(100);
        bar.SetVideo(Dummy.Video);
        Check("another video: paused, not liked, no range, frame 0", bar is { IsPlaying: false, IsLiked: false, Loop: null, CanResetPan: false } && bar.Timeline.Loop is null && bar.Timeline.Value == 0 && bar.Readout.Label == "m00s00f000");
        Check("Repeat and the list's ends stay: they belong to the list", bar.CanGoPrevious && bar.Repeat == RepeatMode.Off);
        bar.SetVideo(null);
        window.UpdateLayout();
        Check("video closed", bar.Readout.Label == PositionLabel.Empty && !bar.PlayPauseButton.IsEnabled && !bar.HasVideo && !bar.RunningTime.IsVisible);
        window.Close();
    }

    // ---- timeline ----

    private static async Task TimelineRules()
    {
        var bar = new TimelineBar { FrameCount = 18000, LabelText = f => PositionLabel.Format(Dummy.Video, f) };
        var window = Drive.Host(bar, 806, 44);
        double width = bar.ActualWidth;
        Same("44 high: 20 for the label, 24 for the track", bar.ActualHeight, 44.0);
        Same("left end", bar.FrameAt(3), 0);
        Same("right end", bar.FrameAt(width - 3), 17999);
        Same("left of the left end", bar.FrameAt(-50), 0);
        Same("right of the right end", bar.FrameAt(width + 50), 17999);
        Same("first frame at 3", bar.PositionOf(0), 3.0);
        Same("last frame at width - 3", bar.PositionOf(17999), width - 3);
        Check("every frame round-trips", Enumerable.Range(0, 18000).All(f => bar.FrameAt(bar.PositionOf(f)) == f));
        Check("only the lower 24 take the mouse", bar.InputHitTest(new Point(400, 19)) is null && bar.InputHitTest(new Point(400, 21)) == bar && bar.InputHitTest(new Point(400, 43)) == bar);

        var log = new List<string>();
        bar.DragStarted += (_, _) => log.Add("start");
        bar.ValueChanging += (_, f) => log.Add($"to {f}");
        bar.DragCompleted += (_, f) => log.Add($"done {f}");
        bar.DragCancelled += (_, f) => log.Add($"cancel {f}");

        Same("at rest the track is 4 high", bar.TrackHeight, 4.0);
        bool agree = true;
        foreach (double x in new[] { 0, 3, 10.4, 77.7, 400, 401.2, 799, width })
        {
            bar.PointerMove(x);
            string? hover = bar.ShownLabel;
            bar.PointerDown(x);
            agree &= hover == PositionLabel.Format(Dummy.Video, bar.Value) && bar.ShownLabel == hover;
            bar.PointerUp();
        }
        Check("hover label = frame landed on", agree);
        bar.PointerMove(400);
        Same("under the pointer the track is 6 high", bar.TrackHeight, 6.0);
        Check("the label is centred on the pointer", Math.Abs(bar.LabelLeft + bar.LabelWidth / 2 - 400) <= 0.5 && bar.LabelWidth is > 70 and < 90, $"{bar.LabelLeft} {bar.LabelWidth}");
        bar.PointerMove(0);
        Same("alone, the label stops at the timeline's left end", bar.LabelLeft, 0.0);
        (bar.LabelRoomLeft, bar.LabelRoomRight) = (40, 50);
        bar.PointerMove(1);
        Check("in the bar it may stand over the clock, up to the bar's inner edge", bar.LabelLeft is < 0 and >= -40, bar.LabelLeft);
        bar.PointerMove(width);
        Check("the same at the right", bar.LabelLeft + bar.LabelWidth > width && bar.LabelLeft + bar.LabelWidth <= width + 50, bar.LabelLeft);
        (bar.LabelRoomLeft, bar.LabelRoomRight) = (0, 0);
        bar.PointerMove(null);
        Check("pointer gone: no label, track 4 high again", bar.ShownLabel is null && bar.TrackHeight == 4);

        bar.Value = 100;
        log.Clear();
        bar.PointerDown(bar.PositionOf(9000));
        bar.Value = 55;
        Same("outside values are ignored while dragging", bar.Value, 9000);
        bar.PointerMove(bar.PositionOf(9500));
        Same("the label follows the drag", bar.ShownLabel, PositionLabel.Format(Dummy.Video, 9500));
        bar.PointerUp();
        SameList("drag events", log, "start", "to 9000", "to 9500", "done 9500");
        bar.Value = 100;
        log.Clear();
        bar.PointerDown(bar.PositionOf(9000));
        Check("Esc cancels", bar.CancelDrag() && bar.Value == 100 && !bar.IsDragging);
        bar.PointerMove(bar.PositionOf(400));
        SameList("cancel events", log, "start", "to 9000", "cancel 100");
        Check("nothing left to cancel", !bar.CancelDrag());
        bar.PointerMove(null);

        bar.Value = 5000;
        Drive.Key(bar, Key.PageDown);
        Same("Page Down: 5 % forward", bar.Value, 5900);
        Drive.Key(bar, Key.PageUp);
        Same("Page Up: 5 % back", bar.Value, 5000);
        Drive.Key(bar, Key.End);
        Same("End", bar.Value, 17999);
        Drive.Key(bar, Key.Home);
        Same("Home", bar.Value, 0);
        Check("other keys are left alone", !Drive.Key(bar, Key.Right));
        bar.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, 120) { RoutedEvent = UIElement.MouseWheelEvent });
        Same("the wheel does nothing", bar.Value, 0);

        int layouts = 0;
        void Count(object? s, EventArgs e) => layouts++;
        await Task.Delay(50);
        bar.Loop = LoopRange.None(18000).SetStart(3000).SetEnd(9000);
        Drive.Pump();
        bar.LayoutUpdated += Count;
        for (int f = 0; f < 18000; f += 10) bar.Value = f;
        Drive.Pump();
        bar.LayoutUpdated -= Count;
        Same("1,800 value changes cause no layout, also with a loop range on", layouts, 0);
        bar.Loop = null;

        // What the pointer shows, the keyboard's ring shows too (the label then tells the position).
        window.Activate();
        Drive.PostKey(window, 0x10); // any key: the keyboard was used last
        await Task.Delay(100);
        bar.Value = 5000;
        bar.Focus();
        Drive.Pump();
        Check("with the ring: the position's label over the thumb, the track 6 high", bar.ShownLabel == PositionLabel.Format(Dummy.Video, 5000) && bar.TrackHeight == 6
            && Math.Abs(bar.LabelLeft + bar.LabelWidth / 2 - bar.PositionOf(5000)) <= 0.5, $"{bar.ShownLabel} {bar.TrackHeight}");
        Drive.Key(bar, Key.PageDown);
        bar.Value = 5901;
        Same("the label follows the position", bar.ShownLabel, PositionLabel.Format(Dummy.Video, 5901));
        Keyboard.ClearFocus();
        Drive.Pump();
        Check("ring gone: no label, track 4 high", bar.ShownLabel is null && bar.TrackHeight == 4);

        bar.IsEnabled = false;
        bar.PointerDown(200);
        Check("disabled: nothing happens", !bar.IsDragging);
        bar.IsEnabled = true;
        bar.FrameCount = 1;
        bar.PointerDown(500);
        Same("one-frame video", bar.Value, 0);
        bar.PointerUp();
        window.Close();
    }

    private static void Clock()
    {
        var bar = new ControlsBar();
        var window = Drive.Host(bar, 1000, BarHeight);
        void Shows(string name, int frame, string running, string left)
        {
            bar.SetFrame(frame);
            Same($"{name}: running time", bar.RunningTime.Text, running);
            Same($"{name}: time left", bar.TimeLeft.Text, left);
        }
        bar.SetVideo(FrameTimeline.ConstantRate(12 * 60 * 60, 60, 1)); // the last frame is in second 719
        window.UpdateLayout();
        var (runningWidth, leftWidth, track) = (bar.RunningTime.ActualWidth, bar.TimeLeft.ActualWidth, bar.Timeline.ActualWidth);
        Shows("first frame", 0, "0:00", "−11:59");
        Shows("last frame of second 134", 134 * 60 + 59, "2:14", "−9:45");
        Shows("first frame of second 135", 135 * 60, "2:15", "−9:44");
        Shows("last frame", 12 * 60 * 60 - 1, "11:59", "−0:00");
        Check("a real minus sign, not a hyphen", bar.TimeLeft.Text[0] == '\u2212' && ClockText.Minus == '\u2212');
        bar.Parts = AllParts;
        window.UpdateLayout();
        Same("the stamp shows the same second", bar.Readout.Label, "m11s59f059");

        Rect running = bar.RunningTime.Ink, left = bar.TimeLeft.Ink;
        Check("texts against the timeline, nothing cut off", running.Left > -0.5 && runningWidth - running.Right is > -0.5 and < 2 && left.Left is > -0.5 and < 2 && left.Right < leftWidth + 0.5, $"{running} in {runningWidth}, {left} in {leftWidth}");
        Check("the font has the minus sign", Theme.Face((FontFamily)Application.Current.FindResource("font-mono"), FontWeights.Regular)?.CharacterToGlyphMap.ContainsKey(0x2212) == true);
        int layouts = 0, drawings = bar.RunningTime.Drawings;
        void Count(object? s, EventArgs e) => layouts++;
        Drive.Pump();
        bar.LayoutUpdated += Count;
        for (int f = 0; f < 60 * 60; f++) bar.SetFrame(f);
        Drive.Pump();
        bar.LayoutUpdated -= Count;
        Same("3,600 frames cause no layout", layouts, 0);
        Same("and draw the clock once a second", bar.RunningTime.Drawings - drawings, 60);
        Check("no width changed", bar.RunningTime.ActualWidth == runningWidth && bar.TimeLeft.ActualWidth == leftWidth && bar.Timeline.ActualWidth == track);
        Check("both ends of the narrower track", bar.Timeline.FrameAt(3) == 0 && bar.Timeline.FrameAt(track - 3) == 12 * 60 * 60 - 1);

        bar.Timeline.PointerDown(track / 2);
        bar.SetFrame(bar.Timeline.Value); // the picture follows the drag
        Same("dragged to the middle", bar.RunningTime.Text, "6:00");
        bar.Timeline.PointerUp();

        bar.SetVideo(FrameTimeline.ConstantRate(3734 * 24 + 1, 24, 1));
        window.UpdateLayout();
        Shows("over an hour, start", 0, "0:00", "−1:02:14");
        Shows("over an hour, end", 3734 * 24, "1:02:14", "−0:00");
        Check("over an hour: wider", bar.RunningTime.ActualWidth > runningWidth && bar.TimeLeft.ActualWidth > leftWidth);
        window.Close();
    }

    // ---- loop range ----

    private static void LoopRules()
    {
        var bar = new TimelineBar { FrameCount = 18000, LabelText = f => PositionLabel.Format(Dummy.Video, f) };
        var window = Drive.Host(bar, 806, 44);
        double scale = VisualTreeHelper.GetDpi(bar).DpiScaleX;
        double Snap(double v) => Math.Round(v * scale) / scale;
        double X(int frame) => bar.PositionOf(frame);
        var none = LoopRange.None(18000);
        string Stamp(int frame) => PositionLabel.Format(Dummy.Video, frame);

        bar.Loop = none;
        Check("no range yet: nothing drawn, nothing to grab", bar.BandBounds.IsEmpty && bar.HandleBounds.IsEmpty && bar.HandleAt(X(0)) == LoopHandle.None);

        // Geometry for sample ranges (DESIGN.md 4.4).
        foreach (var (start, end) in new[] { (3600, 8100), (0, 17999), (0, 1), (17998, 17999), (9000, 9001), (1, 17000) })
        {
            bar.Loop = none.SetStart(start).SetEnd(end);
            Check($"range {start} to {end} is on", bar.Loop is { IsOn: true } loop && loop.Start == start && loop.End == end, bar.Loop);
            var band = new Rect(Snap(X(start)), 26, Snap(X(end)) - Snap(X(start)), 12);
            Check($"{start} to {end}: band from x(start) to x(end), 12 high around the track", Close(bar.BandBounds, band), $"{bar.BandBounds}, expected {band}");
            var handles = new Rect(Snap(X(start)) - 4, 24, Snap(X(end)) - Snap(X(start)) + 8, 16);
            Check($"{start} to {end}: brackets 16 high, inner edges on the two frames", Close(bar.HandleBounds, handles), $"{bar.HandleBounds}, expected {handles}");
        }

        // The colours, from a picture.
        var range = none.SetStart(3600).SetEnd(8100);
        bar.Loop = range;
        Drive.Pump();
        var picture = Drive.Shot(bar, 1);
        int Px(double x) => (int)Math.Floor(Snap(x) + 0.5);
        Color bg = Theme.Color("bg"), accent = Theme.Color("accent");
        Check("on: band in accent-tint", Near(Drive.Pixel(picture, Px((X(3600) + X(8100)) / 2), 27), Over(Theme.Color("accent-tint"), bg)), Drive.Pixel(picture, Px((X(3600) + X(8100)) / 2), 27));
        Check("on: brackets in accent", Near(Drive.Pixel(picture, Px(X(3600)) - 2, 32), accent) && Near(Drive.Pixel(picture, Px(X(8100)) + 1, 32), accent) && Near(Drive.Pixel(picture, Px(X(3600)) + 1, 25), accent),
            $"{Drive.Pixel(picture, Px(X(3600)) - 2, 32)} {Drive.Pixel(picture, Px(X(8100)) + 1, 32)}");
        Check("the band lies under the played part: the track shows through", !Near(Drive.Pixel(picture, Px(X(5000)), 32), Over(Theme.Color("accent-tint"), bg)));
        bar.Value = 3600;
        Drive.Pump();
        picture = Drive.Shot(bar, 1);
        Check("the thumb is drawn over a handle at the same place", Near(Drive.Pixel(picture, Px(X(3600)) - 1, 32), Theme.Color("text")), Drive.Pixel(picture, Px(X(3600)) - 1, 32));
        bar.Value = 0;

        // Remembered but off.
        var off = range.Toggle(0);
        bar.Loop = off;
        Drive.Pump();
        picture = Drive.Shot(bar, 1);
        Check("off but remembered: still set, not on", off is { IsOn: false, IsSet: true, Start: 3600, End: 8100 });
        Check("off: no band, grey brackets at the same places", bar.BandBounds.IsEmpty && Close(bar.HandleBounds, new Rect(Snap(X(3600)) - 4, 24, Snap(X(8100)) - Snap(X(3600)) + 8, 16))
            && Near(Drive.Pixel(picture, Px(X(3600)) - 2, 27), Theme.Color("text-disabled")) && Near(Drive.Pixel(picture, Px((X(3600) + X(8100)) / 2), 27), bg), Drive.Pixel(picture, Px(X(3600)) - 2, 27));
        Check("off: nothing to grab", bar.HandleAt(X(3600)) == LoopHandle.None && bar.HandleAt(X(8100)) == LoopHandle.None);
        bar.PointerMove(X(3600));
        Check("off: no resize cursor", bar.Cursor is null);
        bar.PointerDown(X(3600));
        Check("off: a press there seeks as usual", bar.DraggedHandle == LoopHandle.None && bar.Value == 3600 && bar.Loop == off);
        bar.PointerUp();
        bar.PointerMove(null);

        // Hit zones.
        bar.Loop = range;
        double s = X(3600), e = X(8100);
        Check("start zone: from 10 before to 4 after", bar.ZoneOf(LoopHandle.Start) == (s - 10, s + 4) && bar.HandleAt(s - 10) == LoopHandle.Start && bar.HandleAt(s + 4) == LoopHandle.Start
            && bar.HandleAt(s - 10.5) == LoopHandle.None && bar.HandleAt(s + 4.5) == LoopHandle.None, bar.ZoneOf(LoopHandle.Start));
        Check("end zone: from 4 before to 10 after", bar.ZoneOf(LoopHandle.End) == (e - 4, e + 10) && bar.HandleAt(e - 4) == LoopHandle.End && bar.HandleAt(e + 10) == LoopHandle.End
            && bar.HandleAt(e - 4.5) == LoopHandle.None && bar.HandleAt(e + 10.5) == LoopHandle.None, bar.ZoneOf(LoopHandle.End));
        bar.Loop = none.SetStart(9000).SetEnd(9100); // 4.4 px apart: the zones would overlap
        double middle = (X(9000) + X(9100)) / 2;
        Check("zones that would overlap are split at their midpoint", bar.ZoneOf(LoopHandle.Start).To == middle && bar.ZoneOf(LoopHandle.End).From == middle
            && bar.HandleAt(middle - 0.1) == LoopHandle.Start && bar.HandleAt(middle + 0.1) == LoopHandle.End, $"{bar.ZoneOf(LoopHandle.Start)} {bar.ZoneOf(LoopHandle.End)}");
        bar.Loop = range;

        // Pointer over a zone.
        bar.PointerMove(s - 6);
        Check("over the start zone: resize cursor, the handle's stamp over the handle", bar.Cursor == Cursors.SizeWE && bar.ShownLabel == Stamp(3600) && Math.Abs(bar.LabelLeft + bar.LabelWidth / 2 - s) <= 0.5, $"{bar.ShownLabel} {bar.LabelLeft}");
        bar.PointerMove(e + 6);
        Check("over the end zone: the end's stamp", bar.Cursor == Cursors.SizeWE && bar.ShownLabel == Stamp(8100));
        bar.PointerMove(s + 30);
        Check("beside the zones: the usual label, the usual cursor", bar.Cursor is null && bar.ShownLabel == Stamp(bar.FrameAt(s + 30)));

        // Dragging the start handle.
        var log = new List<string>();
        bar.DragStarted += (_, _) => log.Add("start");
        bar.ValueChanging += (_, f) => log.Add($"to {f}");
        bar.DragCompleted += (_, f) => log.Add($"done {f}");
        bar.DragCancelled += (_, f) => log.Add($"cancel {f}");
        bar.LoopChanged += (_, r) => log.Add($"loop {r.Start}-{r.End}");
        bar.Value = 500;
        bar.PointerDown(s - 6);
        Check("a press in the zone grabs the handle, not the thumb", bar.DraggedHandle == LoopHandle.Start && bar.IsDragging);
        Check("the handle does not jump to the pointer; the position goes to the handle's frame", bar.Loop!.Start == 3600 && bar.Value == 3600);
        bar.PointerMove(X(4500) - 6);
        Check("the handle follows the pointer, to the nearest frame", bar.Loop!.Start == 4500 && bar.Loop.End == 8100 && bar.Value == 4500, bar.Loop);
        Check("label and cursor while dragging", bar.ShownLabel == Stamp(4500) && bar.Cursor == Cursors.SizeWE);
        bar.Loop = none;
        bar.Value = 7;
        Check("range and position from outside are ignored while a handle is dragged", bar.Loop!.Start == 4500 && bar.Value == 4500);
        bar.PointerMove(X(4500) + 0.4 * (X(4501) - X(4500)) - 6);
        Check("less than half a frame: nothing moves, nothing is raised", bar.Loop!.Start == 4500 && log.Count == 4, string.Join(" | ", log));
        bar.PointerMove(e + 300);
        Check("limit: the start stops one frame before the end", bar.Loop!.Start == 8099 && bar.Value == 8099);
        bar.PointerMove(-500);
        Check("limit: down to frame 0", bar.Loop!.Start == 0 && bar.Value == 0);
        bar.PointerMove(X(2000) - 6);
        bar.PointerUp();
        Check("release: the position stays on the handle's frame", bar.Value == 2000 && bar.DraggedHandle == LoopHandle.None && bar.Loop is { Start: 2000, End: 8100, IsOn: true });
        SameList("events of the drag", log, "start", "to 3600", "loop 4500-8100", "to 4500", "loop 8099-8100", "to 8099", "loop 0-8100", "to 0", "loop 2000-8100", "to 2000", "done 2000");

        // Dragging the end handle, and Esc.
        bar.Value = 300;
        log.Clear();
        bar.PointerDown(e + 3);
        bar.PointerMove(X(12000) + 3);
        Check("the end handle", bar.DraggedHandle == LoopHandle.End && bar.Loop is { Start: 2000, End: 12000 } && bar.Value == 12000);
        bar.PointerMove(-100);
        Check("limit: the end stops one frame after the start", bar.Loop is { Start: 2000, End: 2001 } && bar.Value == 2001);
        bar.PointerMove(5000);
        Check("limit: up to the last frame", bar.Loop is { End: 17999 } && bar.Value == 17999);
        Check("Esc: handle and position go back", bar.CancelDrag() && bar.Loop is { Start: 2000, End: 8100, IsOn: true } && bar.Value == 300 && bar.DraggedHandle == LoopHandle.None);
        SameList("events of the cancelled drag", log, "start", "to 8100", "loop 2000-12000", "to 12000", "loop 2000-2001", "to 2001", "loop 2000-17999", "to 17999", "loop 2000-8100", "cancel 300");
        bar.PointerMove(null);

        // Every frame can be reached with a handle: the same mapping as the thumb.
        bar.Loop = none.SetStart(0).SetEnd(17999);
        bar.PointerDown(X(17999));
        bool exact = true;
        for (int frame = 17999; frame >= 1; frame -= 7)
        {
            bar.PointerMove(X(frame));
            exact &= bar.Loop!.End == frame && bar.Value == frame;
        }
        bar.PointerUp();
        Check("a handle lands on whole frames, the same ones as the thumb", exact);

        // Tint for the preview.
        bar.Loop = range;
        bar.LoopTint = ButtonTint.Danger;
        Drive.Pump();
        picture = Drive.Shot(bar, 1);
        Check("danger tint: band and brackets", Near(Drive.Pixel(picture, Px((s + e) / 2), 27), Over(Theme.Color("danger-tint"), bg)) && Near(Drive.Pixel(picture, Px(s) - 2, 32), Theme.Color("danger")), Drive.Pixel(picture, Px(s) - 2, 32));
        bar.LoopTint = ButtonTint.Success;
        Drive.Pump();
        picture = Drive.Shot(bar, 1);
        Check("success tint: band and brackets", Near(Drive.Pixel(picture, Px((s + e) / 2), 27), Over(Theme.Color("success-tint"), bg)) && Near(Drive.Pixel(picture, Px(s) - 2, 32), Theme.Color("success")), Drive.Pixel(picture, Px(s) - 2, 32));
        bar.LoopTint = ButtonTint.None;

        // Another video, no video.
        bar.PointerDown(s);
        bar.FrameCount = 100;
        Check("another video ends a drag", !bar.IsDragging && bar.DraggedHandle == LoopHandle.None);
        bar.IsEnabled = false;
        Check("disabled: no band, no handles", bar.BandBounds.IsEmpty && bar.HandleBounds.IsEmpty);
        window.Close();

        // In the bar: the range belongs to the open video and to the Clip options switch.
        var whole = Shots.Bar(b => b.Loop = range);
        var host = Drive.Host(whole, 1000, BarHeight);
        Check("the bar hands the range to the timeline", whole.Timeline.Loop == range && whole.LoopRangeButton.IsOn);
        var told = new List<LoopRange>();
        whole.Timeline.LoopChanged += (_, r) => told.Add(r);
        whole.Timeline.PointerDown(whole.Timeline.PositionOf(3600));
        whole.Timeline.PointerMove(whole.Timeline.PositionOf(4000));
        Check("while a handle is dragged the bar knows the newest range", whole.Loop is { Start: 4000, End: 8100 } && told.Count == 1 && whole.Timeline.Value == 4000);
        whole.Timeline.PointerUp();
        whole.Parts = BarParts.Default with { ClipOptions = false };
        host.UpdateLayout();
        Check("Clip options off: band and handles are never shown", whole.Timeline.Loop is null && whole.Timeline.BandBounds.IsEmpty && whole.Timeline.HandleBounds.IsEmpty && !whole.LoopRangeButton.IsVisible && !whole.SaveClipButton.IsVisible);
        whole.Parts = BarParts.Default;
        Check("switched on again: the range the window gave is shown", whole.Timeline.Loop is { Start: 4000 });
        whole.SetVideo(Dummy.Video);
        Check("another video: band and handles vanish", whole.Loop is null && whole.Timeline.Loop is null && whole.Timeline.HandleBounds.IsEmpty && !whole.LoopRangeButton.IsOn);
        host.Close();

        static bool Close(Rect a, Rect b) => !a.IsEmpty && Math.Abs(a.X - b.X) < 0.01 && Math.Abs(a.Y - b.Y) < 0.01 && Math.Abs(a.Width - b.Width) < 0.01 && Math.Abs(a.Height - b.Height) < 0.01;
    }

    // ---- volume ----

    private static void VolumeRules()
    {
        var volume = new VolumeControl();
        int changes = 0;
        volume.VolumeChanged += (_, _) => changes++;
        Drive.Picture(volume, 200, 40);
        void Icon(double value, bool muted, string icon)
        {
            (volume.Volume, volume.IsMuted) = (value, muted);
            Same($"icon at {value} muted={muted}", volume.MuteButton.Icon, icon);
        }
        Icon(1, false, "speaker-high");
        Icon(0.5, false, "speaker-high");
        Icon(0.49, false, "speaker-low");
        Icon(0.01, false, "speaker-low");
        Same("tooltip with sound on", volume.MuteButton.Label, "Mute");
        Icon(0, false, "speaker-muted");
        Same("tooltip at 0 %", volume.MuteButton.Label, "Unmute");
        Icon(0.8, true, "speaker-muted");
        Same("tooltip when muted", volume.MuteButton.Label, "Unmute");
        Same("setting by code raises nothing", changes, 0);
        Same("muting keeps the slider", volume.Slider.Value, 0.8);
        volume.Step(-1);
        Check("lowering keeps it muted", volume.IsMuted && volume.Volume == 0.75, volume.Volume);
        volume.Step(1);
        Check("raising unmutes", !volume.IsMuted && volume.Volume == 0.8, volume.Volume);
        volume.ToggleMute();
        Check("mute", volume.IsMuted && volume.Volume == 0.8);
        volume.ToggleMute();
        Check("unmute", !volume.IsMuted && volume.Volume == 0.8);
        volume.Volume = 0;
        volume.ToggleMute();
        Check("unmuting from 0 gives 50 %", !volume.IsMuted && volume.Volume == 0.5);
        volume.Slider.PointerDown(6);
        Same("left end = 0", volume.Volume, 0.0);
        volume.Slider.PointerMove(82);
        Same("right end = 100 %", volume.Volume, 1.0);
        volume.Slider.PointerMove(44);
        Same("middle = 50 %", volume.Volume, 0.5);
        Same("tooltip text, with a no-break space before the per cent sign", Tip.GetText(volume.Slider), "Volume 50\u00A0%");
        volume.Slider.PointerUp();
        volume.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, 120) { RoutedEvent = UIElement.MouseWheelEvent });
        Same("wheel up", volume.Volume, 0.55);

        // The narrow bar drops the slider: Mute stays, wheel and keys still work.
        Check("with the slider: 124 wide", volume.ShowsSlider && volume.DesiredSize.Width == 124, volume.DesiredSize.Width);
        volume.ShowsSlider = false;
        Drive.Picture(volume, 200, 40);
        Check("without the slider: 32 wide", volume.DesiredSize.Width == 32 && volume.Slider.Visibility == Visibility.Collapsed, volume.DesiredSize.Width);
        volume.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, 0, 120) { RoutedEvent = UIElement.MouseWheelEvent });
        volume.Step(1);
        Same("wheel and keys still change the volume", volume.Volume, 0.65);
        volume.ShowsSlider = true;

        volume.HasSound = false;
        Check("no sound: disabled", !volume.Slider.IsEnabled && !volume.MuteButton.IsEnabled);
        Same("no sound: tooltip", volume.MuteButton.Label, "This video has no sound");
    }

    // ---- stamp ----

    private static async Task Readout()
    {
        var readout = new PositionReadout { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var window = Drive.Host(readout, 500, 100);
        window.Activate();
        Same("no video", readout.Label, "m––s––f–––");
        Same("no video: the box keeps the width of a stamp", readout.BoxWidth, 102.0);
        Check("no video: the dashes fit into it", readout.Button.DesiredSize.Width <= 102.5 && readout.LabelElement.TextWidth is > 86 and < 102, $"{readout.Button.DesiredSize.Width} {readout.LabelElement.TextWidth}");
        readout.OpenJumpBox();
        Check("no video: no jump box", !readout.IsJumpBoxOpen);
        var video = FrameTimeline.ConstantRate(17471, 60, 1); // ends at m04s51f010
        readout.Timeline = video;
        window.UpdateLayout();
        double width = readout.Button.ActualWidth;
        Same("height 32", readout.Button.ActualHeight, 32.0);
        Same("total", readout.TotalElement.Text, "/ m04s51f010");
        Same("box without the total", readout.BoxWidth, 102.0);
        Check("with the total it is as wide as the rule is told", readout.BoxWidth + readout.TotalExtra - width is >= -0.5 and < 2, $"{width}, told {readout.BoxWidth} + {readout.TotalExtra}");
        Check("the total stands 6 after the stamp", Math.Abs(readout.TotalElement.TranslatePoint(new Point(0, 0), readout).X - readout.LabelElement.TranslatePoint(new Point(readout.LabelElement.ActualWidth, 0), readout).X - 6) <= 0.5);
        Check("stamp in text, total in text-muted", IsToken(readout.Button.Foreground, "text") && IsToken(System.Windows.Documents.TextElement.GetForeground(readout.TotalElement), "text-muted"));
        readout.ShowsTotal = false;
        window.UpdateLayout();
        Check("without the total: 102", Math.Abs(readout.Button.ActualWidth - 102) <= 0.5, readout.Button.ActualWidth);
        readout.ShowsTotal = true;
        window.UpdateLayout();
        readout.Frame = 8077;
        Same("label", readout.Label, "m02s14f037");
        Check("tooltip and key", Tip.GetText(readout.Button) == "Jump to position" && Tip.GetAction(readout.Button) == PlayerAction.JumpToPosition);

        int layouts = 0;
        await Task.Delay(50);
        void Count(object? s, EventArgs e) => layouts++;
        readout.LayoutUpdated += Count;
        for (int f = 0; f < 17471; f += 10) readout.Frame = f;
        Drive.Pump();
        readout.LayoutUpdated -= Count;
        Same("1,748 changes cause no layout", layouts, 0);
        Same("width never changes", readout.Button.ActualWidth, width);

        // Switched off (collapsed by the bar): nothing is drawn for it, but it knows the position.
        readout.Visibility = Visibility.Collapsed;
        readout.Frame = 8077;
        Check("hidden: the text is not redrawn, the position is known", readout.LabelElement.Text != "m02s14f037" && readout.Label == "m02s14f037", readout.LabelElement.Text);
        readout.Visibility = Visibility.Visible;
        Same("shown again: the frame it missed", readout.LabelElement.Text, "m02s14f037");

        var log = new List<string>();
        readout.JumpOpened += (_, _) => log.Add("open");
        readout.JumpRequested += (_, f) => log.Add($"jump {f}");
        readout.JumpClosed += (_, _) => log.Add("close");
        Drive.Click(readout.Button);
        Check("a click opens the box", readout.IsJumpBoxOpen);
        Same("filled with the position", readout.JumpBox.Text, "m02s14f037");
        Same("all selected", readout.JumpBox.SelectedText, "m02s14f037");
        Check("focus is in the box", readout.JumpBox.IsKeyboardFocused);
        var field = (FrameworkElement)readout.JumpBox.Parent;
        Check("same place and size", Math.Abs(field.ActualWidth - width) < 0.01 && field.ActualHeight == 32 && field.TranslatePoint(new Point(0, 0), readout) == new Point(0, 0), $"{field.ActualWidth} x {field.ActualHeight}");

        foreach (var (text, message) in new[]
        {
            ("", "Type a position like m02s14f037"), ("abc", "Type a position like m02s14f037"), ("14", "Type a position like m02s14f037"),
            ("f1s2", "Type a position like m02s14f037"), ("s60", "Seconds go from 00 to 59"), ("h0m60", "Minutes go from 00 to 59"),
            ("s14f60", "Second 14 has frames 000 to 059"), ("m4s51f11", "Second 51 has frames 000 to 010"),
            ("m75", "The video ends at m04s51f010"), ("m4s52", "The video ends at m04s51f010"),
        })
        {
            readout.JumpBox.Text = text;
            Drive.Key(readout.JumpBox, Key.Enter);
            Same($"'{text}' is refused", readout.Error, message);
            Check($"'{text}': stays open, text kept, not moved", readout.IsJumpBoxOpen && readout.JumpBox.Text == text && readout.Frame == 8077 && !log.Any(l => l.StartsWith("jump")));
        }
        Same("text selected after an error", readout.JumpBox.SelectedText, "m4s52");
        Drive.Key(readout.JumpBox, Key.D1);
        Check("the next key clears the error", readout.Error is null);
        Drive.Key(readout.JumpBox, Key.Escape);
        Check("Esc closes", !readout.IsJumpBoxOpen);
        SameList("events", log, "open", "close");

        foreach (var (text, frame) in new[] { ("m2s14f37", 8077), ("s14", 840), ("M 2 S 14 F 37", 8077), ("h0m2s14f037", 8077), ("f59", 59), ("m4s51f10", 17470) })
        {
            log.Clear();
            readout.OpenJumpBox();
            readout.JumpBox.Text = text;
            Drive.Key(readout.JumpBox, Key.Enter);
            SameList($"'{text}' jumps", log, "open", $"jump {frame}", "close");
        }
        readout.OpenJumpBox();
        Drive.Key(readout.JumpBox, Key.Tab);
        Check("Tab closes", !readout.IsJumpBoxOpen);
        readout.OpenJumpBox();
        window.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseDownEvent });
        Check("a click elsewhere closes", !readout.IsJumpBoxOpen);

        // The preview's tints.
        readout.Tint = ButtonTint.Danger;
        Drive.Pump();
        var picture = Drive.Shot(readout);
        Check("danger tint: fill over the box, text in danger", Near(Drive.Pixel(picture, 4, 16), Over(Theme.Color("danger-tint"), Theme.Color("bg"))) && IsToken(readout.Button.Foreground, "danger")
            && IsToken(System.Windows.Documents.TextElement.GetForeground(readout.TotalElement), "danger"), Drive.Pixel(picture, 4, 16));
        readout.Tint = ButtonTint.Success;
        Drive.Pump();
        picture = Drive.Shot(readout);
        Check("success tint", Near(Drive.Pixel(picture, 4, 16), Over(Theme.Color("success-tint"), Theme.Color("bg"))) && IsToken(readout.Button.Foreground, "success"), Drive.Pixel(picture, 4, 16));
        readout.Tint = ButtonTint.None;
        Drive.Pump();
        Check("no tint: no fill, the usual colours", Drive.Pixel(Drive.Shot(readout), 4, 16) == Name(Theme.Color("bg")) && IsToken(readout.Button.Foreground, "text"));

        readout.Timeline = FrameTimeline.ConstantRate(3700 * 24, 24, 1);
        window.UpdateLayout();
        Check("over an hour: 128 wide, with hours", readout.BoxWidth == 128 && readout.Button.ActualWidth > width && readout.TotalElement.Text == "/ h01m01s39f023", $"{readout.BoxWidth} {readout.TotalElement.Text}");
        window.Close();

        // In the bar: steady while the position runs, and there for typing when it is switched off.
        var bar = Shots.Bar(b => b.Parts = AllParts);
        window = Drive.Host(bar, 1280, BarHeight);
        window.Activate();
        double scale = VisualTreeHelper.GetDpi(bar).DpiScaleX;
        string Places() => string.Join(" ", Enum.GetValues<BarItem>().Select(i => bar.Element(i).IsVisible ? $"{bar.Element(i).TranslatePoint(new Point(0, 0), bar).X}+{bar.Element(i).ActualWidth}" : "-"));
        string before = Places();
        layouts = 0;
        await Task.Delay(50);
        bar.LayoutUpdated += Count;
        for (int f = 0; f < 18000; f += 7) bar.SetFrame(f);
        Drive.Pump();
        bar.LayoutUpdated -= Count;
        Same("a sweep over the whole video causes no layout of the bar", layouts, 0);
        Same("and moves or resizes nothing in the button row", Places(), before);

        bar.Parts = BarParts.Default;
        window.UpdateLayout();
        Check("stamp switched off: not on the bar", !bar.Readout.IsVisible && AgainstRule(bar, BarLayout.For(BarParts.Default), bar.ActualWidth, scale) is null);
        bar.SetFrame(8077);
        var opened = new List<string>();
        bar.Readout.JumpOpened += (_, _) => opened.Add($"open, stamp visible: {bar.Readout.IsVisible}");
        bar.OpenJumpBox();
        Drive.Pump();
        Check("the Jump key: the stamp appears for the time of typing", bar.Readout.IsVisible && bar.Readout.IsJumpBoxOpen && bar.Readout.JumpBox.IsKeyboardFocused && bar.Readout.JumpBox.Text == "m02s14f037", bar.Readout.JumpBox.Text);
        Same("in its place by the rule, the rest where it was", AgainstRule(bar, BarLayout.For(BarParts.Default).With(BarItem.FrameStamp), bar.ActualWidth, scale), null);
        Drive.Key(bar.Readout.JumpBox, Key.Escape);
        window.UpdateLayout();
        Check("typing over: the stamp is gone again", !bar.Readout.IsVisible && !bar.Readout.IsJumpBoxOpen && AgainstRule(bar, BarLayout.For(BarParts.Default), bar.ActualWidth, scale) is null);
        window.Width = 640;
        window.UpdateLayout();
        Check("narrow bar: the slider is there", bar.Volume.ShowsSlider);
        bar.OpenJumpBox();
        Drive.Pump();
        Check("narrow bar: the slider gives way while a position is typed", bar.Readout.IsVisible && !bar.Volume.ShowsSlider && AgainstRule(bar, BarLayout.For(BarParts.Default).With(BarItem.FrameStamp), bar.ActualWidth, scale) is null,
            AgainstRule(bar, BarLayout.For(BarParts.Default).With(BarItem.FrameStamp), bar.ActualWidth, scale));
        bar.Readout.JumpBox.Text = "s14";
        var jumps = new List<int>();
        bar.Readout.JumpRequested += (_, f) => jumps.Add(f);
        Drive.Key(bar.Readout.JumpBox, Key.Enter);
        window.UpdateLayout();
        Check("Enter jumps; the stamp goes, the slider is back", jumps.SequenceEqual([840]) && !bar.Readout.IsVisible && bar.Volume.ShowsSlider);
        SameList("JumpOpened comes when the stamp is already there", opened, "open, stamp visible: True", "open, stamp visible: True");
        window.Close();
    }

    // ---- clip progress ----

    private static async Task ClipRules()
    {
        var bar = Shots.Bar(b => b.Loop = LoopRange.None(18000).Toggle(100));
        var window = Drive.Host(bar, 1000, BarHeight);
        var clip = bar.SaveClipButton;
        var log = new List<string>();
        bar.SaveClipClicked += (_, _) => log.Add("save");
        bar.CancelClipClicked += (_, _) => log.Add("cancel");
        Check("ready", clip is { IsEnabled: true, Label: "Save clip", Icon: "save-clip", IsSaving: false, ShownPercent: -1, Action: PlayerAction.SaveClip } && clip.RingBounds.IsEmpty);
        Drive.Click(clip);

        bar.ClipProgress = 0;
        Check("saving: ring instead of the icon, a click cancels", clip is { IsSaving: true, Icon: null, IsEnabled: true, Label: "Cancel saving (0\u00A0%)", ShownPercent: 0 } && bar.ClipProgress == 0, clip.Label);
        Check("the Save clip key does nothing while a clip is being saved: no key in the tooltip", clip.Action is null);
        Check("ring: centre of the button, radius 9, line 2", clip.RingBounds == new Rect(6, 6, 20, 20), clip.RingBounds);
        Drive.Click(clip);
        SameList("click when ready starts, click on the ring cancels", log, "save", "cancel");

        // At most four drawings a second, and only when the whole per cent changes.
        int drawn = clip.Drawings, told = 0;
        clip.PercentShown += (_, _) => told++;
        for (int i = 1; i <= 40; i++) bar.ClipProgress = i / 100.0;
        Check("40 values in one go: nothing drawn yet", clip.Drawings == drawn && clip.ShownPercent == 0 && clip.Percent == 40, clip.Drawings - drawn);
        var clock = Stopwatch.StartNew();
        Check("then the newest value", await Drive.Until(() => clip.ShownPercent == 40, 1000));
        Check("a quarter of a second after the last drawing, drawn once", clock.ElapsedMilliseconds is > 150 and < 400 && clip.Drawings == drawn + 1 && told == 1, $"{clock.ElapsedMilliseconds} ms, {clip.Drawings - drawn} drawings");
        Same("tooltip with the per cent, a no-break space before the sign", clip.Label, "Cancel saving (40\u00A0%)");
        await Task.Delay(300);
        bar.ClipProgress = 0.409;
        Check("the same whole per cent: no drawing", clip.Drawings == drawn + 1);
        bar.ClipProgress = 0.42;
        Check("the next per cent after a pause: at once", clip.ShownPercent == 42 && clip.Drawings == drawn + 2 && clip.Label == "Cancel saving (42\u00A0%)");
        clock.Restart();
        int before = clip.Drawings;
        while (clock.ElapsedMilliseconds < 1000)
        {
            bar.ClipProgress = 0.42 + clock.ElapsedMilliseconds / 1000.0 * 0.4;
            await Task.Delay(5);
        }
        Check("a second of steady progress: four or five drawings", clip.Drawings - before is 3 or 4 or 5, clip.Drawings - before);

        // The picture of the ring.
        bar.ClipProgress = null;
        bar.ClipProgress = 0.42;
        Drive.Pump();
        var picture = Drive.Shot(clip);
        string text = Name(Theme.Color("text")), track = Name(Theme.Color("track"));
        Check("42 %: done share from 12 o'clock clockwise in text, the rest in track", Drive.Pixel(picture, 24, 16) == text && Drive.Pixel(picture, 16, 24) == track && Drive.Pixel(picture, 7, 16) == track
            && Drive.Pixel(picture, 22, 9) == text, $"{Drive.Pixel(picture, 24, 16)} {Drive.Pixel(picture, 16, 24)} {Drive.Pixel(picture, 7, 16)}");
        Check("the stop square in the middle, bg around it", Drive.Pixel(picture, 16, 16) == text && Drive.Pixel(picture, 11, 16) == Name(Theme.Color("bg")), Drive.Pixel(picture, 16, 16));
        bar.ClipProgress = null;
        bar.ClipProgress = 0.8;
        Drive.Pump();
        picture = Drive.Shot(clip);
        Check("80 %: three quarters done", Drive.Pixel(picture, 16, 24) == text && Drive.Pixel(picture, 7, 16) == text && Drive.Pixel(picture, 9, 9) == track, Drive.Pixel(picture, 7, 16));
        bar.ClipProgress = null;
        bar.ClipProgress = 1;
        Drive.Pump();
        Check("100 %: the full circle", Drive.Pixel(Drive.Shot(clip), 9, 9) == text && clip.Label == "Cancel saving (100\u00A0%)");
        bar.ClipProgress = null;
        bar.ClipProgress = 7;
        Check("values outside 0 to 1 are limited", bar.ClipProgress == 1);

        // The range may go while saving: the button still cancels.
        bar.Loop = bar.Loop!.Toggle(0);
        Check("range switched off while saving: still the ring", clip is { IsEnabled: true, IsSaving: true });
        bar.Loop = bar.Loop!.Toggle(0);

        // Done.
        clock.Restart();
        bar.ShowClipSaved();
        Check("saved: the ring goes, a tick shows", clip is { IsSaving: false, IsFlashing: true, FlashIcon: "check", Icon: "save-clip", Label: "Save clip", ShownPercent: -1, Action: PlayerAction.SaveClip } && clip.RingBounds.IsEmpty && bar.ClipProgress is null);
        await Drive.Until(() => !clip.IsFlashing);
        Check("tick for 1.2 s", clock.ElapsedMilliseconds is > 1150 and < 1500, clock.ElapsedMilliseconds);

        // Cancelled or failed: the window just takes the progress away.
        bar.ClipProgress = 0.5;
        bar.ClipProgress = null;
        Check("progress taken away: the scissors are back at once", clip is { IsSaving: false, Icon: "save-clip", IsFlashing: false, Label: "Save clip" });
        log.Clear();
        Drive.Click(clip);
        SameList("and a click starts again", log, "save");
        window.Close();
    }

    // ---- preview ----

    private static void PreviewRules()
    {
        var bar = ControlsBar.CreatePreview();
        var window = Drive.Host(new Border { Child = bar, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top }, 1000, 200);
        window.Activate();
        double scale = VisualTreeHelper.GetDpi(bar).DpiScaleX;
        Check("laid out 880 wide, 96 high", bar is { IsPreview: true, ActualWidth: 880, ActualHeight: 96 } && ControlsBar.PreviewWidth == 880, bar.ActualWidth);
        Same("another width when asked", ControlsBar.CreatePreview(700).Width, 700.0);

        // A picture, not a control.
        Check("not clickable", !bar.IsHitTestVisible && !IsInside(window.InputHitTest(new Point(440, 68)) as DependencyObject, bar) && !IsInside(window.InputHitTest(new Point(300, 32)) as DependencyObject, bar));
        var focusable = Drive.Find<UIElement>(bar).Where(e => e.Focusable && e.IsVisible).Select(e => e.GetType().Name).ToList();
        Check("nothing in it can take the focus", focusable.Count == 0, string.Join(" ", focusable));
        foreach (var element in Drive.Find<UIElement>(bar)) element.Focus();
        bar.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        Check("and nothing does", !bar.IsKeyboardFocusWithin);
        Same("no tab stops", bar.TabStops.Count(e => e.Focusable), 0);
        var peer = UIElementAutomationPeer.CreatePeerForElement(bar);
        Check("hidden from screen readers", peer.GetChildren() is null or { Count: 0 } && !peer.IsControlElement() && !peer.IsContentElement());
        bar.IsFullscreen = true;
        Check("current theme, never the dark scope", !bar.Resources.MergedDictionaries.Contains(Theme.DarkResources));
        bar.IsFullscreen = false;

        // The sample state (DESIGN.md 6.6).
        bar.ShowPreview(BarLayout.Preview(AllParts, null));
        window.UpdateLayout();
        Check("sample: stamp m00s10f100", bar.Readout.Label == "m00s10f100" && bar.Readout.LabelElement.Text == "m00s10f100", bar.Readout.Label);
        Same("sample: total", bar.Readout.TotalElement.Text, "/ m00s42f000");
        Check("sample: clocks 0:10 and −0:32", bar.RunningTime.Text == "0:10" && bar.TimeLeft.Text == "−0:32", $"{bar.RunningTime.Text} {bar.TimeLeft.Text}");
        double track = bar.Timeline.ActualWidth - 6;
        Check("sample: thumb at 24 % of the track", Math.Abs((bar.Timeline.PositionOf(bar.Timeline.Value) - 3) / track - 0.24) < 1e-9, (bar.Timeline.PositionOf(bar.Timeline.Value) - 3) / track);
        Check("sample: paused, not liked", bar.PlayPauseButton.Icon == "play" && !bar.IsPlaying && !bar.LikeButton.IsIconFilled);
        Check("sample: volume 65 %", Math.Abs(bar.Volume.Volume - 0.65) < 1e-9 && !bar.Volume.IsMuted && bar.Volume.MuteButton.Icon == "speaker-high" && Tip.GetText(bar.Volume.Slider) == "Volume 65\u00A0%");
        Check("sample: Repeat whole list", bar.Repeat == RepeatMode.All && bar.RepeatButton.Icon == "repeat" && IsToken(IconBrush(bar.RepeatButton), "text"));
        var loop = bar.Timeline.Loop!;
        Check("sample: a loop range on from 20 % to 45 %", loop.IsOn && Math.Abs((bar.Timeline.PositionOf(loop.Start) - 3) / track - 0.2) < 1e-9 && Math.Abs((bar.Timeline.PositionOf(loop.End) - 3) / track - 0.45) < 1e-9 && bar.LoopRangeButton.IsOn, loop);
        Check("sample: nothing in the row is disabled", Drive.Find<IconButton>(bar).All(b => b.IsEnabled) && bar.Readout.Button.IsEnabled && bar.Timeline.IsEnabled);

        // Every setup, with the pointer on no line and on each of the four.
        foreach (var parts in EverySetup)
        {
            string? wrong = null;
            foreach (var hovered in new BarPart?[] { null, BarPart.FrameScrubbing, BarPart.FrameStamp, BarPart.PanAndZoom, BarPart.ClipOptions })
            {
                var preview = BarLayout.Preview(parts, hovered);
                bar.ShowPreview(preview);
                window.UpdateLayout();
                var tint = preview.Tint switch { BarTint.Removed => ButtonTint.Danger, BarTint.Added => ButtonTint.Success, _ => ButtonTint.None };
                string on = $"pointer on {hovered?.ToString() ?? "nothing"}: ";
                wrong ??= AgainstRule(bar, preview.Layout, 880, scale) is { } rule ? on + rule : null;
                foreach (var item in Enum.GetValues<BarItem>())
                {
                    var want = preview.Tinted.Contains(item) ? tint : ButtonTint.None;
                    var got = bar.Element(item) switch { KitButton button => button.Tint, PositionReadout stamp => stamp.Tint, _ => ButtonTint.None };
                    if (got != want) wrong ??= $"{on}{item} is tinted {got}, expected {want}";
                }
                var band = preview.Tinted.Contains(BarItem.LoopRange) ? tint : ButtonTint.None;
                if (bar.Timeline.LoopTint != band) wrong ??= $"{on}the loop band is tinted {bar.Timeline.LoopTint}, expected {band}";
                if (bar.Timeline.Loop is null == preview.Layout.Has(BarItem.LoopRange)) wrong ??= $"{on}loop band shown = {bar.Timeline.Loop != null}";
            }
            Check($"preview, {Setup(parts)}: layout by the rule at 880, the right parts tinted, for the pointer on nothing and on each line", wrong is null, wrong);
        }

        // What the tints look like.
        Color bg = Theme.Color("bg");
        string At(BitmapSource shot, FrameworkElement element, double dx, double dy)
        {
            var at = element.TranslatePoint(new Point(dx, dy), bar);
            return Drive.Pixel(shot, (int)Math.Floor(at.X + 0.5), (int)Math.Floor(at.Y + 0.5));
        }
        BitmapSource Shoot(BarParts parts, BarPart? hovered)
        {
            bar.ShowPreview(BarLayout.Preview(parts, hovered));
            window.UpdateLayout();
            Drive.Pump();
            return Drive.Shot(bar);
        }
        var shot = Shoot(AllParts, BarPart.PanAndZoom);
        Check("on + pointer: Reset pan and Reset zoom in danger", Near(At(shot, bar.ResetPanButton, 3, 16), Over(Theme.Color("danger-tint"), bg)) && Near(At(shot, bar.ResetZoomButton, 29, 16), Over(Theme.Color("danger-tint"), bg))
            && IsToken(IconBrush(bar.ResetPanButton), "danger") && IsToken(IconBrush(bar.ResetZoomButton), "danger"), At(shot, bar.ResetPanButton, 3, 16));
        Check("the fill covers the 32 x 32 with round corners", Near(At(shot, bar.ResetPanButton, 16, 1), Over(Theme.Color("danger-tint"), bg)) && At(shot, bar.ResetPanButton, 0, 0) == Name(bg) && At(shot, bar.ResetPanButton, -2, 16) == Name(bg));
        Check("its neighbours are not tinted", At(shot, bar.RotateButton, 3, 16) == Name(bg) && At(shot, bar.FullscreenButton, 3, 16) == Name(bg) && IsToken(IconBrush(bar.RotateButton), "text"));
        shot = Shoot(AllParts with { PanAndZoom = false }, BarPart.PanAndZoom);
        Check("off + pointer: laid out as if on, the two in success", bar.ResetPanButton.IsVisible && Near(At(shot, bar.ResetPanButton, 3, 16), Over(Theme.Color("success-tint"), bg)) && IsToken(IconBrush(bar.ResetZoomButton), "success"), At(shot, bar.ResetPanButton, 3, 16));
        shot = Shoot(AllParts with { PanAndZoom = false }, null);
        Check("off, no pointer: the bar without them, closed up", !bar.ResetPanButton.IsVisible && !bar.ResetZoomButton.IsVisible && bar.FullscreenButton.TranslatePoint(new Point(0, 0), bar).X - bar.RotateButton.TranslatePoint(new Point(32, 0), bar).X == 4);

        shot = Shoot(AllParts, BarPart.ClipOptions);
        var timeline = bar.Timeline;
        double start = timeline.PositionOf(loop.Start), end = timeline.PositionOf(loop.End);
        Check("Clip options on + pointer: both buttons, the band and its handles in danger", Near(At(shot, bar.LoopRangeButton, 3, 16), Over(Theme.Color("danger-tint"), bg)) && Near(At(shot, bar.SaveClipButton, 3, 16), Over(Theme.Color("danger-tint"), bg))
            && IsToken(IconBrush(bar.LoopRangeButton), "danger") && Near(At(shot, timeline, start + 40, 27), Over(Theme.Color("danger-tint"), bg)) && Near(At(shot, timeline, start - 2, 32), Theme.Color("danger"))
            && Near(At(shot, timeline, end + 1, 32), Theme.Color("danger")), $"{At(shot, bar.LoopRangeButton, 3, 16)} {At(shot, timeline, start + 40, 27)} {At(shot, timeline, start - 2, 32)}");
        shot = Shoot(AllParts with { ClipOptions = false }, BarPart.ClipOptions);
        Check("Clip options off + pointer: all of it in success", bar.LoopRangeButton.IsVisible && Near(At(shot, bar.SaveClipButton, 3, 16), Over(Theme.Color("success-tint"), bg)) && Near(At(shot, timeline, start + 40, 27), Over(Theme.Color("success-tint"), bg))
            && Near(At(shot, timeline, start - 2, 32), Theme.Color("success")), At(shot, timeline, start + 40, 27));
        shot = Shoot(AllParts with { ClipOptions = false }, null);
        Check("Clip options off: no buttons, no band, no handles", !bar.LoopRangeButton.IsVisible && !bar.SaveClipButton.IsVisible && At(shot, timeline, start + 40, 27) == Name(bg) && At(shot, timeline, start - 2, 27) == Name(bg));
        shot = Shoot(AllParts, null);
        Check("no pointer: the band in accent-tint, the handles in accent", Near(At(shot, timeline, start + 40, 27), Over(Theme.Color("accent-tint"), bg)) && Near(At(shot, timeline, start - 2, 32), Theme.Color("accent")));

        shot = Shoot(AllParts, BarPart.FrameStamp);
        Check("Frame stamp on + pointer: the stamp box in danger", Near(At(shot, bar.Readout, 4, 16), Over(Theme.Color("danger-tint"), bg)) && IsToken(bar.Readout.Button.Foreground, "danger") && bar.Readout.Tint == ButtonTint.Danger, At(shot, bar.Readout, 4, 16));
        shot = Shoot(AllParts, BarPart.FrameScrubbing);
        Check("Frame scrubbing on + pointer, stamp on: the stamp box in danger", bar.Readout.Tint == ButtonTint.Danger && Near(At(shot, bar.Readout, 4, 16), Over(Theme.Color("danger-tint"), bg)));
        shot = Shoot(BarParts.Default, BarPart.FrameStamp);
        Check("Frame stamp off + pointer: the stamp appears in success", bar.Readout.IsVisible && bar.Readout.Tint == ButtonTint.Success && Near(At(shot, bar.Readout, 4, 16), Over(Theme.Color("success-tint"), bg)) && bar.Readout.LabelElement.Text == "m00s10f100", At(shot, bar.Readout, 4, 16));
        shot = Shoot(BarParts.Default, BarPart.FrameScrubbing);
        Check("Frame scrubbing on + pointer, stamp off: nothing is tinted", !bar.Readout.IsVisible && Enum.GetValues<BarItem>().All(i => bar.Element(i) is not KitButton { Tint: not ButtonTint.None }));
        shot = Shoot(BarParts.Default, null);
        Check("and back: no tint left anywhere", bar.Readout.Tint == ButtonTint.None && bar.Timeline.LoopTint == ButtonTint.None && Drive.Find<KitButton>(bar).All(b => b.Tint == ButtonTint.None));

        // At once, also with motion switched on.
        Motion.Override = true;
        bar.ShowPreview(BarLayout.Preview(AllParts, BarPart.PanAndZoom));
        window.UpdateLayout();
        var fill = Drive.Find<StateFill>(bar.ResetPanButton).First();
        Check("with motion on the change is still instant", fill.Background is SolidColorBrush { Color: var c } && c == Theme.Color("danger-tint") && fill.Opacity == 1 && bar.ResetPanButton.Opacity == 1 && IsToken(IconBrush(bar.ResetPanButton), "danger"));
        Motion.Override = false;

        // The real bar can show a preview too, and takes the parts of the settings.
        window.Close();
        var real = Shots.Bar(b => b.Parts = AllParts);
        window = Drive.Host(real, 1000, BarHeight);
        Check("the real bar is no preview", real is { IsPreview: false, IsHitTestVisible: true } && real.PlayPauseButton.Focusable && real.TabStops.Count() > 8);
        Check("and screen readers find its buttons", UIElementAutomationPeer.CreatePeerForElement(real).GetChildren() is { Count: > 10 }, UIElementAutomationPeer.CreatePeerForElement(real).GetChildren()?.Count);
        real.Parts = BarParts.Default with { PanAndZoom = false };
        window.UpdateLayout();
        Check("Parts: the switches of the settings, at once", !real.ResetPanButton.IsVisible && !real.Readout.IsVisible && real.Parts == BarParts.Default with { PanAndZoom = false } && AgainstRule(real, BarLayout.For(real.Parts), real.ActualWidth, scale) is null);
        window.Close();

        static bool IsInside(DependencyObject? element, DependencyObject root)
        {
            for (; element != null; element = VisualTreeHelper.GetParent(element)) if (element == root) return true;
            return false;
        }
    }

    // ---- looks ----

    /// <summary>Dark, light, and the dark scope of fullscreen in the light theme: the colours the bar really shows.</summary>
    private static void BarLooks()
    {
        void Look(string name, bool fullscreen, Func<string, Color> colour)
        {
            var bar = Shots.Bar(b =>
            {
                b.Parts = AllParts;
                b.IsFullscreen = fullscreen;
                b.Repeat = RepeatMode.Off;
                b.IsLiked = true;
                b.Loop = LoopRange.None(18000).SetStart(3600).SetEnd(8100);
                b.SetFrame(12000);
            });
            var picture = Drive.Picture(bar, 1000, BarHeight);
            string At(FrameworkElement element, double dx, double dy)
            {
                var at = element.TranslatePoint(new Point(dx, dy), bar);
                return Drive.Pixel(picture, (int)Math.Floor(at.X + 0.5), (int)Math.Floor(at.Y + 0.5));
            }
            var line = bar.Timeline;
            Color bg = colour("bg");
            Check($"{name}: stands on bg, no line on top", Drive.Pixel(picture, 2, 2) == Name(bg) && Drive.Pixel(picture, 500, 0) == Name(bg) && Drive.Pixel(picture, 998, 94) == Name(bg), Drive.Pixel(picture, 2, 2));
            Check($"{name}: thumb in text", At(line, line.PositionOf(12000), 32) == Name(colour("text")), At(line, line.PositionOf(12000), 32));
            Check($"{name}: track in track, played part in text-muted", Near(At(line, line.PositionOf(15000), 32), Over(colour("track"), bg)) && Near(At(line, line.PositionOf(1000), 32), Over(colour("text-muted"), bg)),
                $"{At(line, line.PositionOf(15000), 32)} {At(line, line.PositionOf(1000), 32)}");
            Check($"{name}: loop band in accent-tint, handles in accent", Near(At(line, line.PositionOf(5000), 27), Over(colour("accent-tint"), bg)) && Near(At(line, line.PositionOf(3600) - 2, 32), colour("accent")),
                $"{At(line, line.PositionOf(5000), 27)} {At(line, line.PositionOf(3600) - 2, 32)}");
            Check($"{name}: icon colours", IsColour(IconBrush(bar.RepeatButton), colour("text-disabled")) && IsColour(IconBrush(bar.LikeButton), colour("like")) && IsColour(IconBrush(bar.LoopRangeButton), colour("accent"))
                && IsColour(IconBrush(bar.PlayPauseButton), colour("text")) && IsColour(IconBrush(bar.PreviousButton), colour("text-disabled")));
            Check($"{name}: stamp in text, total in text-muted", IsColour(bar.Readout.Button.Foreground, colour("text")) && IsColour(System.Windows.Documents.TextElement.GetForeground(bar.Readout.TotalElement), colour("text-muted")));
            // The heart is filled in "like": its middle.
            Check($"{name}: the liked heart is filled", Near(At(bar.LikeButton, 16, 15), colour("like")), At(bar.LikeButton, 16, 15));
        }
        static bool IsColour(Brush? brush, Color colour) => brush is SolidColorBrush { Color: var c } && c == colour;

        foreach (var theme in BothThemes)
        {
            Theme.Apply(theme, Theme.DefaultAccent);
            Look(Id(theme), false, Theme.Color);
            Look($"{Id(theme)}, fullscreen (always dark)", true, DarkColour);
        }
        Check("light really differs from dark", Theme.Color("bg") != DarkColour("bg"));

        // Switching while it is shown: fullscreen in the light theme and back, and the theme under it.
        var live = Shots.Bar(b => { b.Parts = AllParts; b.SetFrame(12000); });
        var window = Drive.Host(live, 1000, BarHeight);
        string Corner() { Drive.Pump(); return Drive.Pixel(Drive.Shot(live), 3, 90); }
        string Thumb() => Drive.Pixel(Drive.Shot(live), (int)Math.Round(live.Timeline.TranslatePoint(new Point(live.Timeline.PositionOf(12000), 0), live).X), 32);
        Check("light: light bar", Corner() == Name(Theme.Color("bg")) && Thumb() == Name(Theme.Color("text")));
        live.IsFullscreen = true;
        Check("fullscreen: the bar turns dark at once, the thumb with it", Corner() == Name(DarkColour("bg")) && Thumb() == Name(DarkColour("text")), Corner());
        Theme.Apply(ThemeKind.Light, "sky");
        Check("another accent reaches the dark bar", Corner() == Name(DarkColour("bg")));
        live.IsFullscreen = false;
        Check("leaving: light again", Corner() == Name(Theme.Color("bg")) && Thumb() == Name(Theme.Color("text")), Corner());
        Theme.Apply(ThemeKind.Dark, Theme.DefaultAccent);
        Check("and it follows the theme", Corner() == Name(Theme.Color("bg")) && Thumb() == Name(Theme.Color("text")));
        window.Close();
    }

    // ---- notices ----

    private static async Task Notices()
    {
        var top = new TopBar { FileName = "4K120HDR.MOV" };
        var window = Drive.Host(top, 1000, Metrics.TopBarHeight);
        var view = top.Notices;
        int undone = 0;
        static string Told(Notice n) => FormattableString.Invariant($"{n.Text}/{n.Detail}/{n.Icon}/{n.ButtonText}/{n.Time?.TotalSeconds}");
        // N1 to N20 of DESIGN.md 3.14: text / detail / icon / button / seconds.
        SameList("N1 to N8", new[]
        {
            Notice.Saved("a.png", () => { }), Notice.Saved("a.png", () => { }, standardAndHdr: true), Notice.Saving(), Notice.SaveFailed("The disk is full.", null),
            Notice.SaveFailed("The folder is missing.", () => { }), Notice.RemovedFromLiked(() => { }), Notice.RemovedFromPlaylist(() => { }), Notice.PlaylistDeleted("Slow motion", () => { }),
            Notice.LeaveFullscreen(null), Notice.LeaveFullscreen("H"),
        }.Select(Told),
            "Frame saved/a.png/check-circle/Show/2.5", "Frame saved, standard and HDR/a.png/check-circle/Show/2.5", "Saving…////", "The frame could not be saved. The disk is full.//error//",
            "The frame could not be saved. The folder is missing.//error/Settings…/", "Removed from Liked///Undo/6", "Removed from playlist///Undo/6", "Playlist deleted/Slow motion//Undo/6",
            "Press Esc to leave fullscreen////2.5", "Press Esc to leave fullscreen, H for controls////2.5");
        SameList("N9 to N14", new[]
        {
            Notice.Subtitles(true), Notice.Subtitles(false), Notice.NoSubtitles(), Notice.SubtitleDelay(150), Notice.SubtitleDelay(-50), Notice.SubtitleDelay(0),
            Notice.Repeat(RepeatMode.Off), Notice.Repeat(RepeatMode.One), Notice.Repeat(RepeatMode.All), Notice.LoopStart("m00s10f100"), Notice.LoopEnd("m00s42f000"),
            Notice.LoopRange(true), Notice.LoopRange(false),
        }.Select(Told),
            "Subtitles on////1.5", "Subtitles off////1.5", "This video has no subtitles////2.5", "Subtitle delay/+150\u00A0ms///1.5", "Subtitle delay/−50\u00A0ms///1.5", "Subtitle delay/0\u00A0ms///1.5",
            "Repeat off////1.5", "Repeat one video////1.5", "Repeat whole list////1.5", "Loop start/m00s10f100///1.5", "Loop end/m00s42f000///1.5", "Loop range on////1.5", "Loop range off////1.5");
        SameList("N15 to N20", new[]
        {
            Notice.SavingClip(0.427, () => { }), Notice.SavingClip(1, () => { }), Notice.ClipSaved("a.mp4", () => { }), Notice.ClipNotSaved(), Notice.ClipFailed("Windows refused to write the file.", null),
            Notice.ClipFailed("the folder is missing", () => { }), Notice.SetLoopRangeFirst(), Notice.NoEncoder(),
        }.Select(Told),
            "Saving clip/42\u00A0%//Cancel/", "Saving clip/100\u00A0%//Cancel/", "Clip saved/a.mp4/check-circle/Show/4", "Clip not saved////2.5", "The clip could not be saved. Windows refused to write the file.//error//",
            "The clip could not be saved. The folder is missing.//error/Settings…/", "Set a loop range first////2.5", "Clips cannot be saved on this PC. No video encoder was found.//error//");
        SameList("reasons", new[] { SaveFailure.FolderUnreachable, SaveFailure.DiskFull, SaveFailure.NoPermission, SaveFailure.Other }.Select(f => Notice.Reason(new SaveProblem(f, "the file could not be written"))),
            "The folder is missing.", "The disk is full.", "Windows refused to write the file.", "The file could not be written.");
        Check("problems stay until closed and say so to screen readers at once", new[] { Notice.SaveFailed("x", null), Notice.ClipFailed("x", null), Notice.NoEncoder() }.All(n => n is { IsError: true, Time: null }));

        view.Show(Notice.Saving());
        Check("replaces the title", view.IsVisible && top.TitleElement.Visibility == Visibility.Hidden);
        view.Show(Notice.Saved("a.png", () => { }));
        Check("one at a time: the new one, text then detail", view.TextElement.Text == "Frame saved" && view.DetailElement.Text == "a.png" && view.DetailElement.IsVisible);
        var clock = Stopwatch.StartNew();
        Check("goes away by itself", await Drive.Until(() => view.Current is null));
        Check("after 2.5 s", clock.ElapsedMilliseconds is > 2400 and < 3000, clock.ElapsedMilliseconds);
        Check("the title is back", top.TitleElement.Visibility == Visibility.Visible && !view.IsVisible);

        view.Show(new Notice("short", Time: TimeSpan.FromMilliseconds(400)));
        await Task.Delay(150);
        view.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseEnterEvent });
        await Task.Delay(700);
        Check("pointer on it: the timer waits", view.Current != null);
        view.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.MouseLeaveEvent });
        clock.Restart();
        await Drive.Until(() => view.Current is null);
        Check("pointer away: the rest of the time", clock.ElapsedMilliseconds is > 120 and < 450, clock.ElapsedMilliseconds);

        view.Show(Notice.RemovedFromLiked(() => undone++));
        Drive.Click(view.Button);
        Check("Undo runs and closes", undone == 1 && view.Current is null);
        view.Show(Notice.NoEncoder());
        Check("a problem has a close button", view.CloseButton.IsVisible && view.CloseButton.Label == "Close");
        Drive.Click(view.CloseButton);
        Check("which closes it", view.Current is null);

        // The progress notice of a clip being saved (DESIGN.md 2.15).
        int cancelled = 0, changes = 0;
        view.CurrentChanged += (_, _) => changes++;
        view.ShowBase(Notice.SavingClip(0, () => cancelled++));
        Check("progress notice: shown, with Cancel, no timer", view.Current is { Text: "Saving clip", Detail: "0\u00A0%", ButtonText: "Cancel", Time: null } && view.IsVisible && view.Button.IsVisible && view.DetailElement.Text == "0\u00A0%" && view.Base != null);
        changes = 0;
        for (int i = 1; i <= 30; i++) view.ShowBase(Notice.SavingClip(i / 100.0, () => cancelled++));
        Check("30 values in one go: the text has not changed yet", view.DetailElement.Text == "0\u00A0%", view.DetailElement.Text);
        clock.Restart();
        Check("then the newest value", await Drive.Until(() => view.DetailElement.Text == "30\u00A0%", 1000));
        Check("a quarter of a second later, without showing it anew", clock.ElapsedMilliseconds is > 150 and < 400 && changes == 0 && view.Opacity == 1, $"{clock.ElapsedMilliseconds} ms, {changes}");
        view.Show(Notice.LoopRange(true));
        Check("a timed notice covers it", view.Current is { Text: "Loop range on" } && !view.Button.IsVisible && view.Base != null);
        view.ShowBase(Notice.SavingClip(0.55, () => cancelled++));
        Check("it stays covered while its value moves on", view.Current is { Text: "Loop range on" });
        clock.Restart();
        Check("when that one ends the progress shows again, with its current value", await Drive.Until(() => view.Current is { Text: "Saving clip", Detail: "55\u00A0%" }, 3000) && view.Button.IsVisible && view.DetailElement.Text == "55\u00A0%");
        Check("after the 1.5 s of the notice that covered it", clock.ElapsedMilliseconds is > 1300 and < 2000, clock.ElapsedMilliseconds);
        await Task.Delay(1800);
        Check("the progress notice itself has no end", view.Current is { Text: "Saving clip" });
        view.Show(Notice.SetLoopRangeFirst());
        view.Dismiss();
        Check("dismissing what covers it brings it back", view.Current is { Text: "Saving clip" });
        Drive.Click(view.Button);
        Check("Cancel runs and takes it away for good", cancelled == 1 && view.Current is null && view.Base is null);
        view.ShowBase(Notice.SavingClip(0.9, () => { }));
        view.Show(Notice.ClipSaved("a.mp4", () => { }));
        view.ShowBase(null);
        Check("done while covered: only the covering notice is left", view.Current is { Text: "Clip saved" } && view.Base is null);
        view.Dismiss();
        Check("and nothing comes back after it", view.Current is null);
        view.ShowBase(Notice.SavingClip(0.5, () => { }));
        view.ShowBase(null);
        Check("done while shown: gone", view.Current is null && view.Base is null);

        // While a step key is held nothing of the progress notice is drawn.
        Motion.StepKeyHeld = true;
        view.ShowBase(Notice.SavingClip(0.1, () => { }));
        Check("step key held: the progress notice does not start", view.Current is null && view.Base != null);
        Motion.StepKeyHeld = false;
        Drive.Pump();
        Check("released: it shows", view.Current is { Detail: "10\u00A0%" } && view.DetailElement.Text == "10\u00A0%");
        await Task.Delay(300);
        Motion.StepKeyHeld = true;
        view.ShowBase(Notice.SavingClip(0.5, () => { }));
        await Task.Delay(300);
        Check("step key held: its text stands still", view.DetailElement.Text == "10\u00A0%");
        Motion.StepKeyHeld = false;
        Drive.Pump();
        Check("released: the newest value", view.DetailElement.Text == "50\u00A0%");
        view.ShowBase(null);

        var small = new NoticeWindow();
        small.Show(Notice.LeaveFullscreen("H"), new Int32Rect(100, 100, 1000, 600));
        Drive.Pump();
        long style = GetWindowLongPtr(Drive.Handle(small), -20);
        Check("never active, no taskbar", (style & 0x08000000) != 0 && (style & 0x80) != 0 && !small.IsActive);
        Check("clicks go through", (style & 0x20) != 0);
        GetWindowRect(Drive.Handle(small), out var rect);
        double scale = VisualTreeHelper.GetDpi(small).DpiScaleX;
        Check("top centre", Math.Abs((rect.Left + rect.Right) / 2.0 - 600) <= 1, $"{rect.Left}..{rect.Right}");
        Check("24 below the top edge", Math.Abs(rect.Top + Metrics.ShadowRoom.Top * scale - 100 - 24 * scale) <= 1.5, rect.Top);
        small.View.Show(Notice.Saving());
        small.Show(Notice.RemovedFromLiked(() => undone++), new Int32Rect(100, 100, 1000, 600));
        Check("with a button: takes clicks", (GetWindowLongPtr(Drive.Handle(small), -20) & 0x20) == 0);
        small.CloseNow();
        Check("closes at once", !small.IsVisible);
        small.ShowBase(Notice.SavingClip(0.1, () => { }), new Int32Rect(100, 100, 1000, 600));
        Drive.Pump();
        Check("fullscreen: the progress notice in its window takes clicks for Cancel", small.IsVisible && small.View.Current is { Text: "Saving clip" } && (GetWindowLongPtr(Drive.Handle(small), -20) & 0x20) == 0 && !small.IsActive);
        small.Show(Notice.LoopRange(false), new Int32Rect(100, 100, 1000, 600));
        Check("covered by a plain notice: clicks go through", (GetWindowLongPtr(Drive.Handle(small), -20) & 0x20) != 0);
        small.View.Dismiss();
        Check("back to the progress: takes clicks again", small.View.Current is { Text: "Saving clip" } && (GetWindowLongPtr(Drive.Handle(small), -20) & 0x20) == 0);
        small.CloseNow();
        Check("a step key closes the window at once; the progress is not forgotten", !small.IsVisible && small.View.Current is null && small.View.Base != null);
        small.ShowBase(Notice.SavingClip(0.2, () => { }), new Int32Rect(100, 100, 1000, 600));
        Drive.Pump();
        Check("it comes back with the next value", small.IsVisible && small.View.Current is { Detail: "20\u00A0%" } && !small.IsActive);
        small.ShowBase(null, new Int32Rect(100, 100, 1000, 600));
        Check("progress over: the notice goes", small.View.Current is null);
        small.CloseNow();
        small.Close();
        window.Close();
    }
}
