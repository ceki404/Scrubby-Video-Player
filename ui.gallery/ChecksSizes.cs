using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using FramePlayer.Core;

namespace FramePlayer.Ui.Gallery;

/// <summary>Text size, control bar size and the label at the timeline handle (version 1.1.0).</summary>
internal static partial class Checks
{
    private static async Task SizeChecks()
    {
        await Part("Sizes: text", () => Do(TextSizes));
        await Part("Sizes: controls bar", () => Do(BarSizes));
        await Part("Sizes: settings window", () => Do(SizesInSettings));
        await Part("Timeline label", () => Do(TimelineLabels));
    }

    private static void TextSizes()
    {
        foreach (int percent in AppSettings.TextSizes)
        {
            double scale = percent / 100.0;
            Theme.SetTextSize(percent);
            Near($"{percent} %: the factor", Theme.TextScale, scale, 1e-9);
            var text = new TextBlock { Text = "Text", Style = Theme.Style("body") };
            var row = new Row { Title = "Row", Value = "Value" };
            var button = new KitButton { Content = "Button" };
            var field = new TextField { Text = "Field" };
            var dense = new Block { IsDense = true, Rows = { new Row { Title = "Row" } } };
            var window = Drive.Host(new StackPanel { Children = { text, row, button, field, dense } }, 400, 400);
            Near($"{percent} %: body", TextElement.GetFontSize(text), 15 * scale, 1e-9);
            Near($"{percent} %: its line is on whole pixels", text.ActualHeight, Math.Round(22 * scale), 0.5);
            double more = Math.Max(Math.Round(22 * scale) - 22, 0);
            Same($"{percent} %: what holds a line grows with it and never shrinks", (row.ActualHeight, button.ActualHeight, field.Field.ActualHeight, dense.Rows[0].RenderSize.Height),
                (Drive.OnPixels(44 + more, row), Drive.OnPixels(36 + more, row), Drive.OnPixels(36 + more, row), Drive.OnPixels(36 + more, row)));
            Check($"{percent} %: the title fits its row", row.TitleElement.ActualHeight <= row.ActualHeight, row.TitleElement.ActualHeight);
            window.Close();
        }

        // What is open follows at once.
        Theme.SetTextSize(100);
        var open = new Row { Title = "Row" };
        var host = Drive.Host(new StackPanel { Children = { open } }, 300, 80);
        Theme.SetTextSize(150);
        Drive.Pump();
        Same("an open row follows at once", (open.ActualHeight, TextElement.GetFontSize(open.TitleElement)), (Drive.OnPixels(55, open), 22.5));
        Theme.SetTextSize(100);
        Drive.Pump();
        Same("and back", (open.ActualHeight, TextElement.GetFontSize(open.TitleElement)), (44.0, 15.0));
        host.Close();
    }

    private static void BarSizes()
    {
        double Font(FrameworkElement e) => TextElement.GetFontSize(e) * e.LayoutTransform.Value.M11;
        var bar = Shots.Bar(b => { b.Parts = AllParts; b.SetFrame(8317); });
        // In a window: only what stands in one hears of another text size.
        var root = new Border { Child = bar, Width = 1280, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var window = Drive.Host(new Grid { Children = { root } }, 1280, 300);
        Drive.Pump();
        void Set(double size, bool follow, int text, double width = 1280)
        {
            Theme.SetTextSize(text);
            (bar.BarSize, bar.ReadoutsFollowBar) = (size, follow);
            root.Width = width;
            Drive.Pump();
        }
        Same("100 %: 96 high", bar.ActualHeight, 96.0);

        foreach (double size in new[] { 80, 100, 123, 160.0 })
        {
            Set(size, follow: true, text: 150);
            double s = size / 100;
            Near($"{size} %: the bar's height follows", bar.ActualHeight, 96 * s, 0.6);
            var play = bar.PlayPauseButton.TransformToAncestor(bar).TransformBounds(new Rect(bar.PlayPauseButton.RenderSize));
            Near($"{size} %: a button is {32 * s} wide", play.Width, 32 * s, 1);
            Near($"{size} %: Play stays in the middle", play.Left + play.Width / 2, 640, 1);
            Same($"{size} %, read-outs follow the bar: the text size does not count", bar.Scales, (s, s));
            Check($"{size} %: all inside the bar", bar.TabStops.All(e => e.TransformToAncestor(bar).TransformBounds(new Rect(e.RenderSize)) is var r && r.Left >= 0 && r.Right <= 1280 && r.Bottom <= bar.ActualHeight));
        }

        Set(100, follow: false, text: 150);
        Same("read-outs follow the text size: nothing is scaled twice", bar.Scales, (1.0, 1.5));
        Near("the stamp's letters", 15 * 1.5, bar.Readout.LayoutTransform.Value.M11 * TextElement.GetFontSize(bar.Readout.LabelElement), 1e-9);
        Near("the clock's letters", Font(bar.RunningTime), 13 * 1.5, 1e-9);
        Near("the timeline label's letters", bar.Timeline.LabelScale, 1.5, 1e-9);
        Set(160, follow: false, text: 85);
        Near("small text on a big bar", Font(bar.RunningTime), 13 * 0.85, 1e-9);

        // The rules for narrow bars hold at every size: nothing overlaps, nothing sticks out.
        foreach (double width in new[] { 624, 700, 800, 1000, 1280.0 })
            foreach (double size in new[] { 80, 100, 130, 160.0 })
                foreach (int text in AppSettings.TextSizes)
                    foreach (bool follow in Both)
                    {
                        Set(size, follow, text, width);
                        var shown = Enum.GetValues<BarItem>().Select(bar.Element).Where(e => e.Visibility == Visibility.Visible)
                            .Select(e => e.TransformToAncestor(bar).TransformBounds(new Rect(e.RenderSize))).OrderBy(r => r.Left).ToList();
                        Check($"{width} wide, bar {size} %, text {text} %, follow {follow}: no overlap",
                            shown[0].Left >= 0 && shown[^1].Right <= width + 0.5 && shown.Zip(shown.Skip(1)).All(p => p.First.Right <= p.Second.Left + 1), string.Join(" | ", shown));
                    }
        window.Close();
        var preview = ControlsBar.CreatePreview();
        Lay(preview, ControlsBar.PreviewWidth);
        Same("the preview stays at 100 %", preview.Scales, (1.0, 1.0));
        Theme.SetTextSize(100);
    }

    private static void SizesInSettings()
    {
        var demo = OpenSettings("sizes");
        var root = (FrameworkElement)demo.Window.Content;
        var view = SectionOf<AppearanceSection>(demo, SettingsSection.Appearance);
        Same("at first", (view.TextSizeText, view.BarSizeText, view.ReadoutsFollowBar.IsOn), ("100\u00A0%", "100\u00A0%", true));

        view.TextSize.Focus();
        Drive.Key(view.TextSize, Key.Right);
        Same("text size: one step up, stored and applied", (demo.Settings.Current.TextSize, Theme.TextScale, view.TextSizeText), (115, 1.15, "115\u00A0%"));
        Drive.Key(view.TextSize, Key.End);
        Drive.Pump();
        Same("text size: the last step", demo.Settings.Current.TextSize, 150);
        if (SystemParameters.WorkArea.Width > 1200)
            Same("text size: the window grows with its columns", (root.ActualWidth, demo.Window.Search.ActualWidth, BlocksOf(view).First().ActualWidth), (72 + 360 + 660.0, 660.0, 660.0));
        foreach (var section in Enum.GetValues<SettingsSection>())
        {
            var blocks = BlocksOf(SectionOf<SectionView>(demo, section)).ToList();
            Check($"150 %: {section}: blocks inside their column", blocks.All(b => b.ActualWidth <= demo.Window.Search.ActualWidth), blocks.Max(b => b.ActualWidth));
        }
        view = SectionOf<AppearanceSection>(demo, SettingsSection.Appearance);
        view.TextSize.PointerDown(0);
        Same("text size: while the slider is dragged only its value changes", (demo.Settings.Current.TextSize, view.TextSizeText), (150, "85\u00A0%"));
        view.TextSize.PointerMove(view.TextSize.ActualWidth * 0.25);
        view.TextSize.PointerUp();
        Drive.Pump();
        Same("text size: taken over when it is let go", demo.Settings.Current.TextSize, 100);
        Same("and the window is as before", root.ActualWidth, 752.0);

        view.BarSize.PointerDown(view.BarSize.ActualWidth);
        Same("control bar size: live while dragging", (demo.Settings.Current.BarSize, view.BarSizeText), (160.0, "160\u00A0%"));
        view.BarSize.PointerUp();
        view.BarSize.Focus();
        Drive.Key(view.BarSize, Key.Home);
        Same("control bar size: the least", demo.Settings.Current.BarSize, 80.0);
        Drive.Key(view.BarSize, Key.Right);
        Same("control bar size: one per cent with an arrow key", demo.Settings.Current.BarSize, 81.0);
        Drive.Click(view.ReadoutsFollowBar);
        Same("the switch is stored", demo.Settings.Current.ReadoutsFollowBar, false);
        CloseSettings(demo);
        Theme.SetTextSize(100);
    }

    private static void TimelineLabels()
    {
        var bar = Shots.Bar(b => { b.Parts = AllParts; b.SetFrame(0); });
        Lay(bar, 1280);
        string At(TimelineLabel label, BarParts parts)
        {
            (bar.TimelineLabel, bar.Parts) = (label, parts);
            return bar.Timeline.LabelText!(754);
        }
        string stamp = PositionLabel.Format(Dummy.Video, 754), time = PositionLabel.Time(Dummy.Video, 754);
        Same("frame stamp", At(TimelineLabel.FrameStamp, AllParts), stamp);
        Same("time: without the hour in a short video", At(TimelineLabel.Time, AllParts), time);
        Check("time: minutes, seconds and milliseconds", time.StartsWith("0:12.56"), time);
        Same("both", At(TimelineLabel.Both, AllParts), $"{stamp} · {time}");
        Same("frame stamp switched off: the time, whatever was chosen", At(TimelineLabel.FrameStamp, BarParts.Default), time);
        bar.TimelineLabel = TimelineLabel.Time;
        bar.Timeline.PointerDown(400);
        Check("while dragging it says the same", bar.Timeline.ShownLabel == PositionLabel.Time(Dummy.Video, bar.Timeline.Value), bar.Timeline.ShownLabel);
        bar.Timeline.PointerUp();
    }
}
