using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FramePlayer.Core;

namespace FramePlayer.Ui.Gallery;

/// <summary>The settings window: Control bar setup, Performance, Keyboard shortcuts and its question.</summary>
internal static partial class Checks
{
    // ---- Control bar setup ----

    private static async Task SettingsBarSetup()
    {
        var demo = OpenSettings("bar-setup");
        var window = demo.Window;
        var page = window.BarPage;
        var root = (FrameworkElement)window.Content;
        int changes = 0;
        window.BarPreviewChanged += (_, _) => changes++;
        window.Open(SettingsSection.Appearance);
        window.OpenBarSetup();
        Drive.Pump();
        page.Ring(null); // as when it was opened with the mouse: the first switch has the focus, but shows no ring

        Check("replaces the section list and the section; the search field stays", !window.SectionRows[0].IsVisible && !window.ScrollArea.IsVisible && window.Search.IsVisible && page.IsVisible);
        Same("header: back button", (window.BackButton.Icon, window.BackButton.Label, At(window.BackButton, root).X), ("chevron-left", "Back to Appearance", 24.0));
        var title = Drive.Find<TextBlock>(root).First(t => t.Text == "Control bar setup" && t.IsVisible);
        Check("header: title in title, 8 after the button", title.Style == Theme.Style("title") && At(title, root).X == At(window.BackButton, root).X + window.BackButton.ActualWidth + 8);

        // The preview card and its slot.
        var card = (Border)VisualTreeHelper.GetParent(page.Frame);
        Same("card: spans both columns, under the header", (At(card, root), card.ActualWidth), (new Point(24, 88), 704.0));
        Check("card: block, radius 12, padding 12", Token(card.Background) == "block" && card.CornerRadius.TopLeft == 12 && card.Padding.Left == 12);
        Same("frame: 680 wide", page.Frame.ActualWidth, 680.0);
        Near("frame: 74 high", page.Frame.ActualHeight, 74, 0.5); // whole pixels at 125 %
        Same("the slot holds the element given to the window", window.BarPreviewElement, demo.Bar);
        Same("the bar is laid out 880 wide", demo.Bar.ActualWidth, 880.0);
        var scale = ((FrameworkElement)VisualTreeHelper.GetParent(demo.Bar)).RenderTransform.Value;
        Near("and drawn at 680 / 880", scale.M11, 680.0 / 880, 0.0001);
        Check("frame: radius 8, clips", page.Frame.Clip is RectangleGeometry { RadiusX: 8, Rect.Width: 680 });
        Check("frame: not clickable, not focusable, no tooltips", !page.Frame.IsHitTestVisible && !page.Frame.Focusable && !ToolTipService.GetIsEnabled(page.Frame)
            && KeyboardNavigation.GetTabNavigation(page.Frame) == KeyboardNavigationMode.None);
        var peer = UIElementAutomationPeer.CreatePeerForElement(page.Frame);
        Check("frame: hidden from screen readers", peer.GetChildren() is null or { Count: 0 } && !peer.IsControlElement() && !peer.IsContentElement());

        // Below: help text left, the four switches right.
        var help = Drive.Find<TextBlock>(page).First(t => t.Text == page.HelpText);
        Check("help: note, text-muted, 16 in, 24 under the card", help.Style == Theme.Style("note") && Token(help.Foreground) == "text-muted" && At(help, root).X == 40
            && At(help, root).Y == At(card, root).Y + card.ActualHeight + 24);
        Same("help: no line pointed at", page.HelpText, "Point at a line to see what it changes.");
        Check("legend: shown", page.ShowsLegend);
        SameList("legend: lines", Drive.Find<TextBlock>(page).Where(t => t.Text.StartsWith("Would")).Select(t => t.Text), "Would be removed", "Would be added");
        var squares = Drive.Find<Border>(page).Where(b => b.Width == 12 && b.Height == 12).ToList();
        Same("legend: squares 12 x 12, radius 3, tint with a 1 px edge", string.Join(" ", squares.Select(q => $"{q.CornerRadius.TopLeft}/{q.BorderThickness.Left}/{Token(q.BorderBrush)}")), "3/1/danger 3/1/success");
        var block = Drive.Find<Block>(page).Single();
        Same("switch block: in the right column", (At(block, root).X, block.ActualWidth), (288.0, 440.0));
        Same("switch block: lines", RowTitles(block), "Frame scrubbing, Frame stamp, Pan and zoom, Clip options");
        Same("switch block: note", block.Note, "Changes apply at once. The frame stamp needs frame scrubbing.");
        Same("defaults: on, off, on, on", string.Join(",", Enum.GetValues<BarPart>().Select(p => page.Toggle(p).IsOn)), "True,False,True,True");

        // Help text per line: the pointer anywhere on the row.
        var texts = new Dictionary<BarPart, string>
        {
            [BarPart.FrameScrubbing] = "The step keys and the 3× scrub. Switched off, they do nothing, the frame stamp is hidden and Scrubby uses far less graphics memory.",
            [BarPart.FrameStamp] = "The position read-out, such as m00s10f100. Switched off, the Jump key still works: the stamp shows while you type.",
            [BarPart.PanAndZoom] = "Zooming with the wheel and panning with the left button. Switched off, the picture always fits the window and the two reset buttons leave the bar.",
            [BarPart.ClipOptions] = "The loop range and saving it as a clip. Switched off, both buttons leave the bar and a range that was set is dropped.",
        };
        foreach (var (part, text) in texts)
        {
            int before = changes;
            page.Line(part).RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
            Check($"{part}: pointer on the row shows its help text, the legend goes", page.HelpText == text && !page.ShowsLegend && page.Hovered == part);
            Check($"{part}: the preview is told", changes == before + 1);
            Check($"{part}: the row has no hover fill", !page.Line(part).IsClickable);
            page.Line(part).RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });
            Check($"{part}: pointer gone, the general text is back", page.HelpText == BarSetupPage.NoLine && page.ShowsLegend && page.Hovered is null);
            // The ring on its switch counts the same.
            Drive.Key(page.Toggle(part), Key.LeftShift);
            Check($"{part}: the ring on its switch shows its help text", page.HelpText == text && page.Hovered == part);
            page.Toggle(part).RaiseEvent(new KeyboardFocusChangedEventArgs(Keyboard.PrimaryDevice, 0, page.Toggle(part), null) { RoutedEvent = Keyboard.LostKeyboardFocusEvent });
            Check($"{part}: ring gone, the general text is back", page.Hovered is null);
        }

        // What the preview shows: every combination of the four switches and the line pointed at.
        string Items(IEnumerable<BarItem> items) => string.Join(" ", items);
        foreach (bool scrubbing in new[] { true, false })
            foreach (bool stamp in new[] { true, false })
                foreach (bool pan in new[] { true, false })
                    foreach (bool clips in new[] { true, false })
                    {
                        var parts = new BarParts(scrubbing, stamp, pan, clips);
                        demo.Settings.Update(s => s with { Bar = parts });
                        string name = $"scrubbing {scrubbing}, stamp {stamp}, pan {pan}, clips {clips}";
                        Same($"{name}: the switches show it", string.Join(",", Enum.GetValues<BarPart>().Select(p => page.Toggle(p).IsOn)), $"{scrubbing},{stamp},{pan},{clips}");
                        Same($"{name}: only the frame stamp can be disabled", string.Join(",", Enum.GetValues<BarPart>().Select(p => page.Toggle(p).IsEnabled)), $"True,{scrubbing},True,True");
                        Same($"{name}: frame stamp label", Token(page.Line(BarPart.FrameStamp).TitleElement.Foreground), scrubbing ? "text" : "text-disabled");
                        foreach (var hovered in new BarPart?[] { null, BarPart.FrameScrubbing, BarPart.FrameStamp, BarPart.PanAndZoom, BarPart.ClipOptions })
                        {
                            page.Point(hovered);
                            var preview = window.BarPreview;
                            // What the table of 6.6 says, written out.
                            bool on = hovered is { } h && parts[h], can = hovered is { } c && parts.CanSwitch(c);
                            BarItem[] own = hovered switch
                            {
                                BarPart.FrameScrubbing => stamp ? [BarItem.FrameStamp] : [],
                                BarPart.FrameStamp => scrubbing ? [BarItem.FrameStamp] : [],
                                BarPart.PanAndZoom => [BarItem.ResetPan, BarItem.ResetZoom],
                                BarPart.ClipOptions => [BarItem.LoopRange, BarItem.SaveClip],
                                _ => [],
                            };
                            var shownParts = hovered is { } line && can && !on ? parts.With(line, true) : parts;
                            Same($"{name}, on {hovered}: the bar laid out", Items(preview.Layout.All), Items(BarLayout.For(shownParts).All));
                            Same($"{name}, on {hovered}: tinted parts", Items(preview.Tinted.Order()), Items(own.Order()));
                            Same($"{name}, on {hovered}: tint", preview.Tint, own.Length == 0 ? BarTint.None : on ? BarTint.Removed : BarTint.Added);
                            Check($"{name}, on {hovered}: tinted parts are in the bar shown", own.All(preview.Layout.All.Contains));
                            Same($"{name}, on {hovered}: the element in the slot was told", demo.Bar.Shown.Count(x => x[0] is '-' or '+'), own.Length);
                        }
                        page.Point(null);
                    }
        demo.Settings.Update(s => s with { Bar = BarParts.Default });
        page.Point(BarPart.ClipOptions);
        Same("the stand-in: would be removed", string.Join(" ", demo.Bar.Shown.Where(x => x[0] == '-')), "-Loop -Clip");
        page.Point(BarPart.FrameStamp);
        Same("the stand-in: would be added", string.Join(" ", demo.Bar.Shown.Where(x => x[0] == '+')), "+Stamp");
        page.Point(null);
        Check("the stand-in: the bar as it is", !demo.Bar.Shown.Any(x => x[0] is '-' or '+') && !demo.Bar.Shown.Contains("Stamp"));

        // The switches write at once.
        foreach (var part in Enum.GetValues<BarPart>())
        {
            bool was = demo.Settings.Current.Bar[part];
            int before = changes;
            Drive.Click(page.Toggle(part));
            Check($"{part}: the switch writes its setting", demo.Settings.Current.Bar[part] == !was && page.Toggle(part).IsOn == !was);
            Check($"{part}: the preview is told", changes > before);
            Drive.Click(page.Toggle(part));
        }
        Drive.Click(page.Toggle(BarPart.FrameScrubbing));
        Check("frame scrubbing off: the frame stamp switch is disabled", !page.Toggle(BarPart.FrameStamp).IsEnabled && !Drive.Click(page.Toggle(BarPart.FrameStamp)));
        Drive.Click(page.Toggle(BarPart.FrameScrubbing));

        Drive.Click(window.BackButton);
        Check("back button: Appearance again", !window.IsBarSetupOpen && window.Section == SettingsSection.Appearance && window.SectionRows[1].IsVisible && window.ShownTitle == "Appearance");
        Same("Appearance shows the count", ((AppearanceSection)window.View(SettingsSection.Appearance)).BarSetup.Value, "3 of 4 on");
        CloseSettings(demo);
        await Task.CompletedTask;
    }

    // ---- Performance ----

    private static async Task SettingsPerformance()
    {
        const string nb = "\u00A0";
        var demo = OpenSettings("performance");
        var window = demo.Window;
        var pc = demo.Pc;
        pc.Manual = true;
        var view = SectionOf<PerformanceSection>(demo, SettingsSection.Performance);
        var blocks = BlocksOf(view).ToList();
        SameList("blocks", blocks.Select(b => b.Title ?? ""), "Graphics card", "Frame buffer", "Test", "Estimates for common NVIDIA cards");
        SameList("notes", blocks.Select(b => b.Note ?? ""), "This card decodes the video and holds the frame buffer.",
            "A bigger buffer keeps more frames ready on both sides of the current one.",
            "Steps and scrubs through the open video at several buffer sizes and suggests one. Nothing is saved or sent anywhere.",
            "Estimates, not measurements. Run the test for a figure from this PC.");

        // A card with 10 GB.
        Same("card: lines", RowTitles(blocks[0]), "Graphics card, Graphics memory");
        Same("card: name and memory", (view.CardText, view.MemoryText), ("NVIDIA GeForce RTX 3080", $"10{nb}GB"));
        var slider = view.Slider;
        Same("slider: range, step, safe limit", (slider.Minimum, slider.Maximum, slider.Step, slider.SafeMaximum), (0.5, 10.0, 0.25, 6.0));
        Same("slider: starts on the engine's default; nothing is stored", (slider.Value, demo.Settings.Current.BufferGb), (4.0, null));
        Same("row 1: Buffer size, value in readout", (Drive.Find<Row>(blocks[1]).First().Title, view.SizeText, view.SizeColour), ("Buffer size", $"4{nb}GB", "text"));
        Same("row 3: what it holds", view.HoldsText, $"Holds about 172 frames of 4K (2.9{nb}s at 60{nb}fps) or 1,380 frames of 1080p.");
        Same("row 3: this video", view.VideoText, $"This video: about 86 frames (0.7{nb}s).");
        Check("row 4: no warning inside the safe zone", !view.ShowsWarning && !slider.IsPastSafe);
        Same("scale line", (view.Scale.Low, view.Scale.Safe, view.Scale.High), ($"0.5{nb}GB", $"Safe up to 6{nb}GB", $"10{nb}GB"));
        Near("scale line: the safe label is centred under the tick", view.Scale.SafeMiddle, slider.MarkX ?? -1, 1);
        var sliderRow = (FrameworkElement)VisualTreeHelper.GetParent(slider);
        Same("slider row: 64 high, hit area from 8 to 28, scale line from 36 to 52",
            (sliderRow.ActualHeight, At(slider, sliderRow).Y, slider.ActualHeight, At(view.Scale, sliderRow).Y, view.Scale.ActualHeight), (64.0, 8.0, 20.0, 36.0, 16.0));
        Check("the link row is hidden", !view.SwitchOnLink.IsVisible);

        // Dragging: rows 1 and 3 follow live; the size takes effect when the thumb is let go.
        slider.PointerDown(slider.ThumbX);
        slider.PointerMove(slider.MarkX!.Value + 40);
        Check("drag: the read-out follows live", view.SizeText != $"4{nb}GB" && view.HoldsText.StartsWith("Holds about") && !view.HoldsText.Contains("172"));
        Check("drag past the tick: danger and the warning", slider.IsPastSafe && view.SizeColour == "danger" && view.ShowsWarning);
        Same("warning text", Drive.Find<TextBlock>(blocks[1]).First(t => t.Text.StartsWith("More than")).Text,
            "More than is safe for this card. Windows and other apps may run short of graphics memory, and stepping can stutter.");
        Check("drag: nothing stored or applied yet", demo.Settings.Current.BufferGb is null && pc.Applied.Count == 0);
        double dragged = slider.Value;
        slider.PointerUp();
        Check("let go: stored and given to the engine", demo.Settings.Current.BufferGb == dragged && pc.Applied.SequenceEqual([dragged]), demo.Settings.Current.BufferGb);

        // Keys.
        demo.Settings.Update(s => s with { BufferGb = 4 });
        Same("a change from outside moves the thumb", (slider.Value, view.SizeText, view.ShowsWarning), (4.0, $"4{nb}GB", false));
        pc.Applied.Clear();
        Drive.Key(slider, Key.Right);
        Same("Right: one step, shown at once", (slider.Value, view.SizeText), (4.25, $"4.25{nb}GB"));
        Check("Right: not stored at once", demo.Settings.Current.BufferGb == 4 && pc.Applied.Count == 0);
        Drive.Key(slider, Key.PageUp);
        Same("Page Up: 1 GB", slider.Value, 5.25);
        Drive.Key(slider, Key.PageDown);
        Drive.Key(slider, Key.PageDown);
        Same("Page Down: 1 GB", slider.Value, 3.25);
        Drive.Key(slider, Key.Left);
        Same("Left: one step back", slider.Value, 3.0);
        Check("keys: stored 300 ms after the last one, once", await Drive.Until(() => demo.Settings.Current.BufferGb == 3, 2000) && pc.Applied.SequenceEqual([3.0]), string.Join(",", pc.Applied));
        Drive.Key(slider, Key.End);
        Same("End", (slider.Value, view.SizeText, view.SizeColour, view.ShowsWarning), (10.0, $"10{nb}GB", "danger", true));
        Drive.Key(slider, Key.Home);
        Same("Home", (slider.Value, view.HoldsText), (0.5, $"Holds about 21 frames of 4K (0.4{nb}s at 60{nb}fps) or 172 frames of 1080p."));
        view.Commit();
        Same("the size the keys ended on is stored", demo.Settings.Current.BufferGb, 0.5);
        demo.Settings.Update(s => s with { BufferGb = null });
        pc.Applied.Clear();

        // The chart.
        var chart = view.ChartLines;
        SameList("chart: rows", chart.Select(l => $"{l.Memory}|{l.Cards}|{l.Suggested}"), $"4{nb}GB|GTX 1650|1.5{nb}GB", $"6{nb}GB|GTX 1660, RTX 2060|2{nb}GB",
            $"8{nb}GB|RTX 3070, RTX 4060|3{nb}GB", $"10{nb}GB|This PC · NVIDIA GeForce RTX 3080|4{nb}GB", $"12{nb}GB|RTX 3060, RTX 4070|4.5{nb}GB",
            $"16{nb}GB|RTX 4080, RTX 5080|6{nb}GB", $"24{nb}GB|RTX 3090, RTX 4090|9.5{nb}GB", $"32{nb}GB|RTX 5090|12.5{nb}GB");
        Check("chart: rows 32 high", chart.All(l => l.ActualHeight == 32));
        Same("chart: this PC's row is marked", string.Join(",", chart.Select(l => Token(l.Background) ?? "-")), "-,-,-,block-hover,-,-,-,-");
        Same("chart: its suggestion and safe limit are the slider's", (chart[3].Data.SuggestedGb, chart[3].Data.SafeGb), (pc.Range.Default, pc.Range.SafeLimit));
        Same("chart: bar 140 x 6; 140 = 32 GB", (chart[7].Bar.Width, chart[7].Bar.Height, chart[7].Bar.Ends.Memory), (140.0, 6.0, 140.0));
        Check("chart: suggested, then safe, then the card's memory", chart.All(l => l.Bar.Ends.Suggested > 0 && l.Bar.Ends.Suggested < l.Bar.Ends.Safe && l.Bar.Ends.Safe < l.Bar.Ends.Memory));
        SameList("chart: legend", Drive.Find<TextBlock>(blocks[3]).Where(t => t.Style == Theme.Style("caption")).Select(t => t.Text), "Suggested buffer", "Safe", "Not safe");
        var legend = (FrameworkElement)blocks[3].Rows[^1];
        Check("chart: legend row 36 high with three 8 x 8 squares", legend.ActualHeight == 36 && Drive.Find<Border>(legend).Count(b => b.Width == 8 && b.Height == 8 && b.CornerRadius.TopLeft == 2) == 3);

        // The test: ready, running, result.
        Same("test, ready: line and button", (RowTitles(blocks[2]), view.RunButton.Content, view.RunButton.IsVisible, view.State), ("Test with the open video", "Run test", true, PerformanceSection.TestState.Ready));
        Drive.Click(view.RunButton);
        Check("test, running: the slider is disabled", view.State == PerformanceSection.TestState.Running && !slider.IsEnabled && pc.IsRunning);
        pc.Report(0.35, 2);
        Same("test, running: size being tried and share", (view.RunningLabel, view.RunningPercent, view.Progress.Value), ($"Testing a 2{nb}GB buffer", $"35{nb}%", 0.35));
        Check("test, running: small Cancel button and the progress bar", view.CancelButton.IsVisible && view.CancelButton.Content is "Cancel" && view.CancelButton.Style == Theme.Style("button-small")
            && view.Progress.IsVisible && view.Progress.Margin == new Thickness(16, 0, 16, 12) && !view.RunButton.IsVisible);
        await Task.Run(() => pc.Report(0.6, 4));
        Check("test, running: progress from another thread", await Drive.Until(() => view.RunningPercent == $"60{nb}%", 2000));
        pc.Finish();
        Check("test: result shown", await Drive.Until(() => view.State == PerformanceSection.TestState.Result, 2000));
        SameList("test, result: rows", view.ResultTexts, $"Suggested size: 6{nb}GB", "Late steps: 0 of 2,400", "Refill speed: 205 frames a second", $"Graphics memory left free: 3.1{nb}GB");
        Check("test, result: Run again and Use this setting", view.RunAgainButton.IsVisible && view.UseButton.IsVisible && view.UseButton.Style == Theme.Style("button-primary")
            && view.RunAgainButton.Content is "Run again" && view.UseButton.Content is "Use this setting" && slider.IsEnabled);
        Drive.Click(view.UseButton);
        Check("Use this setting: the size is set at once", demo.Settings.Current.BufferGb == 6 && slider.Value == 6 && pc.Applied.SequenceEqual([6.0]));
        Check("Use this setting: the row reads in use, no primary button", view.ResultTexts[0] == $"Suggested size: 6{nb}GB · in use" && !view.UseButton.IsVisible && view.RunAgainButton.IsVisible);

        // No clean size: the best one tried, with its late steps. It equals the current size here.
        pc.Outcome = FakeTest.NoCleanSize;
        Drive.Click(view.RunAgainButton);
        Check("Run again: a new test runs", view.State == PerformanceSection.TestState.Running && pc.Runs == 2);
        pc.Finish();
        await Drive.Until(() => view.State == PerformanceSection.TestState.Result, 2000);
        Check("no clean size: late steps shown; equals the current size, so in use and no primary button",
            view.ResultTexts[1] == "Late steps: 37 of 2,400" && view.ResultTexts[2] == "Refill speed: 61 frames a second" && view.ResultTexts[0].EndsWith("· in use") && !view.UseButton.IsVisible, string.Join(" / ", view.ResultTexts));

        // A result stays until the section is left.
        demo.Settings.Update(s => s with { SkipBackSeconds = 5 });
        Check("a result stays while the section is shown", view.State == PerformanceSection.TestState.Result);
        window.Open(SettingsSection.Playback);
        window.Open(SettingsSection.Performance);
        Drive.Pump();
        Check("a result is gone once the section was left", view.State == PerformanceSection.TestState.Ready && view.RunButton.IsVisible);

        // Cancelled.
        Drive.Click(view.RunButton);
        pc.Report(0.1, 1);
        Drive.Click(view.CancelButton);
        Check("Cancel: back to ready without a message", view.State == PerformanceSection.TestState.Ready && pc.WasCancelled && view.TestError is null && view.RunButton.IsVisible && slider.IsEnabled);
        await Task.Delay(50);
        Check("Cancel: the ended test changes nothing afterwards", view.State == PerformanceSection.TestState.Ready && view.TestError is null);

        // Failed.
        pc.Outcome = FakeTest.Fails;
        Drive.Click(view.RunButton);
        pc.Finish();
        Check("failed: back to ready", await Drive.Until(() => view.State == PerformanceSection.TestState.Ready, 2000) && view.RunButton.IsVisible);
        Same("failed: the error sentence under the block", view.TestError, "The test could not finish. The video could not be decoded at this size.");
        pc.Outcome = FakeTest.Passes;
        Drive.Click(view.RunButton);
        Check("a new run clears the error", view.TestError is null);

        // Another video opening, leaving the section, closing the window: each stops the test without a message.
        pc.EndAsCancelled();
        Check("another video opens: ready, no message", await Drive.Until(() => view.State == PerformanceSection.TestState.Ready, 2000) && view.TestError is null);
        Drive.Click(view.RunButton);
        window.Open(SettingsSection.About);
        Check("leaving the section stops the test", pc.WasCancelled && view.State == PerformanceSection.TestState.Ready);
        window.Open(SettingsSection.Performance);
        Drive.Click(view.RunButton);
        Check("running again after coming back", view.State == PerformanceSection.TestState.Running && !pc.WasCancelled);
        pc.HasVideo = false;
        Check("the video closes: the test stops", pc.WasCancelled && view.State == PerformanceSection.TestState.Ready);

        // No video open.
        Same("no video: status in place of the button", (view.ReadyStatus, view.RunButton.IsVisible, view.VideoText), ("Open a video first", false, null));
        pc.HasVideo = true;
        Check("a video opens: the button and the second paragraph are back", view.RunButton.IsVisible && view.ReadyStatus == "" && view.VideoText != null);

        // Frame scrubbing switched off.
        demo.Settings.Update(s => s with { BufferGb = 8 });
        Check("past the safe limit before", view.ShowsWarning);
        demo.Settings.Update(s => s with { Bar = s.Bar.With(BarPart.FrameScrubbing, false) });
        Check("scrubbing off: slider disabled, value grey", !slider.IsEnabled && view.SizeColour == "text-disabled");
        Same("scrubbing off: row 3", (view.HoldsText, view.VideoText), ("Frame scrubbing is switched off, so Scrubby only keeps the small buffer that playback needs.", null));
        Same("scrubbing off: row 3 in text-muted", Token(Drive.Find<TextBlock>(blocks[1]).First(t => t.Text == view.HoldsText).Foreground), "text-muted");
        Check("scrubbing off: no warning", !view.ShowsWarning);
        Check("scrubbing off: the in-app link row", view.SwitchOnLink.IsVisible && view.SwitchOnLink.Title == "Switch it on in Control bar setup…" && view.SwitchOnLink.Tone == RowTone.Accent && blocks[1].Rows[^1] == view.SwitchOnLink);
        Same("scrubbing off: the test needs it", (view.ReadyStatus, view.RunButton.IsVisible), ("Needs frame scrubbing", false));
        Drive.Click(view.SwitchOnLink);
        Check("the link opens Control bar setup", window.IsBarSetupOpen && window.Section == SettingsSection.Appearance);
        Drive.Click(window.BarPage.Toggle(BarPart.FrameScrubbing));
        window.Open(SettingsSection.Performance);
        Drive.Pump();
        Check("scrubbing on again: everything is back", slider.IsEnabled && view.ShowsWarning && view.SizeColour == "danger" && !view.SwitchOnLink.IsVisible && view.RunButton.IsVisible);

        // Closing the window stops a test.
        Drive.Click(view.RunButton);
        CloseSettings(demo);
        Check("closing the window stops the test", pc.WasCancelled);

        // A card with 4 GB.
        demo = OpenSettings("performance-4", FakePerformance.Card4());
        view = SectionOf<PerformanceSection>(demo, SettingsSection.Performance);
        Same("4 GB card: name, memory, range", (view.CardText, view.MemoryText, view.Slider.Maximum, view.Slider.SafeMaximum, view.Slider.Value), ("NVIDIA GeForce GTX 1650", $"4{nb}GB", 4.0, 2.0, 1.5));
        Same("4 GB card: scale line", (view.Scale.Low, view.Scale.Safe, view.Scale.High), ($"0.5{nb}GB", $"Safe up to 2{nb}GB", $"4{nb}GB"));
        Same("4 GB card: its chart row", string.Join(",", view.ChartLines.Select(l => l.Data.IsThisPc ? l.Cards : "-")), "This PC · NVIDIA GeForce GTX 1650,-,-,-,-,-,-,-");
        CloseSettings(demo);

        // A card whose memory is not one of the eight sizes.
        demo = OpenSettings("performance-odd", FakePerformance.Odd());
        view = SectionOf<PerformanceSection>(demo, SettingsSection.Performance);
        SameList("another card: its own row at its place", view.ChartLines.Select(l => l.Memory + (l.Data.IsThisPc ? " this PC" : "")),
            $"4{nb}GB", $"6{nb}GB", $"8{nb}GB", $"10{nb}GB", $"12{nb}GB", $"16{nb}GB", $"20{nb}GB this PC", $"24{nb}GB", $"32{nb}GB");
        var name = Drive.Find<Row>(view).First(r => r.Title == "Graphics card");
        Check("a long card name: shortened at the end, whole in the tooltip", name.ValueElement.ActualWidth <= 280 && name.ValueElement.TextTrimming == TextTrimming.CharacterEllipsis && Tip.GetText(name) == demo.Pc.CardName);
        CloseSettings(demo);

        // No memory of its own, and no video.
        var shared = FakePerformance.Shared();
        shared.HasVideo = false;
        demo = OpenSettings("performance-shared", shared);
        view = SectionOf<PerformanceSection>(demo, SettingsSection.Performance);
        Same("shared memory: card lines", (view.CardText, view.MemoryText), ("Intel UHD Graphics 770", "No dedicated memory"));
        Same("shared memory: range from the engine", (view.Slider.Maximum, view.Slider.SafeMaximum, view.Slider.Value), (4.0, 2.0, 1.0));
        Check("shared memory: no row of the chart is this PC's", view.ChartLines.Count == 8 && !view.ChartLines.Any(l => l.Data.IsThisPc));
        Same("no video: the test waits for one", (view.ReadyStatus, view.VideoText), ("Open a video first", null));
        CloseSettings(demo);

        // Without a source: nothing known, nothing breaks.
        using var store = SettingsDemo.NewStore(System.IO.Path.Combine(_temp, "settings-performance-none"));
        store.Update(s => s with { LastSettingsSection = SettingsSection.Performance });
        var bare = new SettingsWindow(store, new KeyBindings(store)) { PlaceAt = new Point(-20000, -20000) };
        bare.Show();
        Drive.Pump();
        var none = (PerformanceSection)bare.View(SettingsSection.Performance);
        Check("no source: unknown card, no chart, no test", none.CardText == "Unknown" && none.ChartLines.Count == 0 && !none.RunButton.IsVisible);
        bare.CloseNow();
    }

    // ---- Keyboard shortcuts ----

    private static async Task SettingsKeys()
    {
        var demo = OpenSettings("keys");
        var window = demo.Window;
        var view = SectionOf<KeysSection>(demo, SettingsSection.KeyboardShortcuts);
        var root = (FrameworkElement)window.Content;
        var blocks = BlocksOf(view).ToList();
        KeyLine Line(PlayerAction action) => view.Line(action);
        string Shown(PlayerAction action) => Line(action).Field.Caps.Count > 0 ? string.Join("+", Line(action).Field.Caps) : Line(action).Field.Text;
        string Red() => string.Join(", ", PlayerActions.All.Where(a => Line(a.Action).ShowsClash).Select(a => a.Name).Concat(view.Scrub.ShowsClash ? ["3× scrub"] : []));
        void Set(PlayerAction action, int vk, KeyModifiers modifiers = KeyModifiers.None)
        {
            Drive.Click(Line(action).Field);
            Line(action).Press(vk, modifiers);
        }

        SameList("blocks", blocks.Select(b => b.Title ?? ""), "Playback", "Frames", "Sound and subtitles", "View", "Saving and clips", "App", "Mouse");
        SameList("actions and default keys", blocks.Take(6).Select(b => string.Join(", ", b.Rows.OfType<KeyLine>().Select(l => $"{l.Info.Name} {Shown(l.Info.Action)}"))),
            "Play or pause Space, Skip back Left, Skip forward Right, Previous video Page Up, Next video Page Down, Repeat None",
            "Previous frame A, Next frame D, Jump to position J",
            "Volume up Up, Volume down Down, Mute M, Subtitles on or off C, Subtitles earlier O, Subtitles later P",
            @"Reset pan and zoom W, Reset pan Q, Reset zoom E, Rotate R, Reset whole view \, Fullscreen Enter, Controls in fullscreen H, Side menu B",
            "Save frame S, Like L, Loop range start [, Loop range end ], Loop range on or off None, Save clip Ctrl+S",
            "Open video Ctrl+O, Settings Ctrl+,");
        Same("Frames: the fixed row stands after Next frame", blocks[1].Rows.IndexOf(view.Scrub), 2);
        Same("Frames: note", blocks[1].Note, "The 3× scrub is always Ctrl with the step keys and follows them when they change.");
        Same("3× scrub: Ctrl with the two step keys", (string.Join("+", view.Scrub.BackCaps), string.Join("+", view.Scrub.ForwardCaps)), ("Ctrl+A", "Ctrl+D"));
        Check("3× scrub: no field, a lock, not focusable", !Drive.Find<KeyField>(view.Scrub).Any() && Drive.Find<Icon>(view.Scrub).Single() is { Kind: "lock", Size: 16 } && !view.Scrub.Focusable);

        // The row.
        var row = Line(PlayerAction.PlayPause);
        Same("row: 44 high, name 16 in", (row.ActualHeight, At(row, blocks[0]).X), (44.0, 16.0));
        Same("row: key field 120 x 36", row.Field.RenderSize, new Size(120, 36));
        Same("row: the field ends 8 + 28 + 16 from the block's edge", 440 - (At(row.Field, blocks[0]).X + 120), 52.0);
        Check("row: fields line up, the reset column is always kept", PlayerActions.All.Select(a => At(Line(a.Action).Field, root).X).Distinct().Count() == 1);
        Same("field at rest: fill field, outline border", (row.Field.FillToken, row.Field.OutlineToken), ("field", "border"));
        Check("no key: None in text-muted", Shown(PlayerAction.Repeat) == "None" && Token(Drive.Find<TextBlock>(Line(PlayerAction.Repeat).Field).First(t => t.Text == "None").Foreground) == "text-muted");
        Check("unchanged rows: no default text, no reset button", PlayerActions.All.All(a => Line(a.Action).DefaultText is null && !Line(a.Action).ResetButton.IsVisible));
        Same("status: nothing changed", (view.Status, view.StatusIsError), ("No unsaved changes", false));
        Check("footer: all three buttons off", !view.ResetAllButton.IsEnabled && !view.DiscardButton.IsEnabled && !view.SaveButton.IsEnabled);
        Same("footer: buttons", (view.ResetAllButton.Content, view.DiscardButton.Content, view.SaveButton.Content, view.SaveButton.Style == Theme.Style("button-primary")), ("Reset all", "Discard", "Save", true));
        var footer = view.Footer;
        Check("footer: fixed at the bottom of the right column, a separator on top", At(footer, root).X == 288 && footer.ActualWidth == 440
            && Math.Abs(At(footer, root).Y + footer.ActualHeight - (root.ActualHeight - 24)) < 0.01 && footer is Border { BorderThickness.Top: 1, BorderBrush: SolidColorBrush edge } && edge.Color == Theme.Color("separator"));
        Same("footer: buttons 36 high, Reset all left, Save right", (view.SaveButton.ActualHeight, At(view.ResetAllButton, footer).X, At(view.SaveButton, footer).X + view.SaveButton.ActualWidth), (36.0, 0.0, 440.0));
        Check("the list scrolls above the footer", window.ScrollArea.ScrollableHeight > 0 && At(window.ScrollArea, root).Y + window.ScrollArea.ActualHeight <= At(footer, root).Y + 0.01);

        // Listening.
        Drive.Click(row.Field);
        Check("a click starts listening", row.IsListening && row.Field.IsListening);
        Same("listening: Press a key on block-hover, with the ring", (row.Field.Text, row.Field.FillToken, row.Field.IsRingShown), ("Press a key", "block-hover", true));
        row.Press(0x11, KeyModifiers.Ctrl);
        Same("listening: modifiers held show as caps and …", (string.Join("+", row.Field.Caps), row.Field.Text, row.IsListening), ("Ctrl", "…", true));
        row.Press(0x10, KeyModifiers.Ctrl | KeyModifiers.Shift);
        Same("listening: two modifiers", string.Join("+", row.Field.Caps), "Ctrl+Shift");
        row.Press(0x1B, KeyModifiers.None);
        Check("Esc ends listening without a change", !row.IsListening && Shown(PlayerAction.PlayPause) == "Space" && !view.Draft.HasUnsavedChanges && window.IsVisible);
        Drive.Click(row.Field);
        Drive.Click(Line(PlayerAction.SkipBack).Field);
        Check("only one field listens", !row.IsListening && Line(PlayerAction.SkipBack).IsListening);
        view.OnWindowDeactivated();
        Check("the window losing the focus ends listening", !Line(PlayerAction.SkipBack).IsListening);
        Drive.Click(row.Field);
        window.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Mouse.PreviewMouseDownEvent });
        Check("a click elsewhere ends listening", !row.IsListening);

        // A change.
        Set(PlayerAction.SkipBack, 'Z');
        var back = Line(PlayerAction.SkipBack);
        Check("the next key is taken into the draft and listening ends", !back.IsListening && view.Draft[PlayerAction.SkipBack] == new KeyCombo('Z') && Shown(PlayerAction.SkipBack) == "Z");
        Same("nothing is saved yet", demo.Keys[PlayerAction.SkipBack], new KeyCombo(0x25));
        Same("changed row: default text", (back.DefaultText, back.ResetButton.IsVisible, back.ResetButton.Label), ("Default: Left", true, "Reset to Left"));
        Same("status: one change", (view.Status, view.StatusIsError), ("1 unsaved change", false));
        Check("footer: all three buttons on", view.ResetAllButton.IsEnabled && view.DiscardButton.IsEnabled && view.SaveButton.IsEnabled);
        Set(PlayerAction.Repeat, 'T', KeyModifiers.Shift);
        Same("a key for an action without a default", (Shown(PlayerAction.Repeat), Line(PlayerAction.Repeat).DefaultText, Line(PlayerAction.Repeat).ResetButton.Label), ("Shift+T", "Default: none", "Reset to none"));
        Drive.Key(Line(PlayerAction.NextVideo).Field, Key.Delete);
        Same("Delete on a focused field: None", (Shown(PlayerAction.NextVideo), Line(PlayerAction.NextVideo).DefaultText), ("None", "Default: Page Down"));
        Drive.Key(Line(PlayerAction.PreviousVideo).Field, Key.Back);
        Same("Backspace: None", Shown(PlayerAction.PreviousVideo), "None");
        Same("status: several changes", view.Status, "4 unsaved changes");
        Drive.Key(Line(PlayerAction.Like).Field, Key.Enter);
        Check("Enter on a field starts listening", Line(PlayerAction.Like).IsListening);
        Drive.Key(Line(PlayerAction.Like).Field, Key.K);
        Same("a real key press is taken", Shown(PlayerAction.Like), "K");
        Line(PlayerAction.Like).Field.ClickClear();
        Same("the cross on the field: None", Shown(PlayerAction.Like), "None");

        // Reset one.
        Drive.Click(back.ResetButton);
        Check("round reset button: the default is back in the draft", Shown(PlayerAction.SkipBack) == "Left" && back.DefaultText is null && !back.ResetButton.IsVisible);
        Same("status after the reset", view.Status, "4 unsaved changes");

        // Clashes.
        Set(PlayerAction.Mute, 0x20);
        Same("a key of another action is taken; both rows are red", Red(), "Play or pause, Mute");
        foreach (var action in new[] { PlayerAction.PlayPause, PlayerAction.Mute })
        {
            var line = Line(action);
            var cap = Drive.Find<Border>(line.Field).First(b => b.Child is TextBlock { Text: "Space" });
            Check($"clash on {line.Info.Name}: name, field outline, cap outline and cap text in danger",
                Token(Drive.Find<TextBlock>(line).First(t => t.Text == line.Info.Name).Foreground) == "danger" && line.Field.OutlineToken == "danger"
                && Token(cap.BorderBrush) == "danger" && Token(((TextBlock)cap.Child).Foreground) == "danger");
        }
        Same("status: one clash", (view.Status, view.StatusIsError), ("Space is used by Play or pause and Mute. Change one of them to save.", true));
        Check("Save is off while a clash exists; Discard stays on", !view.SaveButton.IsEnabled && view.DiscardButton.IsEnabled);
        view.Save();
        Same("saving with a clash does nothing", demo.Keys[PlayerAction.Mute], new KeyCombo('M'));
        Set(PlayerAction.Rotate, 'Q');
        Same("a second clash", Red(), "Play or pause, Mute, Reset pan, Rotate");
        Same("status: several clashes", view.Status, "2 keys are used twice. Change the red ones to save.");
        Drive.Click(Line(PlayerAction.Rotate).ResetButton);
        Drive.Click(Line(PlayerAction.Mute).ResetButton);
        Same("clashes gone", (Red(), view.StatusIsError, view.SaveButton.IsEnabled), ("", false, true));
        Check("no red left on the rows", Line(PlayerAction.PlayPause).Field.OutlineToken == "border" && Token(Drive.Find<TextBlock>(Line(PlayerAction.PlayPause)).First(t => t.Text == "Play or pause").Foreground) == "text");

        // The 3× scrub.
        Set(PlayerAction.Mute, 'D', KeyModifiers.Ctrl);
        Same("Ctrl + a step key: that row and the 3× scrub row", Red(), "Mute, 3× scrub");
        Same("status names the fixed row", view.Status, "Ctrl+D is used by 3× scrub and Mute. Change one of them to save.");
        Check("3× scrub in red", Token(Drive.Find<TextBlock>(view.Scrub).First(t => t.Text == "3× scrub").Foreground) == "danger"
            && Drive.Find<Border>(view.Scrub).Where(b => b.Child is TextBlock).All(b => Token(b.BorderBrush) == "danger"));
        Drive.Click(Line(PlayerAction.Mute).ResetButton);
        Set(PlayerAction.PreviousFrame, 'S');
        Same("a step key whose Ctrl version is taken: the 3× scrub row and that other row", Red(), "Previous frame, Save frame, Save clip, 3× scrub");
        Set(PlayerAction.PreviousFrame, 'Z');
        Same("the 3× scrub follows the step keys at once", (Red(), string.Join("+", view.Scrub.BackCaps), string.Join("+", view.Scrub.ForwardCaps)), ("", "Ctrl+Z", "Ctrl+D"));
        Drive.Key(Line(PlayerAction.NextFrame).Field, Key.Delete);
        Same("a step key without a key leaves its pair out", (string.Join("+", view.Scrub.BackCaps), view.Scrub.ForwardCaps.Count), ("Ctrl+Z", 0));
        Drive.Click(Line(PlayerAction.NextFrame).ResetButton);

        // Refusals.
        var next = Line(PlayerAction.NextFrame);
        Drive.Click(next.Field);
        next.Press('N', KeyModifiers.Ctrl);
        Same("Ctrl in a step key: refused", (view.Status, view.StatusIsError), ("Step keys cannot include Ctrl. Ctrl with a step key is the 3× scrub.", true));
        Check("refused: nothing changes, listening goes on", next.IsListening && view.Draft[PlayerAction.NextFrame] == new KeyCombo('D') && next.Field.Text == "Press a key");
        next.Press(0x09, KeyModifiers.None);
        Same("Tab: reserved", view.Status, "This key is reserved.");
        next.Press(0x09, KeyModifiers.Shift);
        Same("Shift+Tab: reserved", view.Status, "This key is reserved.");
        next.Press(0x79, KeyModifiers.Shift);
        Same("Shift+F10: reserved", view.Status, "This key is reserved.");
        next.Press('E', KeyModifiers.Win);
        Same("a Windows key combination", view.Status, "Windows uses this key.");
        next.Press(0x73, KeyModifiers.Alt);
        Same("Alt+F4", view.Status, "Windows uses this key.");
        next.Press(0x10, KeyModifiers.Shift);
        Check("the message stays while only a modifier goes down", view.Status == "Windows uses this key." && next.IsListening);
        next.Press('G', KeyModifiers.None);
        Check("the next key is taken and the message goes", !next.IsListening && Shown(PlayerAction.NextFrame) == "G" && !view.StatusIsError && view.Status.EndsWith("unsaved changes"));

        // Save.
        int unsaved = view.UnsavedCount;
        Check("the count of changes", unsaved == PlayerActions.All.Count(a => view.Draft[a.Action] != demo.Keys[a.Action]) && view.Status == $"{unsaved} unsaved changes", unsaved);
        Drive.Click(view.SaveButton);
        Check("Save applies the draft", demo.Keys[PlayerAction.NextFrame] == new KeyCombo('G') && demo.Keys[PlayerAction.PreviousFrame] == new KeyCombo('Z') && demo.Keys[PlayerAction.NextVideo] is null
            && demo.Keys[PlayerAction.Repeat] == new KeyCombo('T', KeyModifiers.Shift) && demo.Settings.Current.Keys[PlayerAction.NextFrame] == new KeyCombo('G'));
        Same("after Save", (view.Status, view.SaveButton.IsEnabled, view.DiscardButton.IsEnabled, view.ResetAllButton.IsEnabled), ("No unsaved changes", false, false, true));
        Check("after Save: changed rows still show their default", Line(PlayerAction.NextFrame).DefaultText == "Default: D" && Line(PlayerAction.NextFrame).ResetButton.IsVisible);

        // Discard.
        Set(PlayerAction.Like, 'K');
        Drive.Click(view.DiscardButton);
        Check("Discard throws the draft away", Shown(PlayerAction.Like) == "None" && view.Status == "No unsaved changes" && demo.Keys[PlayerAction.Like] is null && Shown(PlayerAction.NextFrame) == "G");

        // Reset all.
        Drive.Click(view.ResetAllButton);
        Check("Reset all puts every default into the draft", PlayerActions.All.All(a => view.Draft[a.Action] == a.DefaultKey) && !view.ResetAllButton.IsEnabled && Shown(PlayerAction.NextFrame) == "D");
        Check("Reset all is a change like any other: saved only by Save", demo.Keys[PlayerAction.NextFrame] == new KeyCombo('G') && view.SaveButton.IsEnabled && view.Status == $"{view.UnsavedCount} unsaved changes");
        Drive.Click(view.SaveButton);
        Check("defaults saved", PlayerActions.All.All(a => demo.Keys[a.Action] == a.DefaultKey) && view.Status == "No unsaved changes" && !view.ResetAllButton.IsEnabled);

        // The mouse drawing.
        var mouse = blocks[6];
        var drawing = view.Drawing;
        Same("mouse: canvas 408 x 184 with 16 around it", (drawing.Width, drawing.Height, drawing.Margin, mouse.RowsPanel.ActualWidth, mouse.RowsPanel.ActualHeight), (408.0, 184.0, new Thickness(16), 440.0, 216.0));
        Check("mouse: not clickable", !drawing.IsHitTestVisible);
        Same("mouse: eight shapes", drawing.Shapes.Count(), 8);
        SameList("mouse: callouts", drawing.Callouts.Select(t => $"{t.Text}@{(double.IsNaN(Canvas.GetLeft(t)) ? "r" + (408 - Canvas.GetRight(t)) : "l" + Canvas.GetLeft(t))},{Canvas.GetTop(t)}"),
            "Pan@r138,36", "Hold the left button@r138,58", "and move the mouse@r138,76", "Zoom@l270,22", "Turn the wheel@l270,44", "Fine zoom@l270,102", "Ctrl + wheel@l270,124");
        Check("mouse: titles body-strong in text, second lines note in text-muted", drawing.Callouts.All(t => t.Text is "Pan" or "Zoom" or "Fine zoom"
            ? t.Style == Theme.Style("body-strong") && Token(t.Foreground) == "text" : t.Style == Theme.Style("note") && Token(t.Foreground) == "text-muted"));
        var pan = drawing.Callouts.First();
        Near("mouse: the right-aligned callout ends at 138", At(pan, drawing).X + pan.ActualWidth, 138, 0.5);
        Same("mouse: note", (view.MouseNote, mouse.Note, drawing.Opacity), ("Pan and zoom work with the mouse only. Over the volume slider the wheel changes the volume.", view.MouseNote, 1.0));
        Same("mouse: read out as three sentences", System.Windows.Automation.AutomationProperties.GetName(drawing), "Pan: hold the left button and move the mouse. Zoom: turn the wheel. Fine zoom: Ctrl + wheel.");
        demo.Settings.Update(s => s with { Bar = s.Bar.With(BarPart.PanAndZoom, false) });
        Same("pan and zoom off: the drawing fades, another note", (drawing.Opacity, view.MouseNote), (0.45, "Pan and zoom is switched off in Control bar setup."));
        Same("pan and zoom off: the sentence as shown", new TextRange(mouse.NoteElement.ContentStart, mouse.NoteElement.ContentEnd).Text, "Pan and zoom is switched off in Control bar setup.");
        Check("pan and zoom off: the words Control bar setup are a link in accent", view.MouseLink != null && new TextRange(view.MouseLink.ContentStart, view.MouseLink.ContentEnd).Text == "Control bar setup"
            && Token(view.MouseLink.Foreground) == "accent");
        view.MouseLink!.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
        Check("the link opens Control bar setup", window.IsBarSetupOpen);
        demo.Settings.Update(s => s with { Bar = BarParts.Default });
        window.Open(SettingsSection.KeyboardShortcuts);
        Drive.Pump();
        Check("pan and zoom on again", drawing.Opacity == 1 && view.MouseLink is null && mouse.Note == KeysSection.MouseOn);
        CloseSettings(demo);
        await Task.CompletedTask;
    }

    // ---- leaving with unsaved keys ----

    private static async Task SettingsLeave()
    {
        var demo = OpenSettings("leave");
        var window = demo.Window;
        var view = SectionOf<KeysSection>(demo, SettingsSection.KeyboardShortcuts);
        KeyCombo z = new('Z'), l = new('L');
        // Keys no action has by default: F G I K N T U V X Y Z.
        void Change(string keys, bool clash = false)
        {
            var actions = new[] { PlayerAction.Like, PlayerAction.Rotate, PlayerAction.Mute };
            for (int i = 0; i < keys.Length; i++)
            {
                int at = i;
                view.Edit(() => view.Draft.Set(actions[at], new KeyCombo(keys[at])));
            }
            if (clash) view.Edit(() => view.Draft.Set(PlayerAction.SaveFrame, new KeyCombo(0x20)));
        }
        string Asked() => window.OpenQuestion is { } q
            ? string.Join(" | ", Drive.Find<TextBlock>(q.Frame).Select(t => t.Text).Where(t => t.Length > 0).Distinct()) : "no question";
        async Task Answer(Func<Question, object> with)
        {
            Drive.Pump();
            switch (with(window.OpenQuestion!))
            {
                case KitButton button: Drive.Click(button); break;
                default: Drive.Key(window.OpenQuestion!.PrimaryButton, Key.Escape); break;
            }
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            Drive.Pump();
        }

        Check("no changes: no question, nothing to save", !window.HasUnsavedKeys);
        Drive.Click(window.SectionRows[0]);
        Check("no changes: a section opens at once", window.Section == SettingsSection.Playback && window.OpenQuestion is null);
        window.Open(SettingsSection.KeyboardShortcuts);

        // 1. Choosing another section.
        Change("Z");
        Check("the window knows about the unsaved keys", window.HasUnsavedKeys);
        Drive.Click(window.SectionRows[0]);
        Same("another section: the question", Asked(), "Save your key changes? | You changed 1 key and have not saved it. | Discard | Save");
        Check("another section: nothing happens before the answer", window.Section == SettingsSection.KeyboardShortcuts && demo.Keys[PlayerAction.Like] == l);
        Check("the question: Discard plain, Save primary", window.OpenQuestion!.PrimaryButton.Style == Theme.Style("button-primary") && window.OpenQuestion.OtherButton.Style != Theme.Style("button-primary"));
        await Answer(_ => "Esc");
        Check("Esc stays: the section and the draft are kept", window.OpenQuestion is null && window.Section == SettingsSection.KeyboardShortcuts && view.Draft[PlayerAction.Like] == z && demo.Keys[PlayerAction.Like] == l);
        Drive.Key(window.SectionRows[4], Key.Up);
        Check("Up in the section list asks as well", window.OpenQuestion != null && window.Section == SettingsSection.KeyboardShortcuts);
        await Answer(q => q.PrimaryButton);
        Check("Save: saved, then the section opens", demo.Keys[PlayerAction.Like] == z && window.Section == SettingsSection.Saving && window.OpenQuestion is null && !window.HasUnsavedKeys);

        window.Open(SettingsSection.KeyboardShortcuts);
        Change("YXV");
        Drive.Click(window.SectionRows[5]);
        Same("three changes: the text counts them", Asked(), "Save your key changes? | You changed 3 keys and have not saved them. | Discard | Save");
        await Answer(q => q.OtherButton);
        Check("Discard: not saved, then the section opens", demo.Keys[PlayerAction.Rotate] == new KeyCombo('R') && demo.Keys[PlayerAction.Mute] == new KeyCombo('M') && window.Section == SettingsSection.About);
        window.Open(SettingsSection.KeyboardShortcuts);
        Check("Discard: the draft is the saved keys again", !view.Draft.HasUnsavedChanges && view.Status == "No unsaved changes" && view.Draft[PlayerAction.Like] == z);

        // 2. Opening a search result.
        Change("UT");
        window.Search.Text = "theme";
        Drive.Pump();
        Check("showing results does not ask", window.OpenQuestion is null && window.ShownTitle == "Results");
        Drive.Click(window.ResultRows[0].Row);
        Same("a search result: the question", Asked(), "Save your key changes? | You changed 2 keys and have not saved them. | Discard | Save");
        await Answer(_ => "Esc");
        Check("Esc stays: the results are still shown, the draft is kept", window.ShownTitle == "Results" && window.Section == SettingsSection.KeyboardShortcuts && view.Draft.HasUnsavedChanges);
        Drive.Click(window.ResultRows[0].Row);
        await Answer(q => q.PrimaryButton);
        Check("Save: saved, the result opens with the ring on its control", demo.Keys[PlayerAction.Rotate] == new KeyCombo('T') && window.Section == SettingsSection.Appearance && window.Search.Text == ""
            && window.Revealed is DropDown { Title: "Theme" }, window.Revealed);

        // A click on a section while results are shown asks, too.
        window.Open(SettingsSection.KeyboardShortcuts);
        Change("N", clash: true);
        window.Search.Text = "about";
        Drive.Click(window.SectionRows[0]);
        Same("with a clash: another question", Asked(), "Some keys clash | Key changes cannot be saved while two actions use the same key. | Discard | Keep editing");
        await Answer(q => q.PrimaryButton);
        Check("Keep editing stays", window.OpenQuestion is null && window.Section == SettingsSection.KeyboardShortcuts && view.Draft.HasUnsavedChanges && demo.Keys[PlayerAction.SaveFrame] == new KeyCombo('S'));
        window.Search.Clear();

        // 3. Closing the window.
        bool closed = false;
        window.Closed += (_, _) => closed = true;
        window.Close();
        Drive.Pump();
        Same("closing with a clash: the question", (Asked(), closed), ("Some keys clash | Key changes cannot be saved while two actions use the same key. | Discard | Keep editing", false));
        await Answer(_ => "Esc");
        Check("Esc stays: the window is open", !closed && window.IsVisible && window.OpenQuestion is null);
        Drive.Click(view.Line(PlayerAction.SaveFrame).ResetButton);
        window.Close();
        Drive.Pump();
        Same("closing without a clash: the question", (Asked(), closed), ("Save your key changes? | You changed 1 key and have not saved it. | Discard | Save", false));
        await Answer(q => q.PrimaryButton);
        Check("Save: saved, then the window closes", closed && demo.Keys[PlayerAction.Like] == new KeyCombo('N'));
        demo.Settings.Dispose();

        // Discard on closing; the link to Control bar setup; closing without the question.
        demo = OpenSettings("leave-2");
        window = demo.Window;
        view = SectionOf<KeysSection>(demo, SettingsSection.KeyboardShortcuts);
        Change("Z");
        demo.Settings.Update(s => s with { Bar = s.Bar.With(BarPart.PanAndZoom, false) });
        view.MouseLink!.RaiseEvent(new RoutedEventArgs(Hyperlink.ClickEvent));
        Check("the link to Control bar setup asks first", window.OpenQuestion != null && !window.IsBarSetupOpen);
        await Answer(_ => "Esc");
        closed = false;
        window.Closed += (_, _) => closed = true;
        window.Close();
        Drive.Pump();
        await Answer(q => q.OtherButton);
        Check("Discard on closing: not saved, the window closes", closed && demo.Keys[PlayerAction.Like] == l);
        demo.Settings.Dispose();

        demo = OpenSettings("leave-3");
        view = SectionOf<KeysSection>(demo, SettingsSection.KeyboardShortcuts);
        Change("Z");
        closed = false;
        demo.Window.Closed += (_, _) => closed = true;
        demo.Window.CloseNow();
        Check("CloseNow closes without the question and saves nothing", closed && demo.Keys[PlayerAction.Like] == l);
        demo.Settings.Dispose();
    }
}
