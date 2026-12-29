using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FramePlayer.Core;
using FramePlayer.Engine;
using FramePlayer.Ui;

namespace FramePlayer.Testing;

/// The checks, part by part.
sealed partial class AppTest
{
    // ---- starting and opening ----

    bool ShowsError(string body) => Until(() => window.Message.IsVisible && window.Message.TitleText == "Can't open this video" && window.Message.BodyText == body);

    void StartEmpty()
    {
        Settle();
        Same(Ui(() => window.Title), AppInfo.Name, "no file: title");
        Expect(Ui(() => !window.Video.IsVisible && window.Message.IsVisible && window.Message.TitleText == "Drop a video here"), "no file: hint shown, video window hidden");
        Expect(Ui(() => !Bar.PlayPauseButton.IsEnabled && !Bar.SaveFrameButton.IsEnabled && !Bar.LikeButton.IsEnabled), "no file: play, save and like are greyed out");
        foreach (int key in new[] { Space, NextKey, PreviousKey, 'J', 'R', PanKey, ZoomKey, 'W', Backslash, 'S', 'L', Left, Right, PageUp, PageDown, 'C', 'O', 'P', LeftBracket, RightBracket }) Tap(key);
        Tap('S', ctrl: true);
        Expect(Ui(() => window.OpenPath == null && !Bar.Readout.IsJumpBoxOpen && window.Shelf.Items.Count == 0 && window.TopBar.Notices.Current == null) && !Directory.Exists(SaveFolder) && !Directory.Exists(ClipsFolder),
            "no file: the video keys do nothing");
        Expect(Ui(() => Bar.RepeatButton.IsEnabled && Bar.FullscreenButton.IsEnabled && Bar.Volume.MuteButton.IsEnabled && !Bar.MoreButton.IsEnabled && !Bar.PreviousButton.IsEnabled && !Bar.NextButton.IsEnabled && !Bar.LoopRangeButton.IsEnabled),
            "no file: Repeat, Fullscreen and Mute work, the rest of the bar is greyed out");
        Shot("01-empty");

        var (code, _) = AppTestRunner.Start([AppTestRunner.Clip, "--data-dir", data], 20);
        Opened(AppTestRunner.Clip);
        Same(code, 0, "a second start hands over its file and ends; exit code");
        Same(Ui(() => window.Title), "av_1080p60_h264_aac.mp4 – Scrubby", "title after that");
        (code, _) = AppTestRunner.Start(["--data-dir", data], 20);
        Expect(code == 0 && Ui(() => window.OpenPath) == AppTestRunner.Clip, "a second start without a file leaves the open video alone");

        string missing = Path.Combine(Work, "gone.mp4"), text = Path.Combine(AppTestRunner.Root, "testclips", "av", "README.txt");
        Ui(() => window.Open(missing));
        Expect(ShowsError("gone.mp4 can't be found."), $"missing file: \"{Ui(() => window.Message.BodyText)}\"");
        Expect(Ui(() => !window.Video.IsVisible && !Bar.PlayPauseButton.IsEnabled && window.TopBar.FileName == "gone.mp4") && player.Index == null, $"missing file: video closed, controls greyed out, name in the title ({Ui(() => $"{window.Video.IsVisible}, {Bar.PlayPauseButton.IsEnabled}, {window.TopBar.FileName}")}, {player.Index})");
        Ui(() => window.Open(text));
        Expect(ShowsError("README.txt is damaged or not a video."), $"not a video: \"{Ui(() => window.Message.BodyText)}\"");
        string empty = Path.Combine(Work, "sound only.mp4");
        if (!File.Exists(empty)) File.WriteAllBytes(empty, []);
        Ui(() => window.Open(empty));
        Expect(ShowsError("sound only.mp4 is damaged or not a video."), $"empty file: \"{Ui(() => window.Message.BodyText)}\"");
        string busy = Path.Combine(Work, "busy.mp4");
        File.Copy(AppTestRunner.Clip, busy, true);
        using (new FileStream(busy, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Ui(() => window.Open(busy));
            Expect(ShowsError("busy.mp4 can't be read. Another program may be using it, or the drive is gone."), $"locked file: \"{Ui(() => window.Message.BodyText)}\"");
        }

        // A file that takes long: a pipe that gives nothing yet.
        using (var slow = new System.IO.Pipes.NamedPipeServerStream("slow video.mp4", System.IO.Pipes.PipeDirection.InOut))
        {
            Ui(() => window.Open(@"\\.\pipe\slow video.mp4"));
            Settle();
            Expect(Ui(() => window.Title == "slow video.mp4 – Scrubby" && !window.Video.IsVisible && !Bar.PlayPauseButton.IsEnabled), "opening: the new name at once, no picture, controls greyed out");
            Expect(Until(() => window.TopBar.OpeningName == "slow video.mp4", 4), $"after 2 s the top bar says it is opening: \"{Ui(() => window.TopBar.OpeningName)}\"");
        }
        Expect(Until(() => window.Message.TitleText == "Can't open this video"), "and when it breaks off, the error");

        // Quickly one after the other: only the last one counts, whatever the others end in.
        Ui(() => { window.Open(missing); window.Open(AppTestRunner.RealClip); window.Open(text); window.Open(AppTestRunner.Clip); });
        Opened(AppTestRunner.Clip);
        Thread.Sleep(1500);
        Expect(Ui(() => window.OpenPath == AppTestRunner.Clip && window.Video.IsVisible && !window.Message.IsVisible), "four files asked for at once: the last one is open");
        Expect(Ui(() => Keyboard.FocusedElement == window.Home), "the keyboard focus is on the video");

        Ui(() => DropOnWindow(AppTestRunner.RealClip));
        Opened(AppTestRunner.RealClip);
        Expect(true, "a file dropped on the window opens");
        Ui(() => DropOnVideo(AppTestRunner.Clip));
        Opened(AppTestRunner.Clip);
        Expect(true, "a file dropped on the video opens");
        Expect(Ui(() => !DropOnVideo(text)), "a text file is refused as a drop");
    }

    void DropOnWindow(string file)
    {
        // DragEventArgs has no public constructor.
        var drop = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null,
            [new DataObject(DataFormats.FileDrop, new[] { file }), DragDropKeyStates.None, DragDropEffects.Copy, window, new Point(300, 300)], null)!;
        drop.RoutedEvent = DragDrop.PreviewDropEvent;
        window.RaiseEvent(drop);
    }

    /// Through the same COM calls as Windows makes. False when it was refused.
    bool DropOnVideo(string file)
    {
        VideoDrop.IDropTarget target = new VideoDrop(path => window.Dispatcher.BeginInvoke(() => window.Open(path)));
        var com = (System.Runtime.InteropServices.ComTypes.IDataObject)new DataObject(DataFormats.FileDrop, new[] { file });
        int effect = 1;
        target.DragEnter(com, 0, 0, ref effect);
        if (effect == 0) return false;
        target.Drop(com, 0, 0, ref effect);
        return true;
    }

    void StartFile()
    {
        Opened();
        Same(Ui(() => window.Title), "av_1080p60_h264_aac.mp4 – Scrubby", "title");
        Expect(!player.IsPlaying && player.ShownFrame == 0, "opens paused on frame 0");
        Same(VideoRect(), VideoSlot(), "the video window fills its place exactly");
        Expect(Ui(() => Keyboard.FocusedElement == window.Home), "the keyboard focus is on the video");
        AsInstalled();
        CaptionButtons();
        TabOrder();
    }

    /// The first start of a fresh installation: what SPEC V1, V2 and V10 say it starts with.
    void AsInstalled()
    {
        AppSettings s = window.Settings.Current;
        Expect(File.Exists(Path.Combine(data, "settings.json")) && s.PicturesFolder == SaveFolder && s.HdrFolder == Path.Combine(SaveFolder, "HDR") && s.ClipsFolder == ClipsFolder,
            $"the settings and the three save folders are below the data folder ({s.PicturesFolder}, {s.HdrFolder}, {s.ClipsFolder})");
        Expect(Ui(() => Theme.Current == ThemeKind.Dark && Theme.Accent == "sandstone"), $"dark theme, sandstone accent ({Ui(() => $"{Theme.Current}, {Theme.Accent}")})");
        Expect(Ui(() => !Bar.Readout.IsVisible && Bar.LoopRangeButton.IsVisible && Bar.ResetPanButton.IsVisible && Bar.Parts == BarParts.Default), "bar as installed: no frame stamp, the other parts on");
        Same(player.BufferBytes, player.BufferLimits.Default, "buffer: the size worked out from the graphics card");
        Expect(!player.SmallBuffer && player.PanZoomEnabled && player.ViewInHdr && !player.RepeatVideo && Ui(() => Bar.Repeat) == RepeatMode.Off, "frame scrubbing and pan and zoom on, view in HDR on, repeat off");
        Expect(Ui(() => window.Side.Tab == SideMenuTab.Liked && window.Side.MenuWidth == 300 && window.Side.Playing == PlaySource.Folder), "side menu: 300 wide, Liked tab, playing from the folder");
    }

    /// What Windows answers for points of the top bar decides about dragging, Snap Layouts and the buttons.
    void CaptionButtons()
    {
        Win32.Rect r = WindowRect(), b = Win32.CaptionButtons(window.Hwnd);
        double scale = Ui(() => VisualTreeHelper.GetDpi(window).DpiScaleX);
        int y = r.Top + b.Top + b.Height / 2, third = b.Width / 3;
        Line($"  caption buttons {b} in {r}, kept free: {Ui(() => window.TopBar.CaptionButtonsWidth):F1}");
        Same(HitTest(r.Left + b.Left + third / 2, y), 8, "Windows' minimise button is where it is drawn");
        Same(HitTest(r.Left + b.Left + third * 3 / 2, y), 9, "Windows' maximise button (Snap Layouts hangs on this answer)");
        Same(HitTest(r.Left + b.Left + third * 5 / 2, y), 20, "Windows' close button");
        Same(HitTest(r.Left + (int)(600 * scale), y), 2, "empty top bar drags the window");
        Same(HitTest(r.Left + r.Width - 2, r.Top + r.Height / 2), 11, "right edge beside the video resizes the window");
        Same(HitTest(r.Left + r.Width / 2, r.Bottom - 2), 15, "bottom edge resizes the window");
        Point open = Ui(() => window.TopBar.OpenButton.PointToScreen(new Point(16, 16)));
        Same(HitTest((int)open.X, (int)open.Y), 1, "the Open button belongs to the program");
        double[] lefts = Ui(() => new[] { window.TopBar.SideMenuButton, window.TopBar.SettingsButton, window.TopBar.OpenButton }.Select(button => button.TranslatePoint(new Point(), window.TopBar).X).ToArray());
        Expect(lefts.SequenceEqual([8.0, 44, 80]), $"Side menu, Settings and Open stand at the left, 4 apart ({string.Join(", ", lefts)})");
        Expect(Ui(() => window.TopBar.CaptionButtonsWidth) >= b.Width / scale - 0.5, "the top bar keeps Windows' caption buttons free");
    }

    /// What Windows would find under the mouse: the video's window first, then the main window.
    int HitTest(int x, int y)
    {
        int at = (y << 16) | (x & 0xFFFF);
        if (VideoRect().Contains(x, y))
        {
            int video = (int)Ui(() => Input.SendMessageW(window.Video.Handle, Win32.WmNcHitTest, 0, at));
            if (video != Win32.HtTransparent) return video;
        }
        return (int)Ui(() => Input.SendMessageW(window.Hwnd, Win32.WmNcHitTest, 0, at));
    }

    /// DESIGN.md 13.2, with every stop there: a liked video, a zoomed picture, a loop range, the frame stamp on.
    void TabOrder()
    {
        Set(s => s with { Bar = s.Bar with { FrameStamp = true }, Repeat = RepeatMode.All });
        Expect(Ui(() => Bar.Readout.IsVisible), "the frame stamp switched on in the settings appears on the bar at once");
        Tap('L');
        Until(() => window.Side.LikedRows.Count == 1);
        Wheel(3, 300, 300, false);
        Ui(() => window.Run(PlayerAction.LoopRange));
        Until(() => window.Side.FolderRows.Count > 1 && Bar.CanGoNext && Bar.SaveClipButton.IsEnabled && Bar.CanResetZoom);
        var names = new List<string>();
        Ui(() =>
        {
            var parts = new Dictionary<object, string>
            {
                [window.Home] = "video", [window.TopBar.SideMenuButton] = "side menu", [window.TopBar.SettingsButton] = "settings", [window.TopBar.OpenButton] = "open",
                [Bar.Timeline] = "timeline", [Bar.Volume.MuteButton] = "mute", [Bar.Volume.Slider] = "volume", [Bar.Readout.Button] = "stamp", [Bar.RepeatButton] = "repeat",
                [Bar.PreviousButton] = "previous", [Bar.PlayPauseButton] = "play", [Bar.NextButton] = "next", [Bar.LoopRangeButton] = "loop range", [Bar.SaveClipButton] = "save clip",
                [Bar.SaveFrameButton] = "save frame", [Bar.LikeButton] = "like", [Bar.RotateButton] = "rotate", [Bar.ResetPanButton] = "reset pan", [Bar.ResetZoomButton] = "reset zoom",
                [Bar.FullscreenButton] = "fullscreen", [Bar.MoreButton] = "more",
            };
            window.Home.Focus();
            for (int i = 0; i < 40; i++)
            {
                object? focused = Keyboard.FocusedElement;
                names.Add(focused is VideoRow ? window.Side.FolderList.IsKeyboardFocusWithin ? "folder list" : "tab's list"
                    : focused is DependencyObject o && window.Side.TabStrip.IsAncestorOf(o) ? "tabs" : focused != null && parts.TryGetValue(focused, out string? name) ? name : $"{focused}");
                (Keyboard.FocusedElement as UIElement)?.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                if (Keyboard.FocusedElement == window.Home) break;
            }
            window.Home.Focus();
        });
        Same(string.Join(", ", names), "video, side menu, settings, open, folder list, tabs, tab's list, timeline, mute, volume, stamp, repeat, previous, play, next, loop range, save clip, " +
            "save frame, like, rotate, reset pan, reset zoom, fullscreen, more", "Tab order");
    }

    void StartFailed(string name, string body)
    {
        Expect(ShowsError(body), $"started with {name}: \"{Ui(() => window.Message.BodyText)}\"");
        Same(Ui(() => window.Title), name + " – Scrubby", "title");
    }

    // ---- every action, by key and by button ----

    void Actions(string clip, string other)
    {
        Opened(clip);
        WaitForCache();
        int middle = player.FrameCount / 2;

        void Both(string name, Action key, Button? button, Action<string> check)
        {
            key();
            check(name + ", key");
            if (button == null) return;
            Expect(Click(button), name + ": button can be pressed");
            check(name + ", button");
        }

        GoTo(middle);
        void Plays(string what, Action press)
        {
            int from = player.ShownFrame;
            press();
            Expect(player.IsPlaying && Ui(() => Bar.IsPlaying) && Until(() => player.ShownFrame > from + 10, 3), $"{what}: plays, frame {from} -> {player.ShownFrame}");
            press();
            Settle();
            int at = player.ShownFrame;
            Thread.Sleep(150);
            Expect(!player.IsPlaying && !Ui(() => Bar.IsPlaying) && player.ShownFrame == at, $"{what}: pauses at {at}");
        }
        Plays("Play/Pause, key", () => Tap(Space));
        Plays("Play/Pause, button", () => Click(Bar.PlayPauseButton));
        WaitForCache();

        GoTo(middle);
        Tap(NextKey); Shows(middle + 1, "Next Frame, key");
        Tap(PreviousKey); Shows(middle, "Previous Frame, key");

        Both("Jump to Position", () => Tap('J'), null, what => Expect(Ui(() => Bar.Readout.IsJumpBoxOpen && Bar.Readout.JumpBox.Text == player.Label(middle) && Bar.Readout.JumpBox.IsKeyboardFocused), what + ": box open with the position in it"));
        Tap(Esc);
        Expect(Ui(() => !Bar.Readout.IsJumpBoxOpen && Keyboard.FocusedElement == window.Home) && player.ShownFrame == middle, "Esc closes the jump box, nothing moves, focus on the video");
        Click(Ui(() => Bar.Readout.Button));
        Expect(Ui(() => Bar.Readout.IsJumpBoxOpen), "Jump to Position, click on the read-out: box open");
        VideoMouse(Win32.WmLeftDown, 50, 50); VideoMouse(Win32.WmLeftUp, 50, 50); Settle();
        Expect(Ui(() => !Bar.Readout.IsJumpBoxOpen), "a click on the video closes it");

        bool muted = false;
        Both("Mute", () => Tap('M'), Bar.Volume.MuteButton, what => { muted = !muted; Expect(player.Muted == muted && Ui(() => Bar.Volume.IsMuted) == muted, $"{what}: muted {muted}"); });
        Tap(Up);
        Expect(Math.Abs(player.Volume - 0.06) < 1e-9 && Ui(() => Bar.Volume.Volume) == player.Volume, $"Volume Up, key: {player.Volume:P0}");
        Tap(Down);
        Expect(Math.Abs(player.Volume - 0.01) < 1e-9, $"Volume Down, key: {player.Volume:P0}");
        Tap('M'); Tap(Up);
        Expect(!player.Muted, "raising the volume unmutes");
        Tap(Down); Tap(Down);
        Expect(player.Volume == 0, "volume stops at 0 %");
        Tap('M');
        if (player.Muted) Tap('M');
        Expect(player.Volume == 0.5 && !player.Muted, "unmuting from 0 % gives 50 %");
        Ui(() => Bar.Volume.Volume = 0.01);
        player.Volume = 0.01;

        int turn = player.View.Rotation;
        Both("Rotate", () => Tap('R'), Bar.RotateButton, what => { turn = (turn + 90) % 360; Same(player.View.Rotation, turn, what); });
        Tap('R'); Tap('R');

        void Zoomed()
        {
            Win32.Rect v = VideoRect();
            Wheel(4, v.Width / 3, v.Height / 3, false);
            VideoMouse(Win32.WmLeftDown, 200, 200); VideoMouse(Win32.WmMouseMove, 230, 220, 1); VideoMouse(Win32.WmLeftUp, 230, 220);
            Settle();
            Expect(!player.IsZoomReset && !player.IsPanReset && Ui(() => Bar.CanResetPan && Bar.CanResetZoom), "zoomed and moved: both reset buttons are on");
        }
        Expect(Ui(() => !Bar.ResetPanButton.IsEnabled && !Bar.ResetZoomButton.IsEnabled), "nothing zoomed: both reset buttons are greyed out");
        Both("Reset Pan", () => { Zoomed(); Tap(PanKey); }, null, what => Expect(player.IsPanReset && !player.IsZoomReset && Ui(() => !Bar.CanResetPan && Bar.CanResetZoom), what + ": centred, zoom kept"));
        Both("Reset Zoom", () => Tap(ZoomKey), null, what => Expect(player.IsPanReset && player.IsZoomReset && Ui(() => !Bar.CanResetPan && !Bar.CanResetZoom), what + ": whole picture"));
        Zoomed();
        Expect(Click(Bar.ResetPanButton) && player.IsPanReset && !player.IsZoomReset, "Reset Pan, button");
        Expect(Click(Bar.ResetZoomButton) && player.IsZoomReset, "Reset Zoom, button");

        FullscreenChecks();

        bool side = true;
        Both("Side Menu", () => Tap('B'), window.TopBar.SideMenuButton, what =>
        {
            side = !side;
            Expect(Ui(() => window.Side.IsVisible) == side && VideoRect() == VideoSlot(), $"{what}: shown {side}, the video fills the rest");
        });

        string? asked = null;
        Ui(() => window.ChooseVideo = folder => { asked = folder; return null; });
        Tap('O', ctrl: true);
        Expect(asked == Path.GetDirectoryName(clip) && Ui(() => window.OpenPath) == clip, "Open, key, cancelled: starts in the video's folder, nothing changes");

        Tap('S');
        CheckSaved("Save Frame, key", clip, middle, "");
        Expect(Click(Bar.SaveFrameButton), "Save Frame: button can be pressed");
        CheckSaved("Save Frame, button", clip, middle, "_2");

        Tap('L');
        Expect(Until(() => window.Shelf.IsLiked(clip) && Bar.IsLiked && window.Side.LikedRows.Count == 1), "Like, key: heart filled, on the shelf");
        Click(Bar.LikeButton);
        Expect(Until(() => !window.Shelf.IsLiked(clip) && !Bar.IsLiked && window.Shelf.Items.Count == 0), "Like, button: heart empty, off the shelf");

        foreach (bool byKey in new[] { true, false })
        {
            if (byKey) Tap(Comma, ctrl: true); else Click(window.TopBar.SettingsButton);
            Expect(Ui(() => window.OpenSettingsWindow is { IsVisible: true, Title: SettingsWindow.WindowTitle }), $"Settings, {(byKey ? "key" : "button")}: window open");
            IntPtr settings = Ui(() => new System.Windows.Interop.WindowInteropHelper(window.OpenSettingsWindow!).Handle);
            int at = player.ShownFrame;
            Tap(NextKey, to: settings);
            Expect(player.ShownFrame == at, "keys typed into the settings window do not step");
            Tap(Esc, to: settings);
            Expect(Ui(() => window.OpenSettingsWindow == null && Keyboard.FocusedElement == window.Home), "Esc closes it, focus on the video");
        }

        NewActions(clip, middle);

        // Last: another video, by key and by button. The view starts afresh.
        Zoomed();
        Tap('R');
        Ui(() => window.ChooseVideo = _ => other);
        Tap('O', ctrl: true);
        Opened(other);
        Expect(player.View == new View() && Ui(() => !Bar.CanResetPan && !Bar.CanResetZoom) && player.ShownFrame == 0 && !player.IsPlaying, "Open, key: the other video, paused on frame 0, view reset");
        Ui(() => window.ChooseVideo = _ => clip);
        Click(window.TopBar.OpenButton);
        Opened(clip);
        Expect(player.ShownFrame == 0, "Open, button: back to the first video");
    }

    /// The actions that came with 1.0.0 (SPEC V12), each by its key and, where it has one, by its button.
    void NewActions(string clip, int middle)
    {
        VideoIndex index = player.Index!;
        GoTo(middle);
        int ahead = index.FrameAt(index.TimeOf(middle) + 10 + 1e-6), back = index.FrameAt(index.TimeOf(ahead) - 10 + 1e-6);
        Tap(Right);
        Expect(Until(() => player.ShownFrame == ahead) && !player.IsPlaying, $"Skip Forward, key: 10 s on, frame {middle} -> {player.ShownFrame}, still paused");
        Tap(Left);
        Expect(Until(() => player.ShownFrame == back), $"Skip Back, key: 10 s back, frame {player.ShownFrame}");
        GoTo(middle);

        Until(() => player.SubtitlesListed);
        bool subtitles = player.DefaultSubtitles != null;
        Tap('C');
        Expect(Notice(subtitles ? "Subtitles on" : "This video has no subtitles"), $"Subtitles, key: {NoticeNow()}");
        if (subtitles) Tap('C');
        Tap('P'); Tap('O'); Tap('O');
        Same(player.SubtitleDelayMs, 0, "Subtitles Earlier and Later, keys: nothing while no subtitles are shown; delay");

        void Zoom()
        {
            Win32.Rect v = VideoRect();
            Wheel(4, v.Width / 3, v.Height / 3, false);
            VideoMouse(Win32.WmLeftDown, 200, 200); VideoMouse(Win32.WmMouseMove, 230, 220, 1); VideoMouse(Win32.WmLeftUp, 230, 220);
            Settle();
        }
        Zoom(); Tap('R');
        Tap('W');
        Expect(player.IsPanReset && player.IsZoomReset && player.View.Rotation == 90, "Reset Pan and Zoom, key: whole picture, rotation kept");
        Zoom();
        Tap(Backslash);
        Same(player.View, new View(), "Reset Whole View, key: rotation too");

        NoNotice();
        Expect(Click(Bar.RepeatButton) && window.Settings.Current.Repeat == RepeatMode.One && player.RepeatVideo && Ui(() => Bar.Repeat == RepeatMode.One && window.TopBar.Notices.Current == null),
            "Repeat, button: one video, the player goes round, no notice");
        Bind(PlayerAction.Repeat, RepeatKey);
        Tap(RepeatKey);
        Expect(window.Settings.Current.Repeat == RepeatMode.All && !player.RepeatVideo && Notice("Repeat whole list"), $"Repeat, key: whole list, with the notice {NoticeNow()}");
        Tap(RepeatKey);
        Expect(window.Settings.Current.Repeat == RepeatMode.Off && Notice("Repeat off"), "Repeat, key again: off");

        Bind(PlayerAction.LoopRange, LoopKey);
        Tap(LoopKey);
        Expect(player.LoopRange == (middle, player.FrameCount - 1) && Ui(() => Bar.Loop is { IsOn: true }) && Notice("Loop range on"), $"Loop Range, key: from the frame on screen to the end ({player.LoopRange})");
        GoTo(middle + 10);
        Tap(LeftBracket);
        Expect(player.LoopRange?.Start == middle + 10 && Notice("Loop start", player.Label(middle + 10)), $"Loop Range Start, key: {NoticeNow()}");
        GoTo(middle + 40);
        Tap(RightBracket);
        Expect(player.LoopRange == (middle + 10, middle + 40) && Notice("Loop end", player.Label(middle + 40)), $"Loop Range End, key: {NoticeNow()}");
        Expect(Click(Bar.LoopRangeButton) && player.LoopRange == null && Ui(() => window.Loop is { IsOn: false, IsSet: true } && !Bar.SaveClipButton.IsEnabled), "Loop Range, button: off, the range is kept");
        Click(Bar.LoopRangeButton);
        Same(player.LoopRange, (middle + 10, middle + 40), "Loop Range, button again: the same range");

        Expect(Until(() => Bar.CanSaveClips, 10), "this PC has a video encoder for clips");
        string name = $"{Path.GetFileNameWithoutExtension(clip)}_{player.Label(middle + 10)}-{player.Label(middle + 40)}";
        Tap('S', ctrl: true);
        CheckClip("Save Clip, key", name + ".mp4");
        Expect(Click(Bar.SaveClipButton), "Save Clip: button can be pressed");
        CheckClip("Save Clip, button", name + "_2.mp4");
        Click(Bar.LoopRangeButton);
        GoTo(middle);

        // Previous and Next walk through the folder list. (Not with the real clip: its folder is the user's own.)
        if (clip != AppTestRunner.Clip) return;
        Until(() => window.Side.FolderRows.Count > 1);
        string[] folder = Ui(() => window.Side.FolderRows.Select(r => r.Path).ToArray());
        int at = Array.IndexOf(folder, clip);
        string next = folder[at + 1 < folder.Length ? at + 1 : at - 1];
        int there = next == folder[Math.Min(at + 1, folder.Length - 1)] ? PageDown : PageUp;
        Tap(there);
        Opened(next);
        Expect(!player.IsPlaying, $"{(there == PageDown ? "Next" : "Previous")} Video, key: {Path.GetFileName(next)}, paused as before");
        Expect(Click(there == PageDown ? Bar.PreviousButton : Bar.NextButton), $"{(there == PageDown ? "Previous" : "Next")} Video: button can be pressed");
        Opened(clip);
        Expect(true, "and back to the first video with the other button");
        WaitForCache();
        GoTo(middle);
    }

    void CheckClip(string what, string name)
    {
        bool saved = Notice("Clip saved", name, 90);
        string file = Path.Combine(ClipsFolder, name);
        string? shown = null;
        Ui(() => window.ShowFile = path => shown = path);
        Click(Ui(() => window.TopBar.Notices.Button));
        Expect(saved && File.Exists(file) && new FileInfo(file).Length > 10000 && shown == file && Directory.GetFiles(ClipsFolder, "*.part").Length == 0 && Ui(() => !window.IsSavingClip && Bar.ClipProgress == null),
            $"{what}: {name} saved ({(File.Exists(file) ? new FileInfo(file).Length / 1024 : 0)} KB), notice shown, Show leads to it, no temporary file left ({NoticeNow()})");
    }

    void CheckSaved(string what, string clip, int frame, string copy)
    {
        string name = $"{Path.GetFileNameWithoutExtension(clip)}_{player.Label(frame)}{copy}.png";
        bool notice = Until(() => window.TopBar.Notices.Current is { Text: "Frame saved" } saved && saved.Detail == name, 15);
        string file = Path.Combine(SaveFolder, name);
        string? shown = null;
        Ui(() => window.ShowFile = path => shown = path);
        Click(Ui(() => window.TopBar.Notices.Button));
        Expect(notice && File.Exists(file) && new FileInfo(file).Length > 10000 && shown == file, $"{what}: {name} saved, notice shown, Show leads to it");
    }

    void FullscreenChecks()
    {
        Win32.Rect before = WindowRect(), monitor = Win32.MonitorOf(window.Hwnd).Monitor;
        View view = player.View;
        bool Clean() => WindowRect() == monitor && VideoRect() == monitor && Ui(() => !Bar.IsVisible && !window.Side.IsVisible && !window.TopBar.IsVisible);
        Tap(FullscreenKey);
        Expect(Clean(), "Fullscreen, key: only the video, over the whole monitor");
        Expect(Ui(() => window.FullscreenNotice is { IsVisible: true } n && n.View.TextElement.Text == "Press Esc to leave fullscreen, H for controls"), "the notice says how to leave");
        int at = player.ShownFrame;
        Tap(NextKey);
        Expect(Ui(() => window.FullscreenNotice is { IsVisible: false }) && player.ShownFrame == at + 1, "a step key takes the notice away and steps");
        Tap(PreviousKey);
        Tap('B');
        Expect(Clean(), "the side-menu key does nothing in fullscreen");
        Tap('H');
        int bar = (int)Math.Round(Metrics.ControlsBarHeight * Ui(() => VisualTreeHelper.GetDpi(window).DpiScaleX));
        Win32.Rect above = monitor with { Bottom = monitor.Bottom - bar };
        Expect(VideoRect() == above && Ui(() => Bar.IsVisible) && WindowRect() == monitor, "Show Controls, key: the bar below the video");
        Tap('H');
        Expect(Clean(), "Show Controls again: only the video");
        Tap('J');
        Expect(Ui(() => Bar.IsVisible && Bar.Readout.IsJumpBoxOpen), "jump key without controls: the bar comes for the jump box");
        Tap(Esc);
        Expect(Clean(), "and goes with it");
        Expect(Until(() => window.Video.HidePointer && window.Cursor == Cursors.None, 4), "the pointer hides after 2 s");
        Tap(Esc);
        Expect(!Ui(() => window.IsFullscreen) && WindowRect() == before && VideoRect() == VideoSlot() && Ui(() => window.Side.IsVisible && window.TopBar.IsVisible && window.Cursor == null), "Esc: the window is back exactly as it was");
        Click(Bar.FullscreenButton);
        Tap('H');
        Expect(Ui(() => window.IsFullscreen) && Click(Bar.FullscreenButton) && WindowRect() == before, "Fullscreen, button: in and out");
        Tap(FullscreenKey); Tap('H'); Tap(FullscreenKey);
        Ui(() => window.WindowState = WindowState.Maximized);
        Settle();
        Win32.Rect maximised = WindowRect(), video = VideoRect();
        Win32.Rect work = Win32.MonitorOf(window.Hwnd).Work;
        Expect(video.Right <= work.Right && video.Left > work.Left, "maximised: the video stays on the screen");
        Tap(FullscreenKey);
        Expect(Clean(), "fullscreen from a maximised window");
        Tap(FullscreenKey);
        Expect(WindowRect() == maximised && VideoRect() == video && Ui(() => window.WindowState == WindowState.Maximized), "back to maximised, exactly");
        Ui(() => window.WindowState = WindowState.Normal);
        Settle();
        Same(WindowRect(), before, "and then to the normal window");
        Same(player.View, view, "zoom and pan unchanged by all this");
        Expect(player.Misses == _misses, "no misses");
    }

    // ---- stepping ----

    List<DrawnStep> Recorded(Action action)
    {
        var drawn = new List<DrawnStep>();
        player.StepDrawn = drawn.Add;
        action();
        Thread.Sleep(60);
        player.StepDrawn = null;
        Settle();
        return drawn;
    }

    /// A step key held down from this frame: every frame in turn, at the rate that belongs to it.
    void HoldCheck(string what, int vk, bool ctrl, double from, double to, int direction, int start, Action? before = null)
    {
        GoTo(start);
        Thread.Sleep(300);
        before?.Invoke();
        List<DrawnStep> drawn = Recorded(() =>
        {
            if (ctrl) CtrlKey(true);
            KeyDown(vk);
            for (int i = 0; i < 30; i++) { Thread.Sleep(i == 0 ? 250 : 33); KeyDown(vk, repeat: true); } // like Windows' own repeats
            KeyUp(vk);
            if (ctrl) CtrlKey(false);
        });
        List<int> frames = [.. drawn.Select(d => d.Frame)];
        bool gapless = frames.Count > 5 && frames.Zip(frames.Skip(1), (a, b) => b - a).All(d => d == direction);
        // Without the first press and the pause before repeating starts.
        List<DrawnStep> steady = drawn.Where(d => System.Diagnostics.Stopwatch.GetElapsedTime(drawn[0].Time, d.Time).TotalSeconds > 0.2).ToList();
        double rate = steady.Count < 2 ? 0 : (steady.Count - (ctrl ? 3 : 1)) / System.Diagnostics.Stopwatch.GetElapsedTime(steady[0].Time, steady[^1].Time).TotalSeconds;
        Expect(gapless && rate > from && rate < to, $"{what}: {drawn.Count} frames, none skipped, {rate:F0} frames/s");
        Shows(frames.Count > 0 ? frames[^1] : start, "  then it stops");
    }

    void Steps()
    {
        Opened();
        WaitForCache();
        int middle = player.FrameCount / 2, before = player.Misses;
        GoTo(middle);
        Tap(NextKey); Shows(middle + 1, "tap D");
        Tap(PreviousKey); Shows(middle, "tap A");
        Tap(NextKey, ctrl: true); Shows(middle + 3, "tap Ctrl+D");
        Tap(PreviousKey, ctrl: true); Shows(middle, "tap Ctrl+A");

        void Hold(string what, int vk, bool ctrl, double from, double to, int direction) => HoldCheck(what, vk, ctrl, from, to, direction, middle);
        Hold("hold D", NextKey, false, 28, 33, 1);
        Hold("hold A", PreviousKey, false, 28, 33, -1);
        Hold("hold Ctrl+D", NextKey, true, 80, 100, 1);
        Hold("hold Ctrl+A", PreviousKey, true, 80, 100, -1);

        GoTo(middle);
        Thread.Sleep(300);
        var parts = new List<int>();
        List<DrawnStep> all = Recorded(() =>
        {
            KeyDown(NextKey);
            Thread.Sleep(1250); parts.Add(player.ShownFrame);
            CtrlKey(true);
            Thread.Sleep(1000); parts.Add(player.ShownFrame);
            CtrlKey(false);
            Thread.Sleep(1000); parts.Add(player.ShownFrame);
            KeyUp(NextKey);
            Settle();
        });
        int slow = parts[0] - middle, fast = parts[1] - parts[0], slowAgain = parts[2] - parts[1];
        Expect(slow is >= 26 and <= 36 && fast is >= 80 and <= 100 && slowAgain is >= 26 and <= 38, $"Ctrl down and up while D stays held: {slow}, {fast}, {slowAgain} frames in 1.25 s, 1 s, 1 s");
        Shows(player.CurrentFrame, "  then it stops");

        void Focused(string what, Func<UIElement?> element)
        {
            GoTo(middle);
            Expect(Ui(() => element() is { } e && e.Focus() && e.IsKeyboardFocusWithin), $"focus on {what}");
            Tap(NextKey); Shows(middle + 1, "  D still steps");
            Tap(PreviousKey); Shows(middle, "  A too");
        }
        Until(() => window.Side.FolderRows.Count > 0);
        Focused("the folder list", () => { window.Side.FolderList.FocusRow(window.Side.FolderRows[0]); return window.Side.FolderList; });
        Focused("a button", () => Bar.SaveFrameButton);
        Focused("the timeline", () => Bar.Timeline);
        Focused("the volume", () => Bar.Volume.Slider);
        Tap(Space);
        Expect(player.IsPlaying, "Space plays, even with the volume focused");
        Tap(Space);

        GoTo(middle);
        Tap('J');
        Tap(PreviousKey); Tap(NextKey); Tap(Space); Tap('S'); Tap('R');
        Expect(player.ShownFrame == middle && !player.IsPlaying && player.View.Rotation == 0 && !Directory.Exists(SaveFolder) && Ui(() => Bar.Readout.IsJumpBoxOpen),
            "jump box open: A, D, Space, S and R do not reach the player");
        Tap(Esc);

        KeyDown(NextKey);
        Thread.Sleep(600);
        Ui(() => { Input.SendMessageW(window.Hwnd, WmActivate, 1, 0); Input.SendMessageW(window.Hwnd, WmActivate, 0, 0); });
        Settle();
        int stopped = player.CurrentFrame;
        Thread.Sleep(300);
        Expect(player.CurrentFrame == stopped && stopped > middle + 5, $"losing the focus stops a held key (at {stopped})");
        KeyUp(NextKey);
        KeyDown(NextKey);
        Thread.Sleep(500);
        Tap(Comma, ctrl: true);
        stopped = player.CurrentFrame;
        Thread.Sleep(300);
        Expect(player.CurrentFrame == stopped, "opening the settings stops a held key");
        KeyUp(NextKey);
        Ui(() => window.OpenSettingsWindow!.Close());
        Settle();
        KeyDown(NextKey);
        KeyDown(PreviousKey);
        Thread.Sleep(600);
        KeyUp(PreviousKey);
        KeyUp(NextKey);
        Settle();
        stopped = player.CurrentFrame;
        Thread.Sleep(200);
        Expect(player.CurrentFrame == stopped, "both step keys pressed and released: nothing keeps running");
        Same(player.Misses - before, 0, "misses in all of this");
    }
    const int WmActivate = 6;

    // ---- jump box ----

    void JumpBox()
    {
        Opened();
        void Enter(string text) { Tap('J'); Ui(() => Bar.Readout.JumpBox.Text = text); Tap(AppTest.Enter); }
        foreach (string text in new[] { "m00s14f037", "s14f37", "S2 F5", "s29f59", "0", "m0s0f0" }.Where(t => t != "0"))
        {
            JumpResult wanted = PositionLabel.Parse(text, player.Index!.Timeline);
            Enter(text);
            Shows(wanted.Frame!.Value, $"\"{text}\"");
            Expect(Ui(() => !Bar.Readout.IsJumpBoxOpen && Keyboard.FocusedElement == window.Home), "  box closed, focus on the video");
        }
        GoTo(100);
        foreach (var (text, message) in new[]
        {
            ("hello", PositionLabel.UnreadableMessage), ("s75", PositionLabel.SecondsMessage), ("h0m75s1", PositionLabel.MinutesMessage),
            ("s14f60", "Second 14 has frames 000 to 059"), ("m2", "The video ends at m00s29f059"),
        })
        {
            Enter(text);
            Expect(Ui(() => Bar.Readout.IsJumpBoxOpen && Bar.Readout.Error == message) && player.ShownFrame == 100, $"\"{text}\" refused: \"{Ui(() => Bar.Readout.Error)}\", nothing moves");
            Tap(Esc);
        }
        // Typed key by key, as by hand.
        Tap('J');
        foreach (char c in "s10f7") Ui(() => TextCompositionManager.StartComposition(new TextComposition(InputManager.Current, Keyboard.FocusedElement, c.ToString())));
        Tap(AppTest.Enter);
        Shows(607, "typed over the selected text");
        Tap(Space);
        Tap('J');
        Expect(!player.IsPlaying, "opening the box pauses playback");
        Tap(Esc);
    }

    // ---- timeline ----

    void Timeline()
    {
        Opened();
        WaitForCache();
        TimelineBar line = Bar.Timeline;
        double width = Ui(() => line.ActualWidth);
        foreach (double share in new[] { 0.25, 0.8, 1, 0 })
        {
            int wanted = Ui(() => line.FrameAt(width * share));
            Ui(() => { line.PointerDown(width * share); line.PointerUp(); });
            Expect(Until(() => player.ShownFrame == wanted) && Ui(() => line.Value) == wanted, $"click at {share:P0}: frame {wanted}");
            Shows(wanted, "  picture and read-out");
        }
        Expect(ClockIsRight(), $"both clocks match the engine's frame {player.ShownFrame}: {Ui(() => $"{Bar.RunningTime.Text} and {Bar.TimeLeft.Text}")}");
        Tap(Space);
        bool right = true;
        var texts = new HashSet<string>();
        for (int i = 0; i < 100; i++)
        {
            right &= Ui(() => { texts.Add(Bar.RunningTime.Text); return Bar.Timeline.Value / 60 == int.Parse(Bar.RunningTime.Text[2..]); });
            Thread.Sleep(20);
        }
        Tap(Space);
        Expect(right && texts.Count >= 2, $"and they go along while playing ({string.Join(", ", texts)})");
        WaitForCache();
        Ui(() => line.PointerDown(width * 0.2));
        for (int i = 0; i <= 60; i++) { double at = width * (0.2 + i * 0.01); Ui(() => line.PointerMove(at)); Thread.Sleep(8); }
        int end = Ui(() => line.FrameAt(width * 0.8));
        Expect(Until(() => player.ShownFrame == end, 1), $"drag from 20 % to 80 %: the picture is at {end} before the button goes up");
        Ui(line.PointerUp);
        Shows(end, "released");
        Expect(!player.IsPlaying, "was paused: stays paused");

        GoTo(300);
        Tap(Space);
        Ui(() => { line.PointerDown(width * 0.5); line.PointerMove(width * 0.55); });
        Expect(!player.IsPlaying, "playing: pauses while dragging");
        Ui(line.PointerUp);
        int from = Ui(() => line.FrameAt(width * 0.55));
        Expect(player.IsPlaying && Until(() => player.ShownFrame > from, 2) && player.ShownFrame < from + 100, "and goes on from there afterwards");
        Tap(Space);

        GoTo(700);
        Ui(() => { line.PointerDown(width * 0.1); line.PointerMove(width * 0.15); });
        Tap(Esc);
        Shows(700, "Esc during a drag goes back");
        Expect(Ui(() => !line.IsDragging), "and ends the drag");

        Ui(() => { line.Focus(); });
        Tap(End); Shows(player.FrameCount - 1, "End, with the timeline focused");
        Tap(Home); Shows(0, "Home");
        int page = Math.Max((int)Math.Round(player.FrameCount * 0.05), 1);
        Tap(PageDown); Shows(page, "Page Down with the ring on the timeline: 5 % on (its own key there, DESIGN.md 13.1)");
        Tap(PageUp); Shows(0, "Page Up: back");
        Tap(Right); Expect(Until(() => player.ShownFrame == player.LastSkip.To && player.LastSkip.To > 0), "Right is not the timeline's key: it skips forward");
        Tap(Esc);
        Expect(Ui(() => Keyboard.FocusedElement == window.Home), "Esc takes the ring off the timeline: the focus is on the video");
    }

    // ---- mouse on the video ----

    void MouseOnVideo()
    {
        Opened();
        GoTo(100);
        Win32.Rect v = VideoRect();
        // The picture point under the pointer, as shares of the picture.
        (double X, double Y) Under(int x, int y) { Placement p = player.Placement; return ((x - p.X) / p.W, (y - p.Y) / p.H); }
        void Zoom(int notches, bool ctrl, double factor)
        {
            int x = v.Width * 2 / 5, y = v.Height / 2 + 40;
            var (before, width) = (Under(x, y), (double)player.Placement.W);
            Wheel(notches, x, y, ctrl);
            var after = Under(x, y);
            double grown = player.Placement.W / width;
            Expect(Math.Abs(grown - factor) < 0.004 && Math.Abs(after.X - before.X) < 0.002 && Math.Abs(after.Y - before.Y) < 0.002,
                $"{(ctrl ? "Ctrl+wheel" : "wheel")} {notches:+0;-0}: {grown:F3} times as large, the point under the pointer stays");
        }
        Zoom(3, false, Math.Pow(1.25, 3));
        Zoom(2, true, 1.03 * 1.03);
        Zoom(-1, true, 1 / 1.03);
        Zoom(-1, false, 1 / 1.25);

        Placement start = player.Placement;
        VideoMouse(Win32.WmLeftDown, 300, 300);
        for (int i = 1; i <= 10; i++) VideoMouse(Win32.WmMouseMove, 300 + i * 4, 300 - i * 3, 1);
        VideoMouse(Win32.WmLeftUp, 340, 270);
        Settle();
        Placement moved = player.Placement;
        Expect(Math.Abs(moved.X - start.X - 40) < 1.01 && Math.Abs(moved.Y - start.Y + 30) < 1.01, $"dragging 40 right and 30 up moves the picture by {moved.X - start.X:F0}, {moved.Y - start.Y:F0}");
        VideoMouse(Win32.WmMouseMove, 500, 500);
        Settle();
        Same(player.Placement, moved, "after the button is up the mouse moves nothing");

        View view = player.View;
        foreach (var (down, up, name) in new[] { (Win32.WmLeftDown, Win32.WmLeftUp, "a click"), (Win32.WmRightDown, Win32.WmRightUp, "a right-click"), (Win32.WmLeftDoubleClick, Win32.WmLeftUp, "a double-click") })
        {
            Ui(() => Bar.SaveFrameButton.Focus());
            VideoMouse(down, 400, 300); VideoMouse(up, 400, 300);
            Settle();
            Expect(player.View == view && !player.IsPlaying && player.ShownFrame == 100 && !Ui(() => window.IsFullscreen), $"{name} on the video changes nothing");
            Expect(Ui(() => Keyboard.FocusedElement == window.Home), "  the focus is on the video again");
        }
    }

    // ---- lists ----

    void Lists()
    {
        string folder = Path.Combine(Work, "formats");
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);
        foreach (string file in Directory.GetFiles(Path.Combine(AppTestRunner.Root, "testclips", "formats"))) File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
        string first = Path.Combine(folder, "h264_444.mkv");
        Ui(() => window.Open(first));
        Opened(first);
        SideMenu side = window.Side;
        string[] Names() => Ui(() => side.FolderRows.Select(r => r.Name).ToArray());
        Expect(Until(() => side.FolderRows.Count == 20), $"{Names().Length} videos listed (20 clips and a text file in the folder)");
        Same(string.Join(" ", Names().Take(6)), "av1.mp4 h264_444.mkv h264_23976.mp4 h264_bframes_aac.mp4 h264_flv.flv h264_nob_30fps.mkv", "natural order");
        Same(Ui(() => string.Join(",", side.FolderRows.Where(r => r.IsOpen).Select(r => r.Name))), "h264_444.mkv", "marked as open");
        Expect(Until(() => side.FolderRows.All(r => r.Duration != "")), "all durations: " + Ui(() => string.Join(" ", side.FolderRows.Select(r => r.Duration))));

        ClickOn(Ui(() => side.FolderList.RowOf(side.FolderRows[3])!));
        Opened(Path.Combine(folder, "h264_bframes_aac.mp4"));
        Same(Ui(() => string.Join(",", side.FolderRows.Where(r => r.IsOpen).Select(r => r.Name))), "h264_bframes_aac.mp4", "a click opens; marked now");

        string added = Path.Combine(folder, "aaa new.mp4"), renamed = Path.Combine(folder, "zzz renamed.mp4");
        File.Copy(AppTestRunner.Clip, added);
        Expect(Until(() => side.FolderRows.Count == 21 && side.FolderRows[0].Name == "aaa new.mp4" && side.FolderRows[0].Duration == "0:30"), "a file copied into the folder appears, with its duration");
        File.Move(added, renamed);
        Expect(Until(() => side.FolderRows.Count == 21 && side.FolderRows[^1].Name == "zzz renamed.mp4"), "renamed: moves to its new place");
        // The app may be reading the renamed file's duration at this instant; FFmpeg then holds it for a few ms.
        for (int attempt = 1; ; attempt++)
        {
            try { File.Delete(renamed); break; }
            catch (IOException) when (attempt < 40) { Thread.Sleep(50); }
        }
        Expect(Until(() => side.FolderRows.Count == 20), "deleted: goes away");

        string keep = Path.Combine(folder, "av1.mp4"), lose = Path.Combine(Work, "to lose.mp4");
        File.Copy(AppTestRunner.Clip, lose, true);
        foreach (string file in new[] { keep, lose }) { Ui(() => window.Open(file)); Opened(file); Tap('L'); }
        Expect(Until(() => side.LikedRows.Count == 2 && Bar.IsLiked), "two videos liked: both on the shelf");
        Ui(() => window.Open(keep));
        Opened(keep);
        File.Delete(lose);
        Ui(() => { Input.SendMessageW(window.Hwnd, WmActivate, 0, 0); Input.SendMessageW(window.Hwnd, WmActivate, 1, 0); }); // coming back to the window looks again
        Expect(Until(() => side.LikedRows.Count(r => r.IsMissing && r.SecondLine == "Missing" && r.Name == "to lose.mp4") == 1), "file deleted: its row says Missing");
        RowModel gone = Ui(() => side.LikedRows.First(r => r.IsMissing));
        Button remove = Ui(() => { side.UpdateLayout(); return Find<KitButton>(side.LikedList.RowOf(gone)!).First(b => (string)b.Tag == "remove"); });
        Click(remove);
        Expect(Until(() => window.Shelf.Items.Count == 1 && window.TopBar.Notices.Current?.Text == "Removed from Liked"), "Remove: gone, with the notice");
        Click(Ui(() => window.TopBar.Notices.Button));
        Expect(Until(() => window.Shelf.Items.Count == 2 && side.LikedRows.Count(r => r.IsMissing) == 1), "Undo: back again, still missing");
        string found = Path.Combine(Work, "found again.mp4");
        File.Copy(AppTestRunner.Clip, found, true);
        Ui(() => window.ChooseVideo = _ => found);
        Button locate = Ui(() => { side.UpdateLayout(); return Find<KitButton>(side.LikedList.RowOf(side.LikedRows.First(r => r.IsMissing))!).First(b => (string)b.Tag == "locate"); });
        Click(locate);
        Expect(Until(() => side.LikedRows.Any(r => r.Name == "found again.mp4" && !r.IsMissing)), "Locate: the row leads to the chosen file");

        // The open file disappears.
        string vanishing = Path.Combine(Work, "vanishing.mp4");
        File.Copy(AppTestRunner.Clip, vanishing, true);
        Ui(() => window.Open(vanishing));
        Opened(vanishing);
        WaitForCache();
        try { File.Delete(vanishing); } catch (IOException) { }
        bool stillThere = File.Exists(vanishing);
        Tap(NextKey);
        Expect(Until(() => player.ShownFrame == 1, 5), $"the open file was deleted (Windows {(stillThere ? "refused" : "allowed")} it): stepping goes on");
    }

    void ListsAgain()
    {
        Expect(Until(() => window.Side.LikedRows.Count == 2), "after a restart: " + Ui(() => string.Join(", ", window.Side.LikedRows.Select(r => r.Name))));
        RowModel row = Ui(() => window.Side.LikedRows.First(r => r.Name == "av1.mp4"));
        ClickOn(Ui(() => window.Side.LikedList.RowOf(row)!));
        Opened(row.Path);
        Expect(Until(() => Bar.IsLiked && row.IsOpen), "a click on it opens it: heart filled, marked as open");
    }

    // ---- settings ----

    void SettingsPart()
    {
        Opened();
        string folder = Path.Combine(data, "other folder");
        Ui(() => window.ChooseFolder = _ => folder);
        // The Saving section of the open settings window.
        SavingSection Saving() => Ui(() =>
        {
            window.OpenSettingsWindow!.Open(SettingsSection.Saving);
            return (SavingSection)window.OpenSettingsWindow.View(SettingsSection.Saving);
        });
        Tap(Comma, ctrl: true);
        SettingsWindow settings = Ui(() => window.OpenSettingsWindow!);
        Click(Saving().Pictures.ChangeButton);
        Ui(() => window.Settings.Update(s => s with { StandardDepth = StandardDepth.Bits16 }));
        Settle();
        Same(Ui(() => Saving().Pictures.ShownPath), folder, "folder shown");
        GoTo(20);
        Click(Bar.SaveFrameButton);
        Expect(Notice("Frame saved", "av_1080p60_h264_aac_m00s00f020.png", 15), "the next save");
        string file = Path.Combine(folder, "av_1080p60_h264_aac_m00s00f020.png");
        Expect(File.Exists(file) && File.ReadAllBytes(file)[24] == 16, "is in the chosen folder and has 16 bits per colour");

        Ui(() => settings.Open(SettingsSection.KeyboardShortcuts));
        Same(Ui(() => settings.Section), SettingsSection.KeyboardShortcuts, "section");
        KeysSection keys = Ui(() => (KeysSection)settings.View(SettingsSection.KeyboardShortcuts));
        Click(Ui(() => keys.Line(PlayerAction.NextFrame).Field));
        IntPtr hwnd = Ui(() => new System.Windows.Interop.WindowInteropHelper(settings).Handle);
        Tap('N', to: hwnd);
        Click(keys.SaveButton); // key changes are a draft until Save
        Same(Ui(() => window.Keys[PlayerAction.NextFrame]?.ToString()), "N", "Next frame is now on");
        Ui(settings.Close);
        Settle();
        StepsWithN();

        // A folder that cannot be written.
        Ui(() => window.ChooseFolder = _ => @"Q:\nowhere\at all");
        Tap(Comma, ctrl: true);
        Click(Saving().Pictures.ChangeButton);
        Ui(() => window.OpenSettingsWindow!.Close());
        Tap('S');
        Expect(Until(() => window.TopBar.Notices.Current is { IsError: true, ButtonText: "Settings…" }), $"save folder gone: \"{Ui(() => window.TopBar.Notices.Current?.Text)}\"");
        Click(Ui(() => window.TopBar.Notices.Button));
        Expect(Ui(() => window.OpenSettingsWindow is { Section: SettingsSection.Saving }), "its button opens the settings on Saving");
        Ui(() => { window.ChooseFolder = _ => folder; });
        Click(Saving().Pictures.ChangeButton);
    }

    void StepsWithN()
    {
        GoTo(200);
        Tap('N'); Shows(201, "N steps");
        Tap('N', ctrl: true); Shows(204, "Ctrl+N scrubs");
        Tap(NextKey); Shows(204, "D no longer does");
        Tap(PreviousKey); Shows(203, "A still steps back");
    }

    void SettingsAgain()
    {
        Opened();
        AppSettings s = window.Settings.Current;
        Expect(s.PicturesFolder == Path.Combine(data, "other folder") && s.StandardDepth == StandardDepth.Bits16, "after a restart: folder and colour depth kept");
        StepsWithN();
    }

    // ---- where the window stands ----

    // Two starts must agree on these.
    static readonly Win32.Rect s_place = new(150, 120, 1650, 1020);

    void Place()
    {
        Opened();
        Win32.Rect r = WindowRect(), work = Win32.MonitorOf(window.Hwnd).Work;
        double scale = Ui(() => VisualTreeHelper.GetDpi(window).DpiScaleX);
        Expect(r.Width == (int)(1280 * scale) && r.Height == (int)(800 * scale) && Math.Abs(r.Left + r.Right - work.Left - work.Right) < 3 && Math.Abs(r.Top + r.Bottom - work.Top - work.Bottom) < 3,
            $"first start: 1280 x 800 in the middle of the main monitor ({r.Width / scale} x {r.Height / scale})");

        void Resize(double w, double h) { Win32.SetWindowPos(window.Hwnd, 0, 0, 0, (int)Math.Ceiling(w * scale), (int)Math.Ceiling(h * scale), Win32.SwpNoMove | Win32.SwpNoZOrder | Win32.SwpNoActivate); Settle(); }
        void Narrow(double w, double wanted) // 0 = hidden
        {
            Resize(w, 600);
            double shown = Ui(() => window.Side.IsVisible ? window.Side.MenuWidth : 0);
            Expect((shown == 0) == (wanted == 0) && Math.Abs(shown - wanted) < 1 && VideoRect() == VideoSlot(), $"{w} wide: side menu {(wanted == 0 ? "hidden" : wanted)}");
        }
        Narrow(1000, 300); Narrow(900, 276); Narrow(865, 241); Narrow(864, 240); Narrow(863, 0);
        Expect(Ui(() => !window.TopBar.SideMenuButton.IsEnabled && window.Settings.Current.SideMenuShown), "its button is greyed out, the choice is remembered");
        Narrow(903, 0); Narrow(904, 280); Narrow(1100, 300);
        Expect(Ui(() => window.TopBar.SideMenuButton.IsEnabled), "its button works again");
        Resize(300, 200);
        r = WindowRect();
        Expect(r.Width == (int)(640 * scale) && r.Height == (int)(480 * scale), $"not smaller than 640 x 480 ({r.Width / scale} x {r.Height / scale})");

        Win32.SetWindowPos(window.Hwnd, 0, s_place.Left, s_place.Top, s_place.Width, s_place.Height, Win32.SwpNoZOrder | Win32.SwpNoActivate);
        Settle();
        Ui(() =>
        {
            Thumb(window.Side.WidthGrip, 52, 0);
            Thumb(window.Side.Splitter, 0, 100);
        });
        Settle();
        Expect(window.Settings.Current.SideMenuWidth == 352 && VideoRect() == VideoSlot(), "side menu dragged to 352, the video follows");
        Tap('M');
        Ui(() => Bar.Volume.Volume = 0.35);
        Tap(Up); Tap('M');
        Tap(FullscreenKey); Tap('H'); Tap(Esc);
        Tap('B');
        Line($"  split {window.Settings.Current.SplitRatio:F3}, volume {window.Settings.Current.Volume:F2}, muted {window.Settings.Current.Muted}");
        Tap(FullscreenKey); // closed in fullscreen: the normal window counts
    }

    static void Thumb(System.Windows.Controls.Primitives.Thumb thumb, double dx, double dy)
    {
        thumb.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(dx, dy));
        thumb.RaiseEvent(new System.Windows.Controls.Primitives.DragCompletedEventArgs(dx, dy, false));
    }

    void PlaceAgain()
    {
        Settle();
        Same(WindowRect(), s_place, "after a restart: position and size");
        AppSettings s = window.Settings.Current;
        Expect(Ui(() => !window.Side.IsVisible && window.Side.MenuWidth == 352 && Math.Abs(window.Side.SplitRatio - s.SplitRatio) < 1e-9) && s.SplitRatio > 0.55, "side menu hidden, 352 wide, split kept");
        Expect(Math.Abs(Ui(() => Bar.Volume.Volume) - 0.40) < 1e-9 && Math.Abs(player.Volume - 0.40) < 1e-9 && player.Muted && Ui(() => Bar.Volume.IsMuted), "volume 40 %, muted");
        Expect(s.FullscreenControls, "fullscreen with controls");
        Tap(FullscreenKey);
        Expect(Ui(() => Bar.IsVisible), "  and it starts that way");
        Tap(FullscreenKey);
        Tap('B');
        Ui(() => window.WindowState = WindowState.Maximized);
        Settle();
    }

    void PlaceMaximised()
    {
        Settle();
        Expect(Ui(() => window.WindowState == WindowState.Maximized && window.Side.IsVisible), "closed maximised: starts maximised");
        Ui(() => window.WindowState = WindowState.Normal);
        Settle();
        Same(WindowRect(), s_place, "  and restores to the place before");
        Win32.SetWindowPos(window.Hwnd, 0, 30000, 20000, 1500, 900, Win32.SwpNoZOrder | Win32.SwpNoActivate); // as if on a monitor that is gone
        Settle();
    }

    void PlaceOffscreen()
    {
        Settle();
        Win32.Rect r = WindowRect(), work = Win32.Info(Win32.PrimaryMonitor()).Work;
        Expect(r.Left >= work.Left && r.Top >= work.Top && r.Right <= work.Right && r.Bottom <= work.Bottom && Ui(() => window.Width) == 1280, $"saved place on no monitor: default place ({r})");
    }

    /// Other screen scalings, by the message Windows sends when a window comes to such a monitor.
    void Scaling()
    {
        Opened();
        foreach (int dpi in new[] { 96, 144, 192, 120 })
        {
            IntPtr place = System.Runtime.InteropServices.Marshal.AllocHGlobal(16);
            System.Runtime.InteropServices.Marshal.StructureToPtr(new Win32.Rect(100, 50, 100 + 1280 * dpi / 96, 50 + 640 * dpi / 96), place, false);
            Ui(() => Input.SendMessageW(window.Hwnd, 0x2E0 /* WM_DPICHANGED */, (dpi << 16) | dpi, place));
            Settle();
            double scale = Ui(() => VisualTreeHelper.GetDpi(window).DpiScaleX);
            Win32.Rect v = VideoRect(), w = WindowRect();
            Expect(Math.Abs(scale - dpi / 96.0) < 0.001 && v == VideoSlot() && v.Right == w.Right && Math.Abs(v.Top - w.Top - Metrics.TopBarHeight * scale) <= 1 && Math.Abs(w.Bottom - v.Bottom - Metrics.ControlsBarHeight * scale) <= 1,
                $"{dpi * 100 / 96} %: the video fills its place to the pixel ({v})");
            Shot($"12-scaling-{dpi * 100 / 96}");
        }
    }

    // ---- opening many, closing ----

    void Many()
    {
        Opened();
        var process = System.Diagnostics.Process.GetCurrentProcess();
        var files = Directory.GetFiles(Path.Combine(AppTestRunner.Root, "testclips", "formats")).Where(VideoFiles.IsVideo).ToList();
        var used = new List<(double Process, double Gpu)>();
        for (int round = 0; round < 9; round++)
        {
            foreach (string file in files) { Ui(() => window.Open(file)); Opened(file); Tap(NextKey); }
            Ui(() => window.Open(AppTestRunner.Clip));
            Opened(AppTestRunner.Clip);
            WaitForCache();
            Thread.Sleep(3000);
            Ui(() => { GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect(); });
            process.Refresh();
            used.Add((process.PrivateMemorySize64 / 1048576.0, player.GpuMemoryUsed / 1048576.0));
            Line($"  after {files.Count} files, round {round + 1}: {used[^1].Process:F0} MB, graphics card {used[^1].Gpu:F0} MB");
        }
        Expect(files.Count == 20 && used[^1].Process - used[5].Process < 40 && used[^1].Gpu - used[5].Gpu < 40,
            $"no growth from round 6 to 9: {used[^1].Process - used[5].Process:+0;-0;0} MB, graphics card {used[^1].Gpu - used[5].Gpu:+0;-0;0} MB");
    }

    void CloseWhileSaving()
    {
        Opened();
        for (int i = 0; i < 5; i++) { Tap(NextKey); Tap('S'); }
        // Closes now; the runner's own check is the exit code. The files are looked at after the engine has finished.
        window.Dispatcher.Invoke(() => window.Closed += (_, _) =>
        {
            string[] files = Directory.GetFiles(SaveFolder);
            Expect(files.Length == 5 && files.All(f => IsWholePng(f)), $"closed while saving: {files.Length} frames, all complete");
        });
    }

    static bool IsWholePng(string file)
    {
        byte[] bytes = File.ReadAllBytes(file);
        return bytes.Length > 1000 && bytes.AsSpan(^8..^4).SequenceEqual("IEND"u8);
    }
}
