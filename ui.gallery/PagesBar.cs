using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using FramePlayer.Core;

namespace FramePlayer.Ui.Gallery;

/// <summary>
/// The controls bar (DESIGN.md section 4) for the gallery: its page, its pictures (--shots writes them into the
/// folder "bar": sheets of captioned bars, to compare with the design), and what the gallery window needs to try
/// the new buttons by hand.
/// </summary>
internal static class PagesBar
{
    private static readonly BarParts AllParts = new(true, true, true, true);
    private static readonly LoopRange SampleLoop = LoopRange.None(Dummy.Video.FrameCount).SetStart(3600).SetEnd(8100);

    /// <summary>One bar of a sheet: what it shows, how wide, and what is done to it once it is laid out (pointer, drag).</summary>
    private sealed record Shown(string Caption, double Width, ControlsBar Bar, Action<ControlsBar>? Then = null, double Shrink = 1);

    private static ControlsBar Bar(BarParts parts, Action<ControlsBar>? set = null) => Shots.Bar(b =>
    {
        b.Parts = parts;
        (b.CanGoPrevious, b.CanGoNext) = (true, true);
        b.SetFrame(8317);
        set?.Invoke(b);
    });

    private static ControlsBar Preview(BarParts parts, BarPart? hovered)
    {
        var bar = ControlsBar.CreatePreview();
        bar.ShowPreview(BarLayout.Preview(parts, hovered));
        return bar;
    }

    // ---- the gallery page ----

    public static FrameworkElement Build() => Sheet(880,
    [
        new("Everything on, playing, liked, Repeat one video", 880, Bar(AllParts, b => { b.IsPlaying = true; b.IsLiked = true; b.Repeat = RepeatMode.One; b.CanResetZoom = true; })),
        new("The default setup (no stamp), a loop range on, a clip being saved", 880, Bar(BarParts.Default, b => { b.Loop = SampleLoop; b.ClipProgress = 0.42; })),
        new("The range remembered but switched off; the narrowest bar", 624, Bar(BarParts.Default, b => b.Loop = SampleLoop.Toggle(0))),
        new("Control bar size 80 %", 880, Bar(AllParts, b => b.BarSize = 80)),
        new("Control bar size 160 %", 1280, Bar(AllParts, b => b.BarSize = 160)),
        new("Control bar size 160 %, read-outs at the text size", 1280, Bar(AllParts, b => (b.BarSize, b.ReadoutsFollowBar) = (160, false))),
        new("No video", 880, new ControlsBar { Parts = AllParts }),
        new("The preview of Settings: the sample state", 880, Preview(BarParts.Default, null)),
        new("The preview: Pan and zoom would be removed", 880, Preview(BarParts.Default, BarPart.PanAndZoom)),
        new("The preview: the frame stamp would be added", 880, Preview(BarParts.Default, BarPart.FrameStamp)),
    ]).Panel;

    private static (StackPanel Panel, List<Shown> Bars) Sheet(double width, List<Shown> bars)
    {
        var panel = Pages.Page();
        foreach (var shown in bars)
        {
            panel.Children.Add(Pages.Text($"{shown.Caption}  ·  {shown.Width} wide{(shown.Shrink == 1 ? "" : $", drawn at {shown.Shrink:0.###}")}", "section"));
            shown.Bar.Width = shown.Width;
            FrameworkElement content = shown.Bar;
            if (shown.Shrink != 1) content = new Border { CornerRadius = Metrics.RadiusMd, ClipToBounds = true, Child = new Viewbox { Width = shown.Width * shown.Shrink, Child = shown.Bar } };
            content.HorizontalAlignment = HorizontalAlignment.Left;
            content.Margin = new Thickness(0, Metrics.Space2, 0, Metrics.Space4);
            panel.Children.Add(content);
        }
        return (panel, bars);
    }

    // ---- pictures ----

    public static void Shoot(string folder)
    {
        var dark = Theme.Current;
        foreach (var theme in new[] { ThemeKind.Dark, ThemeKind.Light })
        {
            Theme.Apply(theme, Theme.DefaultAccent);
            string id = theme.ToString().ToLowerInvariant();
            Take(folder, $"widths-{id}", 1280, Widths());
            Take(folder, $"parts-{id}", 1000, Parts());
            Take(folder, $"states-{id}", 1000, States());
            Take(folder, $"loop-{id}", 1000, Loops());
            Take(folder, $"preview-{id}", 880, Previews());
        }
        Theme.Apply(ThemeKind.Dark, Theme.DefaultAccent);
        foreach (double scale in new[] { 1.25, 1.5, 2 })
            Take(folder, $"scale-{scale * 100}", 1000,
            [
                new("Everything on", 1000, Bar(AllParts, b => { b.Loop = SampleLoop; b.IsLiked = true; b.ClipProgress = 0.42; })),
                new("Default setup, narrow", 695, Bar(BarParts.Default, b => b.Loop = SampleLoop), b => b.Timeline.PointerMove(300)),
            ], scale);
        Theme.Apply(dark, Theme.DefaultAccent);
    }

    private static List<Shown> Widths()
    {
        var list = new List<Shown>();
        foreach (double width in new[] { 1280.0, 1000, 894, 893, 716, 715, 624 }) list.Add(new($"Everything on (stamp): total from 894, slider from 716", width, Bar(AllParts)));
        foreach (double width in new[] { 1280.0, 840, 839, 696, 695, 624 }) list.Add(new("Default setup: resets from 840, Rotate from 696", width, Bar(BarParts.Default)));
        list.Add(new("A video over an hour, everything on", 1000, Shots.Bar(b => { b.SetVideo(FrameTimeline.ConstantRate(3734 * 24 + 1, 24, 1)); b.Parts = AllParts; b.SetFrame(50000); })));
        return list;
    }

    private static List<Shown> Parts() =>
    [
        new("Everything on", 1000, Bar(AllParts, b => b.Loop = SampleLoop)),
        new("Default: Frame stamp off", 1000, Bar(BarParts.Default, b => b.Loop = SampleLoop)),
        new("Frame scrubbing off (takes the stamp with it)", 1000, Bar(AllParts with { FrameScrubbing = false }, b => b.Loop = SampleLoop)),
        new("Pan and zoom off", 1000, Bar(AllParts with { PanAndZoom = false }, b => b.Loop = SampleLoop)),
        new("Clip options off (no band, no handles)", 1000, Bar(AllParts with { ClipOptions = false }, b => b.Loop = SampleLoop)),
        new("Everything off", 1000, Bar(new BarParts(false, false, false, false), b => b.Loop = SampleLoop)),
        new("Everything off, narrowest", 624, Bar(new BarParts(false, false, false, false))),
    ];

    private static List<Shown> States() =>
    [
        new("No video", 1000, new ControlsBar { Parts = AllParts }),
        new("Paused, nothing set: Repeat off (grey), resets and list ends disabled, Save clip disabled", 1000, Shots.Bar(b => { b.Parts = AllParts; b.SetFrame(8317); })),
        new("Playing, liked, Repeat one video, can reset", 1000, Bar(AllParts, b => { b.IsPlaying = true; b.IsLiked = true; b.Repeat = RepeatMode.One; b.CanResetPan = b.CanResetZoom = true; })),
        new("Repeat whole list; pointer on the timeline; Rotate under the pointer, Save frame pressed", 1000, Bar(AllParts, b => b.Repeat = RepeatMode.All),
            b => { b.Timeline.PointerMove(520); Pages.Hot(b.RotateButton); Pages.Down(b.SaveFrameButton); }),
        new("Hover label at the left end: over the clock, inside the bar's edge", 1000, Bar(AllParts), b => b.Timeline.PointerMove(1)),
        new("Dragging to the end; muted at 65 %", 1000, Bar(AllParts, b => { b.Volume.Volume = 0.65; b.Volume.IsMuted = true; }), b => { b.Timeline.PointerDown(400); b.Timeline.PointerMove(5000); }),
        new("Clip being saved, 42 %", 1000, Bar(AllParts, b => { b.Loop = SampleLoop; b.ClipProgress = 0.42; })),
        new("Clip saved and frame saved: ticks", 1000, Bar(AllParts, b => { b.Loop = SampleLoop; b.ShowClipSaved(); b.ShowSaved(); })),
        new("No encoder on this PC; no sound; More open", 1000, Bar(AllParts, b => { b.Loop = SampleLoop; b.CanSaveClips = false; b.Volume.HasSound = false; b.IsMoreOpen = true; })),
        new("Jump box open", 1000, Bar(AllParts), b => b.Readout.OpenJumpBox()),
        new("Jump box refused", 1000, Bar(AllParts), b => { b.Readout.OpenJumpBox(); b.Readout.JumpBox.Text = "s14f75"; b.Readout.Submit(); }),
        new("Stamp switched off, Jump key pressed: it appears for typing", 1000, Bar(BarParts.Default), b => b.OpenJumpBox()),
        new("Fullscreen: always dark", 1000, Bar(AllParts, b => { b.IsFullscreen = true; b.Loop = SampleLoop; b.IsLiked = true; })),
    ];

    private static List<Shown> Loops() =>
    [
        new("Range on", 1000, Bar(BarParts.Default, b => b.Loop = SampleLoop)),
        new("Range remembered but off", 1000, Bar(BarParts.Default, b => b.Loop = SampleLoop.Toggle(0))),
        new("Pointer on the start handle: its stamp over the handle", 1000, Bar(BarParts.Default, b => b.Loop = SampleLoop), b => b.Timeline.PointerMove(b.Timeline.PositionOf(3600) - 5)),
        new("Dragging the end handle", 1000, Bar(BarParts.Default, b => b.Loop = SampleLoop),
            b => { b.Timeline.PointerDown(b.Timeline.PositionOf(8100) + 2); b.Timeline.PointerMove(b.Timeline.PositionOf(12000) + 2); b.SetFrame(12000); }),
        new("Thumb on the start handle", 1000, Bar(BarParts.Default, b => { b.Loop = SampleLoop; b.SetFrame(3600); })),
        new("The whole video", 1000, Bar(BarParts.Default, b => b.Loop = LoopRange.None(18000).SetStart(0).SetEnd(17999))),
        new("Two frames, at the end", 1000, Bar(BarParts.Default, b => b.Loop = LoopRange.None(18000).SetStart(17998).SetEnd(17999))),
        new("A short range", 1000, Bar(BarParts.Default, b => b.Loop = LoopRange.None(18000).SetStart(9000).SetEnd(9150))),
        new("Narrowest bar", 624, Bar(BarParts.Default, b => b.Loop = SampleLoop)),
    ];

    private static List<Shown> Previews()
    {
        var off = new BarParts(true, false, false, false);
        var list = new List<Shown>
        {
            new("Sample state, default setup", 880, Preview(BarParts.Default, null)),
            new("Sample state, everything on", 880, Preview(AllParts, null)),
            new("As Settings draws it: 680 / 880", 880, Preview(BarParts.Default, null), Shrink: 680.0 / 880),
        };
        foreach (var part in Enum.GetValues<BarPart>()) list.Add(new($"Everything on, pointer on {part}: would be removed", 880, Preview(AllParts, part)));
        foreach (var part in new[] { BarPart.FrameStamp, BarPart.PanAndZoom, BarPart.ClipOptions }) list.Add(new($"These off, pointer on {part}: would be added", 880, Preview(off, part)));
        list.Add(new("Everything but scrubbing off", 880, Preview(off, null)));
        list.Add(new("As Settings draws it, Clip options would be removed", 880, Preview(AllParts, BarPart.ClipOptions), Shrink: 680.0 / 880));
        return list;
    }

    /// <summary>One sheet as a PNG. Without a window, so the scaling is given to everything by hand after the first layout.</summary>
    private static void Take(string folder, string name, double width, List<Shown> bars, double scale = 1)
    {
        var (panel, _) = Sheet(width, bars);
        width += 2 * Metrics.Space5; // the page's margin
        var root = new Border { Child = panel };
        root.SetResourceReference(Border.BackgroundProperty, "bg");
        root.SetResourceReference(FrameworkElement.StyleProperty, "surface");
        double height = 0;
        void Layout()
        {
            VisualTreeHelper.SetRootDpi(root, new DpiScale(scale, scale));
            foreach (var element in Drive.Find<FrameworkElement>(root))
            {
                element.InvalidateMeasure();
                element.InvalidateArrange();
            }
            root.Measure(new Size(width, double.PositiveInfinity));
            height = Math.Ceiling(root.DesiredSize.Height);
            root.Arrange(new Rect(0, 0, width, height));
            root.UpdateLayout();
            Drive.Pump();
        }
        Layout();
        Layout();
        foreach (var shown in bars) shown.Then?.Invoke(shown.Bar);
        Layout();
        Drive.Save(Drive.Photo(root, width, height, scale), Path.Combine(folder, name + ".png"));
        foreach (var shown in bars) shown.Bar.Readout.CloseJumpBox();
        root.Child = null;
    }

    // ---- the gallery window ----

    /// <summary>Makes the buttons the gallery window does not know do something: Repeat, the loop range, a clip that "saves" for five seconds, More.</summary>
    public static void Demo(ControlsBar bar, Func<int> frame, NoticeView notices)
    {
        (bar.CanGoPrevious, bar.CanGoNext) = (true, true);
        var saving = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        void Stop(Notice told)
        {
            saving.Stop();
            notices.ShowBase(null);
            notices.Show(told);
        }
        void Cancel()
        {
            bar.ClipProgress = null;
            Stop(Notice.ClipNotSaved());
        }
        saving.Tick += (_, _) =>
        {
            double share = (bar.ClipProgress ?? 0) + 0.01;
            if (share < 1)
            {
                bar.ClipProgress = share;
                notices.ShowBase(Notice.SavingClip(share, Cancel));
                return;
            }
            bar.ShowClipSaved();
            Stop(Notice.ClipSaved("IMG_7_m01s00f000-m02s15f000.mp4", () => { }));
        };
        bar.RepeatClicked += (_, _) => bar.Repeat = bar.Repeat.Next();
        bar.LoopRangeClicked += (_, _) => bar.Loop = (bar.Loop ?? LoopRange.None(bar.Timeline.FrameCount)).Toggle(frame());
        bar.SaveClipClicked += (_, _) =>
        {
            bar.ClipProgress = 0;
            saving.Start();
        };
        bar.CancelClipClicked += (_, _) => Cancel();
        bar.PreviousClicked += (_, _) => notices.Show(new Notice("Previous video (the gallery has no list)", Time: TimeSpan.FromSeconds(1.5)));
        bar.NextClicked += (_, _) => notices.Show(new Notice("Next video (the gallery has no list)", Time: TimeSpan.FromSeconds(1.5)));
        bar.MoreClicked += (_, _) => bar.IsMoreOpen = !bar.IsMoreOpen;
    }
}
