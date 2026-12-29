using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using FramePlayer.Core;
using FramePlayer.Engine;
using FramePlayer.Ui;

namespace FramePlayer.Testing;

/// The checks for what came with 1.0.0: the list being played, loop range and clips, the "…" menu and subtitles,
/// the settings applied live, and closing with work under way.
sealed partial class AppTest
{
    static string TestClips(params string[] parts) => Path.Combine([AppTestRunner.Root, "testclips", .. parts]);

    static string FreshFolder(string name)
    {
        string folder = Path.Combine(Work, name);
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);
        return folder;
    }

    void OpenVideo(string path)
    {
        Ui(() => window.Open(path));
        Opened(path);
    }

    /// The window that has Windows' keyboard focus: the main window, or the "…" menu while its name field is typed in.
    IntPtr FocusHwnd() => Ui(() => Keyboard.FocusedElement is Visual v && PresentationSource.FromVisual(v) is HwndSource source ? source.Handle : window.Hwnd);

    /// A click on a row of a list, once the list has made it.
    void ClickRow(Func<UIElement?> row)
    {
        UIElement? element = null;
        bool There()
        {
            try { element = row(); } catch (InvalidOperationException) { } // not in the list yet
            return element != null;
        }
        if (!Until(There, 5)) throw new TimeoutException("the row is not in its list");
        ClickOn(element!);
    }

    void NoNotice() { Ui(() => window.TopBar.Notices.Dismiss()); Settle(); }

    // ---- the list being played: previous and next, repeat, the end of a video (SPEC V4) ----

    void Playing()
    {
        string folder = FreshFolder("playing");
        string a = Path.Combine(folder, "a.mp4"), b = Path.Combine(folder, "b.mp4"), c = Path.Combine(folder, "c.mp4");
        File.Copy(TestClips("clip", "h264_short.mp4"), a);
        File.Copy(TestClips("clip", "h264_60.mp4"), b);
        File.Copy(TestClips("clip", "hevc_8bit.mp4"), c);
        SideMenu side = window.Side;
        string Open() => Path.GetFileName(Ui(() => window.OpenPath) ?? "nothing");

        OpenVideo(b);
        Expect(Until(() => side.FolderRows.Count == 3 && Bar.CanGoPrevious && Bar.CanGoNext) && Ui(() => side.Playing == PlaySource.Folder), "a video opened by itself is played from its folder; it has a neighbour on both sides");
        Tap(PageDown);
        Opened(c);
        Expect(!player.IsPlaying && Until(() => !Bar.CanGoNext && !Bar.NextButton.IsEnabled && Bar.CanGoPrevious), "Next, key: c.mp4, paused as before; last of the list, so Next is greyed out");
        Tap(PageDown);
        Thread.Sleep(300);
        Same(Open(), "c.mp4", "Next at the end of the list does nothing; open");
        Expect(Click(Bar.PreviousButton), "Previous: button can be pressed");
        Opened(b);
        Tap(Space);
        Until(() => player.IsPlaying);
        Tap(PageUp);
        Opened(a);
        Expect(Until(() => player.IsPlaying && player.ShownFrame > 2, 5) && Ui(() => !Bar.CanGoPrevious && !Bar.PreviousButton.IsEnabled), "Previous while playing: a.mp4 plays on; first of the list, so Previous is greyed out");
        Tap(Space);

        // The end of a video.
        int last = player.FrameCount - 1;
        void PlayToEnd()
        {
            last = player.FrameCount - 1;
            GoTo(Math.Max(last - 20, 0));
            Tap(Space);
        }
        PlayToEnd();
        Expect(Until(() => !player.IsPlaying && player.ShownFrame == last, 8), $"Repeat off: playing stops on the last frame ({player.ShownFrame} of {last})");
        Thread.Sleep(400);
        Expect(Open() == "a.mp4" && !player.IsPlaying && Ui(() => !Bar.IsPlaying), "  and stays there");

        Click(Bar.RepeatButton);
        Expect(window.Settings.Current.Repeat == RepeatMode.One && player.RepeatVideo, "Repeat, button: one video");
        PlayToEnd();
        Expect(Until(() => player.IsPlaying && player.ShownFrame < last - 20, 8), $"Repeat one: after the last frame it goes on from the first (frame {player.ShownFrame})");
        Thread.Sleep(300);
        Expect(player.IsPlaying && Open() == "a.mp4", "  still playing the same video");
        Tap(Space);

        Bind(PlayerAction.Repeat, RepeatKey);
        Tap(RepeatKey);
        Expect(window.Settings.Current.Repeat == RepeatMode.All && !player.RepeatVideo && Notice("Repeat whole list") && Ui(() => Bar.CanGoPrevious), "Repeat, key: whole list, with its notice; Previous works on the first video now");
        PlayToEnd();
        Expect(Until(() => window.OpenPath == b && player.IsPlaying && player.ShownFrame >= 0, 10), $"Repeat whole list: after a.mp4 the next one plays ({Open()})");
        Opened(b);
        Tap(Space);
        Tap(PageUp); Opened(a);
        Tap(PageUp); Opened(c);
        Expect(true, "Previous on the first video goes round to the last");
        PlayToEnd();
        Expect(Until(() => window.OpenPath == a && player.IsPlaying, 10), $"after the last video of the list the first one plays ({Open()})");
        Opened(a);
        Tap(Space);
        Tap(RepeatKey);
        Expect(window.Settings.Current.Repeat == RepeatMode.Off && Notice("Repeat off") && Until(() => !Bar.CanGoPrevious), "Repeat, key: off again");

        // Played from Liked.
        OpenVideo(b);
        Ui(() => { window.Shelf.Like(a); window.Shelf.Like(c); }); // c is on top
        Until(() => side.LikedRows.Count == 2);
        ClickRow(() => side.LikedList.RowOf(side.LikedRows.First(r => r.Path == a)));
        Opened(a);
        Expect(Until(() => side.Playing == PlaySource.Liked && Bar.CanGoPrevious && !Bar.CanGoNext), "a click in Liked: played from Liked (c, a), where a.mp4 is the last");
        Tap(PageUp);
        Opened(c);
        Expect(Ui(() => side.Playing == PlaySource.Liked && !Bar.CanGoPrevious && Bar.CanGoNext), "Previous walks through Liked: c.mp4 (b.mp4 is not liked)");

        GoTo(30);
        ClickRow(() => side.FolderList.RowOf(side.FolderRows.First(r => r.Path == c)));
        Expect(Until(() => side.Playing == PlaySource.Folder && Bar.CanGoPrevious && !Bar.CanGoNext) && player.ShownFrame == 30 && Ui(() => window.OpenPath) == c,
            "a click on the open video in the folder list: played from the folder from now on, the video stays as it is");

        // Played from a playlist.
        string id = Ui(() => window.Playlists.CreateAndAdd("Mix", b)!.Id);
        Ui(() => window.Playlists.Add(id, a));
        Expect(Click(Ui(() => side.TabStrip.TabButtons[1])) && window.Settings.Current.SideMenuTab == SideMenuTab.Playlists && Until(() => side.TreeRows.Count == 1), "the Playlists tab: chosen, remembered, one playlist");
        ClickRow(() => side.PlaylistsList.RowOf(side.TreeRows[0]));
        Expect(Until(() => side.TreeRows.Count == 3) && window.Settings.Current.OpenPlaylists.SequenceEqual([id]), "a click opens the playlist; that it is open is remembered");
        ClickRow(() => side.PlaylistsList.RowOf(side.TreeRows.First(r => r.Kind == RowKind.Video && r.Path == a)));
        Opened(a);
        Expect(Until(() => side.Playing == PlaySource.Playlist(id) && Bar.CanGoPrevious && !Bar.CanGoNext), "a click on its video: played from the playlist (b, a)");
        Tap(PageUp);
        Opened(b);
        Ui(() => window.Playlists.Add(id, c));
        Expect(Until(() => !Bar.CanGoPrevious && Bar.CanGoNext && side.TreeRows.Count == 4), "Previous: b.mp4; a video added to the playlist is within reach at once");
        Ui(() => DropOnWindow(c));
        Opened(c);
        Expect(Ui(() => side.Playing == PlaySource.Folder), "a dropped file is played from its folder again");

        // Tags.
        Ui(() => window.Tags.Set(a, 0, true));
        Expect(Until(() => side.FolderRows.First(r => r.Path == a).Tags.Count == 1), "a tag given to a video shows as a flag in the folder list");
        Set(s => s with { Tags = s.Tags.WithName(0, "Best") });
        Expect(Ui(() => side.Tags[0]!.Name == "Best" && window.MoreMenu.Tags[0]!.Name == "Best"), "a tag renamed in the settings reaches the side menu and the … menu at once");
        Set(s => s with { Repeat = RepeatMode.All });
    }

    void PlayingAgain()
    {
        Settle();
        Expect(Ui(() => window.Side.Tab == SideMenuTab.Playlists && Bar.Repeat == RepeatMode.All) && !player.RepeatVideo, "after a restart: the Playlists tab, Repeat whole list");
        Expect(Until(() => window.Side.TreeRows.Count == 4), $"the playlist is open as it was left, with its three videos ({Ui(() => window.Side.TreeRows.Count)} rows)");
        Expect(window.Keys[PlayerAction.Repeat] == new KeyCombo(RepeatKey) && Ui(() => window.Side.Tags[0]!.Name == "Best"), "the key given to Repeat and the tag's name are kept");
        string first = Ui(() => window.Side.TreeRows.FirstOrDefault(r => r.Kind == RowKind.Video)?.Path ?? "");
        ClickRow(() => window.Side.PlaylistsList.RowOf(window.Side.TreeRows.First(r => r.Kind == RowKind.Video)));
        Opened(first);
        Expect(Until(() => Bar.CanGoPrevious && Bar.CanGoNext), "a video opened from it: with Repeat whole list both neighbours are within reach");
    }

    // ---- loop range and clips (SPEC V5) ----

    void LoopAndClip()
    {
        Opened();
        WaitForCache();
        TimelineBar line = Bar.Timeline;
        int last = player.FrameCount - 1;
        const string video = "av_1080p60_h264_aac";
        Expect(Until(() => Bar.CanSaveClips, 10), "this PC has a video encoder for clips");
        Expect(Ui(() => !Bar.SaveClipButton.IsEnabled && Bar.LoopRangeButton.IsEnabled), "no range: Save clip is greyed out");
        Tap('S', ctrl: true);
        Expect(Notice("Set a loop range first") && !Directory.Exists(ClipsFolder), "the Save clip key without a range: its notice, nothing saved");
        NoNotice();

        GoTo(600);
        Click(Bar.LoopRangeButton);
        Expect(player.LoopRange == (600, last) && Ui(() => window.Loop is { IsOn: true, Start: 600 } && Bar.Loop == window.Loop && line.Loop == window.Loop && Bar.SaveClipButton.IsEnabled && window.TopBar.Notices.Current == null),
            $"Loop range, button: from the frame on screen to the last one ({player.LoopRange}), drawn on the timeline, Save clip usable, no notice");
        GoTo(700); Tap(LeftBracket);
        GoTo(760); Tap(RightBracket);
        Same(player.LoopRange, (700, 760), "[ and ] on frames 700 and 760: the range");

        GoTo(740);
        Tap(Space);
        int highest = 0;
        bool wrapped = false;
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < 2.5)
        {
            int frame = player.ShownFrame;
            highest = Math.Max(highest, frame);
            wrapped |= frame is >= 700 and < 740;
            Thread.Sleep(3);
        }
        Expect(player.IsPlaying && wrapped && highest <= 760, $"playing reaches the end of the range and goes on from its start (highest frame {highest})");
        Tap(Space);
        GoTo(760);
        Tap(NextKey); Shows(761, "a step goes past the end of the range");
        GoTo(765);
        Tap(Space);
        bool on = Until(() => player.ShownFrame > 800, 3);
        Expect(on, $"playing started behind the range runs on (frame {player.ShownFrame}, playing {player.IsPlaying})");
        Tap(Space);

        GoTo(last);
        Tap(Space);
        Until(() => player.ShownFrame != last, 3);
        int from = player.ShownFrame;
        Expect(player.IsPlaying && from is >= 700 and <= 760, $"Play on the last frame of the video starts at the start of the range (frame {from}, playing {player.IsPlaying})");
        Tap(Space);

        // The handles.
        (double From, double To) zone = Ui(() => line.ZoneOf(LoopHandle.Start));
        double press = (zone.From + zone.To) / 2, moved = press + Ui(() => line.PositionOf(650) - line.PositionOf(700));
        Ui(() => { line.PointerDown(press); line.PointerMove(moved); });
        int start = Ui(() => line.Loop!.Start);
        Expect(Ui(() => line.DraggedHandle == LoopHandle.Start) && Math.Abs(start - 650) <= 2 && Until(() => player.ShownFrame == start && player.LoopRange == (start, 760) && window.Loop.Start == start, 3),
            $"dragging the start handle: the range and the picture follow (start {start}, picture {player.ShownFrame})");
        Ui(line.PointerUp);
        zone = Ui(() => line.ZoneOf(LoopHandle.End));
        press = (zone.From + zone.To) / 2;
        Ui(() => { line.PointerDown(press); line.PointerMove(press + 80); });
        Expect(Until(() => player.LoopRange?.End > 800, 3), $"dragging the end handle ({player.LoopRange})");
        Tap(Esc);
        Expect(Until(() => player.LoopRange == (start, 760) && !line.IsDragging && window.Loop.End == 760, 3), $"Esc during the drag puts the handle back ({player.LoopRange})");

        // Saving.
        GoTo(700); Tap(LeftBracket);
        GoTo(760); Tap(RightBracket);
        NoNotice();
        Expect(Click(Bar.SaveClipButton), "Save clip: button can be pressed");
        CheckClip("Save clip, button", $"{video}_{player.Label(700)}-{player.Label(760)}.mp4");

        GoTo(0); Tap(LeftBracket);
        GoTo(last); Tap(RightBracket);
        GoTo(900);
        NoNotice();
        Tap('S', ctrl: true);
        Expect(Until(() => window.IsSavingClip && Bar.ClipProgress > 0.02 && window.TopBar.Notices.Current is { Text: "Saving clip", ButtonText: "Cancel" }, 30),
            $"a long clip: the share done on the button ({Ui(() => Bar.ClipProgress):P0}) and in the notice {NoticeNow()}");
        Tap(NextKey); Shows(901, "  a step meanwhile");
        Tap('S', ctrl: true);
        Expect(Ui(() => window.IsSavingClip) && Click(Bar.SaveClipButton), "  the key does nothing while a clip is being saved; the button cancels");
        Expect(Notice("Clip not saved", null, 30) && Until(() => !window.IsSavingClip && Bar.ClipProgress == null) && Directory.GetFiles(ClipsFolder).Length == 1,
            $"cancelled: its notice, and nothing of it is left ({string.Join(", ", Directory.GetFiles(ClipsFolder).Select(Path.GetFileName))})");

        GoTo(100); Tap(LeftBracket);
        GoTo(400); Tap(RightBracket);
        string kept = $"{video}_{player.Label(100)}-{player.Label(400)}.mp4";
        NoNotice();
        Tap('S', ctrl: true);
        GoTo(200); Tap(LeftBracket);
        CheckClip("the range moved while the clip was being saved: the clip keeps the range it started with", kept);
        Same(player.LoopRange, (200, 400), "  and the range is where it was moved to");

        Set(s => s with { ClipsFolder = @"Q:\nowhere\at all" });
        Tap('S', ctrl: true);
        Expect(Until(() => window.TopBar.Notices.Current is { IsError: true, ButtonText: "Settings…" } n && n.Text.StartsWith("The clip could not be saved. "), 10), $"clips folder gone: {NoticeNow()}");
        Click(Ui(() => window.TopBar.Notices.Button));
        Expect(Ui(() => window.OpenSettingsWindow is { Section: SettingsSection.Saving }), "  its button opens the settings on Saving");
        Ui(() => window.OpenSettingsWindow!.Close());
        Set(s => s with { ClipsFolder = ClipsFolder });
        NoNotice();

        // Clip options off, and another video.
        Set(s => s with { Bar = s.Bar with { ClipOptions = false } });
        Expect(player.LoopRange == null && Ui(() => !window.Loop.IsSet && !Bar.LoopRangeButton.IsVisible && !Bar.SaveClipButton.IsVisible), "Clip options off: both buttons leave the bar and the range is dropped");
        Tap(LeftBracket); Tap(RightBracket); Tap('S', ctrl: true);
        Expect(player.LoopRange == null && Ui(() => window.TopBar.Notices.Current == null), "  their keys do nothing");
        Set(s => s with { Bar = s.Bar with { ClipOptions = true } });
        Tap(LeftBracket);
        Expect(Ui(() => Bar.LoopRangeButton.IsVisible) && player.LoopRange == (200, last), $"on again: the buttons are back and the keys work ({player.LoopRange})");
        OpenVideo(TestClips("av", "av_720p30_noaudio.mp4"));
        Expect(Until(() => player.LoopRange == null && !window.Loop.IsSet && Bar.Loop is not { IsSet: true }), "another video: the range is forgotten");
    }

    void CloseWhileSavingClip()
    {
        Opened();
        Expect(Until(() => Bar.CanSaveClips, 10), "this PC has a video encoder for clips");
        Ui(() => window.Run(PlayerAction.LoopRange)); // from the first frame to the last
        Tap('S', ctrl: true);
        Expect(Until(() => window.IsSavingClip && Bar.ClipProgress > 0.01, 30) && Directory.GetFiles(ClipsFolder, "*.part").Length == 1, $"a clip of the whole video is being saved ({Ui(() => Bar.ClipProgress):P0} done)");
        // Closes now. The folder is looked at when the window has closed.
        window.Dispatcher.Invoke(() => window.Closed += (_, _) =>
        {
            string[] files = Directory.GetFiles(ClipsFolder);
            Expect(files.Length == 0, $"closed while a clip was being saved: nothing of it is left ({files.Length} files)");
        });
    }

    void CloseWhileTesting()
    {
        Opened();
        Tap(Comma, ctrl: true);
        SettingsWindow settings = Ui(() => window.OpenSettingsWindow!);
        Ui(() => settings.Open(SettingsSection.Performance));
        PerformanceSection perf = Ui(() => (PerformanceSection)settings.View(SettingsSection.Performance));
        Click(perf.RunButton);
        Expect(Until(() => perf.RunningLabel.StartsWith("Testing a "), 30) && player.BufferTestRunning, $"the buffer test is running: \"{Ui(() => perf.RunningLabel)}\"");
        // Closes now.
        Ui(() => window.Closed += (_, _) => Expect(!player.BufferTestRunning, "closed during the buffer test: the test had ended before the player went"));
    }

    // ---- the "…" menu and subtitles (SPEC V6, V7) ----

    void MoreAndSubtitles()
    {
        string folder = FreshFolder("subs");
        string talk = Path.Combine(folder, "talk.mp4"), plain = Path.Combine(folder, "plain.mp4");
        File.Copy(TestClips("subs", "sub60.mp4"), talk);
        File.Copy(TestClips("subs", "sub60.en.vtt"), Path.Combine(folder, "talk.en.vtt"));
        File.Copy(TestClips("subs", "sub60.sl.srt"), Path.Combine(folder, "talk.sl.srt"));
        File.Copy(AppTestRunner.Clip, plain);
        MoreMenu menu = window.MoreMenu;
        MorePopup more = window.More;
        ISubtitleSource subs = menu.Subtitles!;
        Expect(Ui(() => !Bar.MoreButton.IsEnabled), "no video: the … button is greyed out");

        OpenVideo(talk);
        Expect(Until(() => player.SubtitlesListed && subs.Tracks.Count == 3), "a track inside the video and two subtitle files next to it");
        Same(Ui(() => string.Join(" | ", subs.Tracks.Select(t => t.Name))), "English | English · VTT file | Slovenian · SRT file", "their names");
        Expect(Ui(() => !subs.IsOn) && player.SelectedSubtitles == null, "not shown until they are switched on");
        Tap('C');
        Expect(Ui(() => subs.IsOn) && player.SubtitlesOn && player.SelectedSubtitles == player.DefaultSubtitles && Notice("Subtitles on"), $"C: on, with the notice {NoticeNow()}");
        Tap('P'); Tap('P'); Tap('P');
        Expect(player.SubtitleDelayMs == 150 && Notice("Subtitle delay", "+150 ms"), $"P three times: {NoticeNow()}");
        for (int i = 0; i < 4; i++) Tap('O');
        Expect(player.SubtitleDelayMs == -50 && Notice("Subtitle delay", "\u221250 ms"), $"O four times: {NoticeNow()}");
        Tap('C');
        Expect(Ui(() => !subs.IsOn) && Notice("Subtitles off"), "C again: off");
        Tap('P');
        Same(player.SubtitleDelayMs, -50, "P while they are off changes nothing; delay");
        NoNotice();

        // The menu and its keys.
        bool Open() => Ui(() => more.IsOpen);
        Expect(Click(Bar.MoreButton) && Open() && Ui(() => Bar.IsMoreOpen && !more.OpenedByKeyboard && Keyboard.FocusedElement == window.Home), "the … button opens the menu; the keyboard focus stays on the video");
        Tap(Down);
        Same(Ui(() => menu.RingKey), "show", "Down: the ring is on the first row");
        Tap(Enter);
        Expect(Ui(() => subs.IsOn && menu.ShowSwitch.IsOn && !window.IsFullscreen) && Open(), "Enter flips Show subtitles (and is not Fullscreen); the menu stays open");
        Tap('C');
        Expect(Ui(() => !subs.IsOn && !menu.ShowSwitch.IsOn) && Open(), "the Subtitles key works while the menu is open, and the switch follows");
        Tap('C');
        Tap(Space);
        Expect(player.IsPlaying && Open(), "Space plays; the menu stays open");
        Tap(Space);
        Tap(Down); Tap(Down);
        Same(Ui(() => menu.RingKey), "delay", "Down twice: the ring is on Delay");
        (int, int) skip = player.LastSkip;
        Tap(Right);
        Expect(player.SubtitleDelayMs == 0 && player.LastSkip == skip, $"Right on Delay: 50 ms later ({player.SubtitleDelayMs} ms), no skip");
        Tap(Up); Tap(Enter);
        Expect(Ui(() => menu.TracksOpen), "Enter on Track opens the list of tracks");
        Tap(Down); Tap(Down); Tap(Enter);
        Expect(Ui(() => subs.SelectedTrack == 1 && !menu.TracksOpen && subs.IsOn) && player.SelectedSubtitles == player.SubtitleTracks[1], $"the second track chosen with the keys ({Ui(() => menu.TrackText)})");
        int at = player.ShownFrame;
        Tap(NextKey);
        Expect(!Open() && Until(() => player.ShownFrame == at + 1, 2) && Ui(() => !Bar.IsMoreOpen && Keyboard.FocusedElement == window.Home),
            $"a step key closes the menu and steps (open {Open()}, frame {at} -> {player.ShownFrame}, focus {Ui(() => Keyboard.FocusedElement)})");
        Tap(PreviousKey);

        // Step keys that are also keys of the menu.
        bool BindKeys(Action<KeyDraft> change) => Ui(() => { KeyDraft draft = window.Keys.StartDraft(); change(draft); return window.Keys.Save(draft); });
        Expect(BindKeys(d => { d.Set(PlayerAction.NextFrame, new KeyCombo(Down)); d.Set(PlayerAction.PreviousFrame, new KeyCombo(Home)); d.Clear(PlayerAction.VolumeDown); }), "Down and Home set as the step keys");
        at = player.ShownFrame;
        foreach (var (key, ctrl, to, name) in new[] { (Down, false, at + 1, "Down"), (Home, false, at, "Home"), (Down, true, at + 3, "Ctrl+Down"), (Home, true, at, "Ctrl+Home") })
        {
            Click(Bar.MoreButton);
            bool wasOpen = Open();
            Tap(key, ctrl: ctrl);
            Expect(wasOpen && !Open() && Until(() => player.ShownFrame == to, 2), $"  {name} with the menu open closes it and steps (open {wasOpen} -> {Open()}, frame {player.ShownFrame}, wanted {to})");
        }
        BindKeys(d => { d.Reset(PlayerAction.NextFrame); d.Reset(PlayerAction.PreviousFrame); d.Reset(PlayerAction.VolumeDown); });

        Click(Bar.MoreButton);
        VideoMouse(Win32.WmLeftDown, 60, 60); VideoMouse(Win32.WmLeftUp, 60, 60);
        Settle();
        Expect(!Open(), "a click on the video closes it");
        Click(Bar.MoreButton);
        Tap(Esc);
        Expect(!Open() && Ui(() => !window.IsFullscreen && Keyboard.FocusedElement == window.Home), "Esc closes it; the focus is on the video");
        Click(Bar.MoreButton);
        bool opened = Open();
        Click(Bar.MoreButton);
        Expect(opened && !Open(), "a second click on the … button closes it");
        Ui(() => Bar.MoreButton.Focus());
        Tap(Enter);
        Expect(Open() && Ui(() => more.OpenedByKeyboard), "Enter with the ring on the … button opens it");
        Tap(Esc);
        Expect(!Open() && Ui(() => Keyboard.FocusedElement == Bar.MoreButton), "  Esc: closed, the ring is on the button again");
        Tap(Esc);
        Expect(Ui(() => Keyboard.FocusedElement == window.Home), "  Esc once more: the focus is on the video");

        // Playlists and tags.
        Click(Bar.MoreButton);
        Ui(() => menu.Row("new")!.Use!());
        Settle();
        Expect(Ui(() => menu.NameField is { } field && field.Box.IsKeyboardFocused), "New playlist…: the name field has the keyboard");
        at = player.ShownFrame;
        IntPtr typing = FocusHwnd();
        Tap(NextKey, to: typing); Tap(Space, to: typing); Tap('R', to: typing);
        Expect(player.ShownFrame == at && !player.IsPlaying && player.View.Rotation == 0 && Ui(() => more.IsOpen && menu.NameField != null), "while the name is typed, D, Space and R are letters and nothing else");
        Ui(() => menu.NameField!.Text = "Trip");
        Tap(Enter, to: typing);
        Expect(Until(() => window.Playlists.Items is [{ Name: "Trip", Videos: [{ } only] }] && only.Path == talk) && Open() && !Ui(() => window.IsFullscreen), "Enter: the playlist is made with the open video in it; the menu stays open");
        string list = window.Playlists.Items[0].Id;
        Expect(Until(() => menu.Row("playlist:" + list) != null), "  and it has its row in the menu");
        Ui(() => menu.Row("playlist:" + list)!.Use!());
        Expect(Until(() => window.Playlists.Items[0].Videos.Count == 0) && Open(), "unticking it takes the video out of the playlist");
        Ui(() => menu.Row("tag:0")!.Use!());
        Expect(Until(() => window.Tags.Has(talk, 0)) && Open(), "a tag ticked in the menu is on the video");
        Set(s => s with { Tags = s.Tags.WithCount(0) });
        Expect(Ui(() => menu.Row("setup") != null && menu.Row("tag:0") == null), "no tags set up: the menu offers Set up tags…");
        Ui(() => menu.Row("setup")!.Use!());
        Expect(Until(() => window.OpenSettingsWindow is { Section: SettingsSection.Appearance, IsVisible: true }) && !Open(), "Set up tags…: the settings open on Appearance and the menu closes");
        Ui(() => window.OpenSettingsWindow!.Close());
        Settle();

        // The key in the very moment a video is open: its tracks are usually not listed yet.
        bool early = false, quiet = false;
        void PressAtOnce()
        {
            window.Run(PlayerAction.Subtitles, byKey: true);
            (early, quiet) = (!player.SubtitlesListed, window.TopBar.Notices.Current == null);
        }
        Ui(() => player.FileOpened += PressAtOnce);
        NoNotice();
        OpenVideo(talk);
        Expect(Notice("Subtitles on") && Ui(() => subs.IsOn) && (quiet || !early), $"the Subtitles key right after opening ({(early ? "before" : "after")} the tracks were listed): on as soon as they are, {NoticeNow()}");
        NoNotice();
        OpenVideo(plain);
        Expect(Notice("This video has no subtitles") && Ui(() => !subs.IsOn) && (quiet || !early), $"  the same on a video without subtitles ({(early ? "before" : "after")}): said only once that is known, {NoticeNow()}");
        Ui(() => player.FileOpened -= PressAtOnce);
        OpenVideo(talk);

        // Shown by default, and a video without subtitles.
        Set(s => s with { SubtitlesByDefault = true });
        OpenVideo(plain);
        Expect(!Open(), "another video closes the menu");
        Until(() => player.SubtitlesListed);
        NoNotice();
        Tap('C');
        Expect(Notice("This video has no subtitles") && Ui(() => !subs.IsOn), $"C on a video without subtitles: {NoticeNow()}");
        Click(Bar.MoreButton);
        Expect(Ui(() => !menu.ShowSwitch.IsEnabled && menu.TrackText == "No subtitles" && !menu.ShowsTrackChevron), "  its menu: the switch is greyed out, the track reads No subtitles");
        OpenVideo(talk);
        Expect(Until(() => player.SelectedSubtitles != null && player.SubtitlesOn && subs.IsOn, 5) && player.SubtitleDelayMs == 0, "Show subtitles when a video has them: on by themselves, and the delay starts at 0 again");
    }

    // ---- the settings, applied at once (SPEC V2, V10, V11, V13) ----

    static Color Paint(FrameworkElement element, string token) => ((SolidColorBrush)element.FindResource(token)).Color;

    void Options()
    {
        Opened();
        WaitForCache();
        VideoIndex index = player.Index!;
        int middle = player.FrameCount / 2;
        GoTo(middle);
        Tap(Comma, ctrl: true);
        SettingsWindow settings = Ui(() => window.OpenSettingsWindow!);
        // Both windows open, the main one in front: what a change in the settings does is seen at once.
        Expect(ToFront() && Ui(() => settings.IsVisible), $"the settings window is open, the main window in front again (focus {Ui(() => Keyboard.FocusedElement)})");

        // Theme and accent, in both windows.
        Color dark = Ui(() => Paint(window, "bg")), sandstone = Ui(() => Paint(window, "accent"));
        Set(s => s with { Theme = AppTheme.Light });
        Expect(Ui(() => Theme.Current == ThemeKind.Light && Paint(window, "bg") != dark && Paint(settings, "bg") == Paint(window, "bg")),
            $"light theme: main window and settings window change at once ({dark} -> {Ui(() => Paint(window, "bg"))})");
        Set(s => s with { Accent = Accent.Teal });
        Expect(Ui(() => Theme.Accent == "teal" && Paint(window, "accent") != sandstone), "accent: teal at once");
        Set(s => s with { Theme = AppTheme.Dark });
        Expect(Ui(() => Paint(window, "bg") == dark), "and back to dark");

        // Skip amounts.
        Set(s => s with { SkipForwardSeconds = 3, SkipBackSeconds = 5 });
        int on = index.FrameAt(index.TimeOf(middle) + 3 + 1e-6), back = index.FrameAt(index.TimeOf(on) - 5 + 1e-6);
        Tap(Right);
        Expect(Until(() => player.ShownFrame == on), $"skip forward set to 3 s: frame {middle} -> {player.ShownFrame}");
        Tap(Left);
        Expect(Until(() => player.ShownFrame == back), $"skip back set to 5 s: frame {player.ShownFrame}");

        // Frame scrubbing off.
        WaitForCache();
        GoTo(middle);
        int handed = 0;
        window.StepHandedOver = () => handed++;
        Set(s => s with { Bar = s.Bar with { FrameScrubbing = false } });
        Expect(player.SmallBuffer && Ui(() => !Bar.Readout.IsVisible), "Frame scrubbing off: the small buffer, no frame stamp");
        Tap(NextKey); Tap(PreviousKey); Tap(NextKey, ctrl: true);
        Thread.Sleep(150);
        Expect(player.ShownFrame == middle && handed == 0, "  the step keys and the 3x scrub do nothing");
        Tap(Space);
        Expect(Until(() => player.IsPlaying && player.ShownFrame > middle + 10, 5), "  playing works as ever");
        Tap(Space);
        Tap('J');
        Expect(Ui(() => Bar.Readout.IsJumpBoxOpen && Bar.Readout.IsVisible), "  the jump key still works: the stamp is there while a position is typed");
        Tap(Esc);
        Set(s => s with { Bar = s.Bar with { FrameScrubbing = true } });
        Expect(!player.SmallBuffer && Ui(() => Bar.Readout.IsVisible), "on again: the buffer as set, the stamp back");
        WaitForCache();
        GoTo(middle);
        Tap(NextKey); Shows(middle + 1, "  D steps again");
        window.StepHandedOver = null;

        // Pan and zoom off.
        Win32.Rect v = VideoRect();
        void ZoomAndPan()
        {
            Wheel(4, v.Width / 3, v.Height / 3, false);
            VideoMouse(Win32.WmLeftDown, 200, 200); VideoMouse(Win32.WmMouseMove, 230, 220, 1); VideoMouse(Win32.WmLeftUp, 230, 220);
            Settle();
        }
        ZoomAndPan();
        Expect(!player.IsZoomReset && !player.IsPanReset, "zoomed and moved");
        Set(s => s with { Bar = s.Bar with { PanAndZoom = false } });
        Expect(Until(() => player.IsZoomReset && player.IsPanReset) && !player.PanZoomEnabled && Ui(() => !Bar.ResetPanButton.IsVisible && !Bar.ResetZoomButton.IsVisible && Bar.RotateButton.IsVisible),
            "Pan and zoom off: the whole picture is back, the two reset buttons leave the bar, Rotate stays");
        ZoomAndPan();
        Tap('R');
        Expect(player.IsZoomReset && player.IsPanReset && player.View.Rotation == 90, "  wheel and drag do nothing; R still rotates");
        Tap('R'); Tap('R'); Tap('R');
        Set(s => s with { Bar = s.Bar with { PanAndZoom = true } });
        ZoomAndPan();
        Expect(!player.IsZoomReset && Ui(() => Bar.ResetZoomButton.IsVisible && Bar.CanResetZoom), "on again: the wheel zooms, the buttons are back");

        // Smart reset.
        View zoomed = player.View;
        Tap('W');
        Expect(player.IsZoomReset && player.IsPanReset && Ui(() => !Bar.CanResetZoom && !Bar.CanResetPan), "smart reset off: W resets, and there is nothing to bring back");
        Tap('W');
        Expect(player.IsZoomReset, "  a second W changes nothing");
        Set(s => s with { SmartReset = true });
        ZoomAndPan();
        zoomed = player.View;
        Tap('W');
        Expect(player.IsZoomReset && player.IsPanReset, "smart reset on: W resets");
        Tap('W');
        Same(player.View, zoomed, "  W again brings back the view from before");
        Tap(ZoomKey);
        Expect(player.IsZoomReset && Ui(() => Bar.CanResetZoom && Bar.ResetZoomButton.IsEnabled), "  E resets the zoom; the Reset zoom button stays usable, it can bring the zoom back");
        Expect(Click(Bar.ResetZoomButton) && Until(() => player.View.Scale == zoomed.Scale), "  the button brings it back");
        Tap('W');
        Wheel(1, v.Width / 2, v.Height / 2, false);
        View other = player.View;
        Tap('W'); Tap('W');
        Same(player.View, other, "  zoomed by hand in between: the next pair of presses resets and brings back that new view");
        Tap(Backslash);
        Set(s => s with { SmartReset = false });
        Expect(player.View == new View() && Ui(() => !Bar.CanResetZoom && !Bar.CanResetPan), "switched off: what was remembered is forgotten");

        // HDR and saving.
        Set(s => s with { ViewInHdr = false });
        Expect(!player.ViewInHdr, "View in HDR off reaches the player");
        Set(s => s with { ViewInHdr = true, SaveMode = SaveMode.Both, StandardDepth = StandardDepth.Bits16 });
        GoTo(middle);
        NoNotice();
        Tap('S');
        string name = $"{Path.GetFileNameWithoutExtension(index.Path)}_{player.Label(middle)}", standard = Path.Combine(SaveFolder, name + ".png"), hdr = Path.Combine(SaveFolder, "HDR", name + "_hdr.png");
        if (index.IsHdr)
        {
            Expect(Notice("Frame saved, standard and HDR", name + ".png", 30) && File.Exists(standard) && File.Exists(hdr) && File.ReadAllBytes(standard)[24] == 16,
                $"Save frames as both, on an HDR video: two pictures, each in its folder, the standard one with 16 bits; {NoticeNow()}");
            Set(s => s with { SaveMode = SaveMode.Hdr });
            NoNotice();
            Tap('S');
            Expect(Notice("Frame saved", null, 30) && Until(() => Directory.GetFiles(Path.Combine(SaveFolder, "HDR")).Length == 2, 10) && Directory.GetFiles(SaveFolder).Length == 1, $"Save frames as HDR: one more HDR picture, no standard one; {NoticeNow()}");
        }
        else Expect(Notice("Frame saved", name + ".png", 30) && File.Exists(standard) && !File.Exists(hdr), "Save frames as both, on a video that is not HDR: one standard picture");
        Set(s => s with { SaveMode = SaveMode.Standard });

        // A very large buffer makes room while a clip is saved.
        BufferLimits limits = player.BufferLimits;
        int FramesAt(long bytes) => BufferPlan.Frames(bytes, index.Width, index.Height, index.TenBit, index.Count);
        int large = FramesAt(limits.Max), reduced = FramesAt(BufferPlan.WhileSavingClip(limits));
        Set(s => s with { BufferGb = (double)limits.Max / BufferPlan.Gb });
        GoTo(0); Tap(LeftBracket);
        GoTo(index.Count - 1); Tap(RightBracket);
        GoTo(middle);
        Expect(Until(() => player.Buffer.Frames == large && Bar.CanSaveClips, 20), $"the largest buffer: {player.Buffer.Frames} frames");
        Tap('S', ctrl: true);
        Expect(Until(() => window.IsSavingClip && Bar.ClipProgress > 0, 30) && player.Buffer.Frames == reduced && player.BufferBytes == limits.Max,
            $"  a clip being saved: {player.Buffer.Frames} frames ({reduced} expected of {large}), the size set is still {player.BufferBytes / (double)BufferPlan.Gb} GB");
        Click(Bar.SaveClipButton);
        Expect(Until(() => !window.IsSavingClip && player.Buffer.Frames == large, 30), $"  cancelled: {player.Buffer.Frames} frames again");
        Set(s => s with { Bar = s.Bar with { ClipOptions = false } }); // drops the range
        Set(s => s with { Bar = s.Bar with { ClipOptions = true } });

        // The buffer, and the Performance section.
        Set(s => s with { BufferGb = 1 });
        Same(player.BufferBytes, BufferPlan.Gb, "buffer size set to 1 GB in the settings: the player's buffer");
        Ui(() => settings.Open(SettingsSection.Performance));
        PerformanceSection perf = Ui(() => (PerformanceSection)settings.View(SettingsSection.Performance));
        GpuFacts card = player.QueryGpu();
        Line($"  Performance shows: card \"{Ui(() => perf.CardText)}\", memory \"{Ui(() => perf.MemoryText)}\", size \"{Ui(() => perf.SizeText)}\", \"{Ui(() => perf.HoldsText)}\", \"{Ui(() => perf.VideoText)}\"");
        Expect(Ui(() => perf.CardText.Contains(card.Name) && perf.SizeText.StartsWith("1") && perf.VideoText != null && perf.ChartLines.Count(l => l.Data.IsThisPc) == 1 && perf.ChartLines.Count is 8 or 9),
            "it names this PC's card, shows the size that is set and what it holds of the open video, and marks this PC in the chart");
        Expect(Ui(() => window.Performance.Range) is { } range && range.Default == (double)player.BufferLimits.Default / BufferPlan.Gb && range.SafeLimit == (double)player.BufferLimits.SafeLimit / BufferPlan.Gb,
            "the slider has the engine's limits for this card");

        Tap(Space);
        Until(() => player.IsPlaying);
        Click(perf.RunButton);
        Expect(Until(() => player.BufferTestRunning && perf.State == PerformanceSection.TestState.Running, 10) && Ui(() => !window.Video.IsEnabled && !((UIElement)window.Content).IsHitTestVisible),
            $"Run test: while it runs the main window takes no mouse input for the video (test running {player.BufferTestRunning}, section {Ui(() => $"{perf.State}, \"{perf.TestError}\"")}, video enabled {Ui(() => window.Video.IsEnabled)})");
        Expect(Until(() => perf.RunningLabel.StartsWith("Testing a ") && perf.RunningLabel.EndsWith(" buffer"), 30), $"it says what it is trying: \"{Ui(() => perf.RunningLabel)}\"");
        handed = 0;
        window.StepHandedOver = () => handed++;
        Tap(NextKey); Tap(Space); Tap('R'); Tap(RightBracket);
        Thread.Sleep(100);
        Expect(handed == 0 && player.View.Rotation == 0 && player.LoopRange == null && player.BufferTestRunning, "  and no keys: D, Space, R and ] do nothing");
        window.StepHandedOver = null;
        Click(perf.CancelButton);
        Expect(Click(perf.RunButton) && Ui(() => perf.State == PerformanceSection.TestState.Running && !window.Video.IsEnabled), "Cancel and Run test again at once: the main window goes on taking no input");
        Expect(Until(() => perf.RunningLabel.StartsWith("Testing a ") || perf.State != PerformanceSection.TestState.Running, 60) && Ui(() => perf.State == PerformanceSection.TestState.Running && perf.TestError == null && !window.Video.IsEnabled) && player.BufferTestRunning,
            $"  the new test starts when the first has put things back (\"{Ui(() => perf.RunningLabel)}\", error \"{Ui(() => perf.TestError)}\")");
        Click(perf.CancelButton);
        Expect(Until(() => !player.BufferTestRunning && perf.State == PerformanceSection.TestState.Ready && window.Video.IsEnabled && ((UIElement)window.Content).IsHitTestVisible, 60), "Cancel: the test stops, the main window takes input again");
        Expect(Until(() => player.IsPlaying, 5) && player.BufferBytes == BufferPlan.Gb, "the video plays on as before the test, and the buffer has its size again");
        Tap(Space);
        WaitForCache();
        int here = player.ShownFrame;
        Tap(NextKey);
        Expect(Until(() => player.ShownFrame == here + 1), "  D steps again");

        // This monitor, and the bar's preview.
        DisplayState display = player.Display!;
        MonitorHdr wanted = display.Hdr ? MonitorHdr.On : display.CanHdr ? MonitorHdr.Off : MonitorHdr.None;
        Same(Ui(() => settings.MonitorHdr), wanted, $"This monitor ({display.Name}: HDR on {display.Hdr}, can do HDR {display.CanHdr})");
        Ui(settings.OpenBarSetup);
        Expect(Until(() => settings.IsBarSetupOpen && settings.BarPreviewElement is ControlsBar { IsPreview: true, IsVisible: true }, 5),
            $"Control bar setup shows the real controls bar as a picture (open {Ui(() => settings.IsBarSetupOpen)}, {Ui(() => settings.BarPreviewElement)})");
        var preview = (ControlsBar)Ui(() => settings.BarPreviewElement)!;
        Ui(() => settings.BarPage.Point(BarPart.ClipOptions));
        Settle();
        Expect(Ui(() => settings.BarPreview.Tint == BarTint.Removed && preview.Timeline.LoopTint == ButtonTint.Danger && preview.LoopRangeButton.IsVisible), "pointing at Clip options (on): its buttons are tinted red in the picture");
        Ui(() => settings.BarPage.Point(null));
        Click(Ui(() => settings.BarPage.Toggle(BarPart.ClipOptions)));
        Expect(!window.Settings.Current.Bar.ClipOptions && Ui(() => !Bar.LoopRangeButton.IsVisible && !preview.LoopRangeButton.IsVisible), "its switch takes them off the real bar and off the picture");
        Ui(() => settings.BarPage.Point(BarPart.ClipOptions));
        Settle();
        Expect(Ui(() => settings.BarPreview.Tint == BarTint.Added && preview.Timeline.LoopTint == ButtonTint.Success && preview.LoopRangeButton.IsVisible), "pointing at it now: the buttons it would add, in green");
        Ui(() => settings.BarPage.Point(null));
        Click(Ui(() => settings.BarPage.Toggle(BarPart.ClipOptions)));

        // For the next start.
        Ui(settings.Close);
        Set(s => s with { Theme = AppTheme.Light, BufferGb = 2 });
        Same(player.BufferBytes, 2 * BufferPlan.Gb, "buffer size set to 2 GB");
    }

    void OptionsAgain()
    {
        Opened();
        Expect(Ui(() => Theme.Current == ThemeKind.Light && Theme.Accent == "teal"), $"after a restart: light theme, teal accent ({Ui(() => $"{Theme.Current}, {Theme.Accent}")})");
        Same(player.BufferBytes, 2 * BufferPlan.Gb, $"the buffer starts at the size in the settings ({window.Settings.Current.BufferGb} GB)");
        AppSettings s = window.Settings.Current;
        Expect(s.SkipForwardSeconds == 3 && s.SkipBackSeconds == 5 && s.StandardDepth == StandardDepth.Bits16 && !s.SmartReset && s.Bar == BarParts.Default with { FrameStamp = true }, "the other settings are kept");
        Set(s => s with { BufferGb = null });
        Same(player.BufferBytes, player.BufferLimits.Default, "buffer size back to automatic: the card's default at once");
    }

    // ---- closing with key changes that are not saved (SPEC V12, DESIGN.md 6.10) ----

    void CloseWithUnsavedKeys()
    {
        Opened();
        SettingsWindow settings = ChangeKey();
        IntPtr hwnd = Ui(() => new WindowInteropHelper(settings).Handle);
        Expect(Ui(() => settings.HasUnsavedKeys), "a key is changed and not saved");
        Ui(window.Close);
        Settle();
        Expect(Ui(() => window.IsVisible && settings.IsVisible && settings.OpenQuestion != null) && player.Index != null, "closing the main window: nothing closes, the settings window asks about the keys");
        Tap(Esc, to: hwnd);
        Thread.Sleep(400);
        Expect(Ui(() => settings.OpenQuestion == null && window.IsVisible && settings.IsVisible && settings.HasUnsavedKeys), "Esc: both windows stay, the change is still there");
        // What a second start does: it finds the lock taken and sends its file through the pipe, here from this same program.
        string other = TestClips("av", "av_720p30_noaudio.mp4");
        Task<OneInstance?> second = Task.Run(() => OneInstance.Claim(data, other));
        bool taken = Task.WaitAny([second], 10000) == 0 && second.Result == null;
        Expect(taken && Until(() => window.OpenPath == other, 20), $"a second start with a file after that: this window takes it ({taken}) and opens it ({Ui(() => window.OpenPath)})");
        Expect(Ui(() => settings.IsVisible && settings.HasUnsavedKeys), "  the settings window keeps the change");
        Ui(settings.Close);
        Settle();
        Thread.Sleep(300);
        Click(Ui(() => settings.OpenQuestion!.OtherButton));
        Expect(Until(() => window.OpenSettingsWindow == null) && Ui(() => window.IsVisible) && window.Keys[PlayerAction.NextFrame] == new KeyCombo(NextKey), "closing only the settings window afterwards, with Discard: the main window stays and the key is as before");

        settings = ChangeKey();
        Ui(window.Close);
        Settle();
        Thread.Sleep(300);
        SaveCloses(settings, "closing the main window and answering Save: the key is saved and both windows close");
    }

    /// The question is there already, for a change of section, when the main window is closed.
    void CloseAtSectionQuestion()
    {
        Opened();
        SettingsWindow settings = ChangeKey();
        Ui(() => settings.Open(SettingsSection.Saving));
        Settle();
        Expect(Ui(() => settings.OpenQuestion != null), "another section with an unsaved key: the question");
        Ui(window.Close);
        Settle();
        Thread.Sleep(300);
        Expect(Ui(() => window.IsVisible && settings.OpenQuestion != null), "closing the main window now: it waits for the answer");
        SaveCloses(settings, "answered Save: the key is saved and both windows close");
    }

    /// The settings window with a new key for Next frame that is not saved.
    SettingsWindow ChangeKey()
    {
        Tap(Comma, ctrl: true);
        SettingsWindow settings = Ui(() => window.OpenSettingsWindow!);
        Ui(() => settings.Open(SettingsSection.KeyboardShortcuts));
        KeysSection keys = Ui(() => (KeysSection)settings.View(SettingsSection.KeyboardShortcuts));
        Click(Ui(() => keys.Line(PlayerAction.NextFrame).Field));
        Tap('N', to: Ui(() => new WindowInteropHelper(settings).Handle));
        return settings;
    }

    /// Answers the open question with Save, which ends the program.
    void SaveCloses(SettingsWindow settings, string what)
    {
        bool closed = false;
        Ui(() => window.Closed += (_, _) =>
        {
            closed = true;
            Expect(window.OpenSettingsWindow == null && window.Keys[PlayerAction.NextFrame] == new KeyCombo('N'), what);
        });
        System.Windows.Controls.Button save = Ui(() => settings.OpenQuestion!.PrimaryButton);
        // The click ends the program: nothing may be asked of the window after it.
        window.Dispatcher.BeginInvoke(() => save.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)));
        var clock = Stopwatch.StartNew();
        while (!closed && clock.Elapsed.TotalSeconds < 10) Thread.Sleep(20);
        if (!closed) Expect(false, "the main window did not close after Save");
    }
}
