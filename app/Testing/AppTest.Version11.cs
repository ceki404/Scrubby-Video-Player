using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using FramePlayer.Core;
using FramePlayer.Engine;
using FramePlayer.Ui;

namespace FramePlayer.Testing;

/// The checks for what came with 1.1.0: workspaces, notes, sizes, and choices made with the mouse in the settings.
sealed partial class AppTest
{
    // ---- helpers ----

    TopBar Top => window.TopBar;

    /// Three videos in a folder of their own, a.mp4 (30 s), b.mp4 and c.mp4 (10 s each).
    static (string A, string B, string C) ThreeVideos(string folder)
    {
        string at = FreshFolder(folder), a = Path.Combine(at, "a.mp4"), b = Path.Combine(at, "b.mp4"), c = Path.Combine(at, "c.mp4");
        File.Copy(AppTestRunner.Clip, a);
        File.Copy(TestClips("av", "av_720p30_noaudio.mp4"), b);
        File.Copy(TestClips("av", "av_720p30_noaudio.mp4"), c);
        return (a, b, c);
    }

    double LeftOf(FrameworkElement element) => Ui(() => element.TranslatePoint(new Point(), Top).X);
    double RightOf(FrameworkElement element) => Ui(() => element.TranslatePoint(new Point(element.ActualWidth, 0), Top).X);

    static void ChooseItem(ContextMenu menu, string text) =>
        menu.Items.OfType<MenuItem>().First(i => (string)i.Header == text).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    /// Chooses a workspace as its item in the selector's menu does.
    void SwitchTo(string name)
    {
        Ui(() => ChooseItem(Top.Selector.MakeMenu(), name));
        if (!Until(() => window.Workspaces.Active.Name == name, 5)) throw new TimeoutException($"{name} was not switched to"); // right after stepping it waits a moment
        Settle();
    }

    string ActiveName() => Ui(() => window.Workspaces.Active.Name);
    string[] LikedNames() => Ui(() => window.Side.LikedRows.Select(r => r.Name).ToArray());
    string[] PlaylistNames() => Ui(() => window.Side.TreeRows.Where(r => r.Kind == RowKind.Playlist).Select(r => r.Name).ToArray());
    string WorkspaceLists(string id) => Path.Combine(data, "workspaces", id);

    /// A click of the real mouse: the pointer goes there, the button goes down and up a moment later, and Windows and WPF
    /// send it where they send the user's. Only once a window of this program lies under that point, so that it can never
    /// land in another one; a list that has just opened is not under the pointer before its first visible frame.
    void MouseClick(UIElement element)
    {
        Win32.GetCursorPos(out Win32.Point before);
        IntPtr own = Ui(() => ((HwndSource)PresentationSource.FromVisual(element)).Handle);
        Win32.Point at = default;
        bool There()
        {
            Point middle = element.PointToScreen(new Point(element.RenderSize.Width / 2, element.RenderSize.Height / 2));
            at = new Win32.Point { X = (int)middle.X, Y = (int)middle.Y };
            return Input.WindowFromPoint(at) == own;
        }
        if (!Until(There, 5)) throw new TimeoutException("another window covers what is to be clicked");
        try
        {
            Input.Mouse(at, Input.LeftDown);
            try { Thread.Sleep(80); Settle(); }
            finally { Input.Mouse(at, Input.LeftUp); }
            Thread.Sleep(30);
        }
        finally { Input.SetCursorPos(before.X, before.Y); }
        Settle();
    }

    // ---- workspaces (SPEC W2) ----

    void Workspaces()
    {
        var (a, b, c) = ThreeVideos("workspaces");
        SideMenu side = window.Side;
        WorkspaceStore store = window.Workspaces;
        const double titleAt = 124; // the file name in 1.0.0: right of the three buttons
        OpenVideo(b);
        Until(() => side.FolderRows.Count == 3);
        Ui(() => { window.Shelf.Like(b); window.Shelf.Like(a); });
        string mix = Ui(() => window.Playlists.CreateAndAdd("Mix", a)!.Id);
        Ui(() => window.Playlists.Add(mix, b));

        // Off: the layout and the files of 1.0.0.
        Expect(Until(() => side.LikedRows.Count == 2 && side.TreeRows.Count == 1) && !Ui(() => Top.Selector.IsVisible) && LeftOf(Top.TitleSlot) == titleAt, $"off: no selector, the file name right of the three buttons ({LeftOf(Top.TitleSlot)})");
        Expect(Until(() => File.Exists(Path.Combine(data, "liked.json")) && File.Exists(Path.Combine(data, "playlists.json"))) && !File.Exists(Path.Combine(data, "workspaces.json")) && !Directory.Exists(Path.Combine(data, "workspaces")),
            "off: the lists lie in the data folder itself, nothing of workspaces is written");

        // On.
        string pictures = Path.Combine(data, "work pictures"), hdr = Path.Combine(data, "work hdr");
        string work = Ui(() => store.Create("Work")!.Id);
        Ui(() => store.Update(work, w => w with { Icon = WorkspaceIcon.Work, Colour = Accent.Sky, PicturesFolder = pictures, HdrFolder = hdr }));
        Expect(!Ui(() => Top.Selector.IsVisible), "a workspace made while they are off shows nothing");
        Set(s => s with { WorkspacesOn = true });
        Expect(Ui(() => Top.Selector.IsVisible && (string)Top.Selector.Content == "Default") && LeftOf(Top.Selector) == titleAt && Math.Abs(RightOf(Top.Selector) - (Ui(() => side.MenuWidth) - 8)) < 1 && LeftOf(Top.TitleSlot) == Ui(() => side.MenuWidth),
            $"on: the selector above the side menu ({LeftOf(Top.Selector)} to {RightOf(Top.Selector)}), the file name above the video ({LeftOf(Top.TitleSlot)})");
        Expect(ActiveName() == "Default" && LikedNames().SequenceEqual(["a.mp4", "b.mp4"]) && PlaylistNames().SequenceEqual(["Mix"]), "  the default workspace has the lists there were");
        Ui(() => Thumb(side.WidthGrip, 40, 0));
        Settle();
        Expect(Ui(() => side.MenuWidth) == 340 && Math.Abs(RightOf(Top.Selector) - 332) < 1 && LeftOf(Top.TitleSlot) == 340, "side menu dragged wider: both follow");
        Tap('B');
        Expect(!Ui(() => Top.Selector.IsVisible) && LeftOf(Top.TitleSlot) == titleAt, "side menu hidden: no selector, the file name in its old place");
        Tap('B');
        Tap(FullscreenKey);
        bool gone = !Ui(() => Top.Selector.IsVisible);
        Tap(Esc);
        Expect(gone && Ui(() => Top.Selector.IsVisible) && Math.Abs(RightOf(Top.Selector) - 332) < 1, "fullscreen: gone with the top bar, and back as it was");

        // A switch while a video plays from Liked, with an Undo notice up.
        ClickRow(() => side.LikedList.RowOf(side.LikedRows.First(r => r.Path == a)));
        Opened(a);
        Expect(Until(() => side.Playing == PlaySource.Liked && Bar.IsLiked), "a.mp4 is played from Liked");
        Ui(() => ChooseItem(side.LikedMenu(side.LikedRows.First(r => r.Path == b)), "Unlike"));
        Expect(Notice("Removed from Liked"), "b.mp4 taken off the shelf, with Undo");
        Tap(Space);
        Until(() => player.IsPlaying && player.ShownFrame > 5);
        int from = player.ShownFrame;
        SwitchTo("Work");
        Expect(ActiveName() == "Work" && LikedNames().Length == 0 && PlaylistNames().Length == 0 && Ui(() => (string)Top.Selector.Content) == "Work", "Work chosen: its Liked and Playlists, both still empty, and its name in the selector");
        Expect(Ui(() => window.OpenPath) == a && Until(() => player.IsPlaying && player.ShownFrame > from + 10, 5), "  the open video plays on");
        Expect(Until(() => side.Playing == PlaySource.Folder && !Bar.CanGoPrevious && Bar.CanGoNext), "  from the folder list now: a.mp4 is its first video");
        Expect(Until(() => window.TopBar.Notices.Current == null && !Bar.IsLiked), "  the notice of the old list is gone, the heart is empty");
        Expect(Ui(() => window.MoreMenu.Playlists == window.Playlists) && File.ReadAllText(Path.Combine(data, "liked.json")).Contains("a.mp4") && !File.ReadAllText(Path.Combine(data, "liked.json")).Contains("b.mp4"),
            "  the … menu has the new playlists; the old shelf is written");
        Tap(Space);
        Tap(PageDown);
        Opened(b);
        Expect(true, "  Next: b.mp4 of the folder");
        OpenVideo(a);
        Tap('L');
        Expect(Until(() => side.LikedRows.Count == 1 && Bar.IsLiked) && Until(() => File.Exists(Path.Combine(WorkspaceLists(work), "liked.json"))), "Like: on the shelf of Work, in its own folder");
        Ui(() => window.Playlists.CreateAndAdd("Cuts", b));
        Expect(Until(() => side.TreeRows.Count == 1) && PlaylistNames().SequenceEqual(["Cuts"]), "a playlist made here shows here");

        // Saving.
        GoTo(20);
        NoNotice();
        Tap('S');
        string name = $"a_{player.Label(20)}.png";
        Expect(Notice("Frame saved", name, 15) && File.Exists(Path.Combine(pictures, name)) && !Directory.Exists(SaveFolder), "Save frame: into the pictures folder of Work, not the default's");
        GoTo(10); Tap(LeftBracket);
        GoTo(40); Tap(RightBracket);
        Expect(Until(() => Bar.CanSaveClips, 10), "this PC has a video encoder for clips");
        NoNotice();
        Tap('S', ctrl: true);
        CheckClip("Save clip: Work has set no folder, so the default's", $"a_{player.Label(10)}-{player.Label(40)}.mp4");
        Ui(() => store.Update(work, w => w with { ClipsFolder = @"Q:\nowhere\at all" }));
        Tap('S', ctrl: true);
        Expect(Until(() => Top.Notices.Current is { IsError: true, ButtonText: "Settings…" }, 10), $"its own clips folder is out of reach: {NoticeNow()}");
        Click(Ui(() => Top.Notices.Button));
        Expect(Ui(() => window.OpenSettingsWindow is { IsWorkspacesOpen: true } open && open.WorkspacesPage!.SelectedId == work), "  its button opens the folders of Work");
        Ui(() => window.OpenSettingsWindow!.Close());
        Ui(() => store.Update(work, w => w with { ClipsFolder = null }));
        OpenVideo(TestClips("formats", "hevc_pq_hdr10.mp4"));
        Set(s => s with { SaveMode = SaveMode.Both });
        GoTo(0);
        NoNotice();
        Tap('S');
        name = $"hevc_pq_hdr10_{player.Label(0)}";
        Expect(Notice("Frame saved, standard and HDR", name + ".png", 30) && File.Exists(Path.Combine(pictures, name + ".png")) && File.Exists(Path.Combine(hdr, name + "_hdr.png")), $"an HDR video saved as both: each picture in its folder of Work ({NoticeNow()})");
        Set(s => s with { SaveMode = SaveMode.Standard });

        // Never while a step key is held.
        OpenVideo(a);
        WaitForCache();
        GoTo(100);
        KeyDown(NextKey);
        Thread.Sleep(400);
        string during = Ui(() => { ChooseItem(Top.Selector.MakeMenu(), "Default"); return window.Workspaces.Active.Name; });
        Expect(during == "Work" && Until(() => window.Workspaces.Active.IsDefault, 3), "chosen while a step key is held: the stepping ends, and the lists change after it");
        KeyUp(NextKey);
        Settle();
        Expect(Until(() => LikedNames().SequenceEqual(["a.mp4"]) && Bar.IsLiked) && PlaylistNames().SequenceEqual(["Mix"]), "the default workspace has its own lists again, and the heart is that of its shelf");
        GoTo(30);
        NoNotice();
        Tap('S');
        CheckSaved("Save frame here", a, 30, "");

        // From a playlist, back and forth.
        Click(Ui(() => side.TabStrip.TabButtons[1]));
        ClickRow(() => side.PlaylistsList.RowOf(side.TreeRows[0]));
        ClickRow(() => side.PlaylistsList.RowOf(side.TreeRows.First(r => r.Kind == RowKind.Video && r.Path == b)));
        Opened(b);
        Expect(Until(() => side.Playing == PlaySource.Playlist(mix) && !Bar.CanGoNext), "b.mp4 is played from the playlist Mix, its last video");
        for (int i = 0; i < 6; i++) SwitchTo(i % 2 == 0 ? "Work" : "Default");
        Expect(ActiveName() == "Default" && Until(() => side.Playing == PlaySource.Folder && Bar.CanGoNext && side.TreeRows.Count == 3), "switched six times: the default's playlist is still open in the tree, b.mp4 is played from the folder");

        // Deleting the one in use, in the settings.
        Ui(() => store.Create("Short"));
        SwitchTo("Short");
        string shortId = Ui(() => store.Active.Id);
        Tap('L');
        Expect(Until(() => File.Exists(Path.Combine(WorkspaceLists(shortId), "liked.json"))), "a third workspace with a liked video");
        Tap(Comma, ctrl: true);
        SettingsWindow settings = Ui(() => window.OpenSettingsWindow!);
        Ui(settings.OpenWorkspaces);
        Settle();
        Ui(() => settings.WorkspacesPage!.Select(shortId));
        Click(Ui(() => settings.WorkspacesPage!.DeleteButton));
        Click(Ui(() => settings.OpenQuestion!.OtherButton));
        Expect(ActiveName() == "Default" && LikedNames().SequenceEqual(["a.mp4"]) && File.Exists(b), "deleted while in use: the default's lists take over, the videos stay");
        Thread.Sleep(400);
        Expect(!Directory.Exists(WorkspaceLists(shortId)), "  its lists are gone and do not come back");
        Ui(settings.Close);
        Settle();

        // Off and on again.
        SwitchTo("Work");
        Set(s => s with { WorkspacesOn = false });
        Expect(ActiveName() == "Default" && LikedNames().SequenceEqual(["a.mp4"]) && !Ui(() => Top.Selector.IsVisible) && LeftOf(Top.TitleSlot) == titleAt && Ui(() => store.ActiveFolders.Pictures) == SaveFolder, "switched off in Work: lists, folders and layout of the default workspace");
        Set(s => s with { WorkspacesOn = true });
        Expect(ActiveName() == "Work" && Ui(() => Top.Selector.IsVisible) && LikedNames().SequenceEqual(["a.mp4"]) && PlaylistNames().SequenceEqual(["Cuts"]), "on again: Work, as it was left");

        // The selector with the mouse.
        Expect(ToFront(), "the main window is in front");
        MouseClick(Top.Selector);
        Expect(Until(() => Top.Selector.IsMenuOpen, 3), "a mouse click on the selector opens its menu");
        MenuItem? item = Ui(() => PresentationSource.CurrentSources.OfType<HwndSource>().Where(s => s.RootVisual != null).SelectMany(s => Find<MenuItem>(s.RootVisual)).FirstOrDefault(i => (string)i.Header == "Default"));
        if (item == null) Expect(false, "  the menu has no item Default");
        else
        {
            MouseClick(item);
            Expect(Until(() => window.Workspaces.Active.IsDefault && !Top.Selector.IsMenuOpen, 3) && Until(() => Keyboard.FocusedElement == window.Home, 3), "  a click on Default chooses it; the keyboard is with the video");
        }
        SwitchTo("Work"); // for the next start
    }

    void WorkspacesAgain()
    {
        Settle();
        Expect(ActiveName() == "Work" && Ui(() => Top.Selector.IsVisible && (string)Top.Selector.Content == "Work") && LikedNames().SequenceEqual(["a.mp4"]) && PlaylistNames().SequenceEqual(["Cuts"]), "after a restart: the workspace used last, with its lists");
        Set(s => s with { WorkspacesOn = false });
    }

    void WorkspacesOff()
    {
        Settle();
        Expect(ActiveName() == "Default" && !Ui(() => Top.Selector.IsVisible) && PlaylistNames().SequenceEqual(["Mix"]) && window.Settings.Current.LastWorkspace != Workspace.DefaultId, "started with workspaces off: the default's lists, though Work was used last");
    }

    // ---- notes (SPEC W8) ----

    void NotesPart()
    {
        var (a, b, _) = ThreeVideos("notes");
        SideMenu side = window.Side;
        OpenVideo(b);
        Ui(() => window.Shelf.Like(a));
        string list = Ui(() => window.Playlists.CreateAndAdd("Mix", a)!.Id);
        Ui(() => side.OpenPlaylists = [list]);
        RowModel Liked() => side.LikedRows[0];
        RowModel Listed() => side.TreeRows.First(r => r.Kind == RowKind.Video);
        string folder = Path.GetDirectoryName(a)!;
        Expect(Until(() => side.LikedRows.Count == 1 && side.TreeRows.Count == 2) && Ui(() => Liked().SecondLine == folder && Listed().SecondLine == folder), $"without a note: the full folder in both lists ({Ui(() => Liked().SecondLine)})");

        GoTo(50);
        Ui(() => ChooseItem(side.LikedMenu(Liked()), "Add note…"));
        Expect(Until(() => side.NoteField is { } field && field.Box.IsKeyboardFocused), "Add note…: a field in the row, with the keyboard");
        Tap(NextKey); Tap(Space); Tap('R');
        Expect(player.ShownFrame == 50 && !player.IsPlaying && player.View.Rotation == 0 && Ui(() => side.NoteField != null), "while it is typed, D, Space and R are letters and nothing else");
        Ui(() => side.NoteField!.Text = "second set");
        Tap(Enter);
        Expect(Until(() => side.NoteField == null && Liked().SecondLine == "second set" && Listed().SecondLine == "second set") && !Ui(() => window.IsFullscreen), "Enter: the note stands in both lists");
        Expect(Ui(() => window.Notes.NoteOf(a)) == "second set" && Until(() => File.Exists(Path.Combine(data, "notes.json"))), "  and is kept in the data folder");

        // Looked for again where the liked videos are.
        string moved = Path.Combine(folder, "a moved.mp4");
        File.Move(a, moved);
        Expect(Until(() => Liked().Path == moved && Liked().HasNote && Listed().Path == moved && Listed().HasNote), "the file renamed: its rows and its note follow");

        // Not while a step key is held.
        WaitForCache();
        GoTo(60);
        KeyDown(NextKey);
        Thread.Sleep(300);
        Ui(() => window.Notes.Set(moved, "third set"));
        Thread.Sleep(200);
        bool waited = Ui(() => Liked().SecondLine == "second set");
        KeyUp(NextKey);
        Expect(waited && Until(() => Liked().SecondLine == "third set", 3), "a note changed while a step key is held shows after it");

        // A workspace has notes of its own.
        Ui(() => window.Workspaces.Create("Work"));
        Set(s => s with { WorkspacesOn = true });
        SwitchTo("Work");
        Ui(() => window.Shelf.Like(moved));
        Expect(Until(() => side.LikedRows.Count == 1 && !Liked().HasNote && Liked().SecondLine == folder), "the same video in another workspace has no note");
        SwitchTo("Default");
        Expect(Until(() => side.LikedRows.Count == 1 && Liked().SecondLine == "third set"), "back in the first one it has");
        Ui(() => ChooseItem(side.LikedMenu(Liked()), "Remove note"));
        Expect(Notice("Note removed") && Until(() => !Liked().HasNote), "Remove note: the folder is back, with the notice");
        Click(Ui(() => Top.Notices.Button));
        Expect(Until(() => Liked().SecondLine == "third set"), "Undo: the note is back");
    }

    // ---- sizes (SPEC W5, W6) ----

    /// What the bar's height has to be at this size, with the read-outs following it.
    double BarHeight(double size) => Math.Min(size / 100, Math.Max(Ui(() => Bar.ActualWidth) / BarMetrics.MinWidth, 1)) * Metrics.ControlsBarHeight;

    void Sizes()
    {
        Opened();
        WaitForCache();
        GoTo(100);
        double scale = Ui(() => VisualTreeHelper.GetDpi(window).DpiScaleX);
        int Pixels() => (int)Math.Round(Ui(() => Bar.ActualHeight) * scale);
        foreach (double size in new[] { 80, 160.0, 100 })
        {
            Set(s => s with { BarSize = size });
            Win32.Rect v = VideoRect();
            Expect(Math.Abs(Ui(() => Bar.ActualHeight) - BarHeight(size)) <= 0.6 && v == VideoSlot() && Math.Abs(WindowRect().Bottom - v.Bottom - Pixels()) <= 1,
                $"control bar at {size} %: {Ui(() => Bar.ActualHeight)} high ({BarHeight(size):F1} wanted), the video fills the rest");
            Expect(player.ShownFrame == 100, "  the picture stays");
        }

        Win32.Rect monitor = Win32.MonitorOf(window.Hwnd).Monitor;
        Tap(FullscreenKey);
        Expect(VideoRect() == monitor, "fullscreen: only the video");
        Tap('H');
        foreach (double size in new[] { 100, 160.0, 80 })
        {
            Set(s => s with { BarSize = size });
            Expect(Math.Abs(Ui(() => Bar.ActualHeight) - BarHeight(size)) <= 0.6 && Math.Abs(monitor.Bottom - VideoRect().Bottom - Pixels()) <= 1 && VideoRect() == VideoSlot(), $"  with the bar at {size} %: the video ends where the bar begins");
        }
        Click(Bar.MoreButton);
        Expect(Ui(() => window.More.IsOpen) && Click(Bar.MoreButton), "  the … menu opens above it");
        Tap('H');
        Expect(VideoRect() == monitor, "  bar switched off: only the video");
        Tap(Esc);

        // Text size and the read-outs.
        Tap(Comma, ctrl: true);
        Set(s => s with { BarSize = 100, TextSize = 150 });
        Expect(Ui(() => Theme.TextScale) == 1.5 && Ui(() => Bar.Scales) == (1.0, 1.0) && Math.Abs(Ui(() => Bar.ActualHeight) - 96) < 0.6, $"text at 150 %, the read-outs follow the bar: the bar stays ({Ui(() => Bar.Scales)})");
        Set(s => s with { ReadoutsFollowBar = false });
        Expect(Ui(() => Bar.Scales) == (1.0, 1.5) && VideoRect() == VideoSlot(), $"switched off: they have the text size ({Ui(() => Bar.Scales)}), the video fills its place");
        Set(s => s with { ReadoutsFollowBar = true });
        Expect(Ui(() => Bar.Scales) == (1.0, 1.0), "on again: the size of the bar");
        Ui(() => window.OpenSettingsWindow!.Close());
        Settle();

        // The label at the timeline handle.
        IFrameTimeline time = player.Index!.Timeline;
        foreach (TimelineLabel choice in Enum.GetValues<TimelineLabel>())
        {
            Set(s => s with { TimelineLabel = choice });
            Same(Ui(() => Bar.Timeline.LabelText!(125)), PositionLabel.ForTimeline(time, 125, choice, stampShown: true), $"timeline label, {choice}");
        }

        // Stepping: the video's place is not touched, and a size waits for the end of it.
        Set(s => s with { BarSize = 130 });
        WaitForCache();
        GoTo(200);
        int resized = 0;
        void Count(object sender, SizeChangedEventArgs e) => resized++;
        Ui(() => { window.Home.SizeChanged += Count; Bar.SizeChanged += Count; });
        KeyDown(NextKey);
        Thread.Sleep(1200);
        Ui(() => window.Settings.Update(s => s with { BarSize = 90 }));
        Thread.Sleep(200);
        bool waited = Ui(() => Bar.BarSize) == 130 && resized == 0;
        KeyUp(NextKey);
        Expect(waited, $"a step key held: neither the bar nor the video's place changes size ({resized} times), also when the setting does");
        Expect(Until(() => Bar.BarSize == 90 && Math.Abs(Bar.ActualHeight - 86.4) <= 0.6, 3) && resized > 0, "  the new size comes when it is let go");
        Ui(() => { window.Home.SizeChanged -= Count; Bar.SizeChanged -= Count; });

        Set(s => s with { BarSize = 120, TextSize = 130, TimelineLabel = TimelineLabel.Time });
    }

    void SizesAgain()
    {
        Opened();
        Expect(Ui(() => Theme.TextScale) == 1.3 && Ui(() => Bar.BarSize) == 120 && Math.Abs(Ui(() => Bar.ActualHeight) - BarHeight(120)) <= 0.6 && VideoRect() == VideoSlot(), $"after a restart: text at 130 %, the bar at 120 % ({Ui(() => Bar.ActualHeight)} high)");
        Same(Ui(() => Bar.Timeline.LabelText!(90)), PositionLabel.Time(player.Index!.Timeline, 90), "  the timeline label shows the time");
    }

    // ---- choices in the settings, with the mouse (SPEC W1) ----

    void DropDowns()
    {
        Opened();
        Tap(Comma, ctrl: true);
        SettingsWindow settings = Ui(() => window.OpenSettingsWindow!);
        void Pick(string what, SettingsSection section, Func<DropDown> box, int option, Func<bool> chosen)
        {
            Ui(() => settings.Open(section));
            Settle();
            DropDown drop = Ui(box);
            Ui(drop.BringIntoView);
            Settle();
            MouseClick(drop);
            Expect(Until(() => drop.IsOpen, 3), $"{what}: a click opens the list");
            if (!Ui(() => drop.IsOpen)) Ui(() => drop.IsOpen = true);
            Settle();
            MouseClick(Ui(() => drop.ListRows.ElementAt(option)));
            Expect(Until(() => !drop.IsOpen && drop.SelectedIndex == option, 3) && chosen(), $"  a click on \"{Ui(() => drop.Items[option].Text)}\" chooses it: the row shows \"{Ui(() => drop.ShownText)}\", the setting is changed");
            Ui(() => drop.IsOpen = false);
        }
        Pick("Skip forward", SettingsSection.Playback, () => ((PlaybackSection)settings.View(SettingsSection.Playback)).SkipForward, 1, () => window.Settings.Current.SkipForwardSeconds == AppSettings.SkipChoices[1]);
        Pick("Skip back", SettingsSection.Playback, () => ((PlaybackSection)settings.View(SettingsSection.Playback)).SkipBack, 0, () => window.Settings.Current.SkipBackSeconds == AppSettings.SkipChoices[0]);
        Pick("Timeline label", SettingsSection.Appearance, () => ((AppearanceSection)settings.View(SettingsSection.Appearance)).TimelineLabel, 1, () => window.Settings.Current.TimelineLabel == TimelineLabel.Time);
        Pick("Theme", SettingsSection.Appearance, () => ((AppearanceSection)settings.View(SettingsSection.Appearance)).ThemeChoice, 1, () => Ui(() => Theme.Current) == ThemeKind.Light);
        // Every one there is: an option with the mouse, the old one back with the keyboard, and the row opens and closes its list.
        int looked = 0;
        IntPtr hwnd = Ui(() => new WindowInteropHelper(settings).Handle);
        foreach (SettingsSection section in Enum.GetValues<SettingsSection>())
        {
            Ui(() => settings.Open(section));
            Settle();
            foreach (DropDown drop in Ui(() => Find<DropDown>(settings.View(section)).Where(d => d.IsVisible && d.IsEnabled).ToList()))
            {
                looked++;
                Ui(drop.BringIntoView);
                Settle();
                int old = Ui(() => drop.SelectedIndex), other = old == 0 ? 1 : 0;
                MouseClick(drop);
                MouseClick(Ui(() => drop.ListRows.ElementAt(other)));
                bool mouse = Until(() => !drop.IsOpen && drop.SelectedIndex == other, 3);
                Tap(Enter, to: hwnd);
                bool opened = Until(() => drop.IsOpen, 3);
                Tap(old > other ? Down : Up, to: hwnd);
                Tap(Enter, to: hwnd);
                bool keys = Until(() => !drop.IsOpen && drop.SelectedIndex == old, 3);
                MouseClick(drop);
                bool open = Until(() => drop.IsOpen, 3);
                MouseClick(drop);
                bool closed = Until(() => !drop.IsOpen && drop.SelectedIndex == old, 3);
                Expect(mouse && opened && keys && open && closed, $"{section}, {Ui(() => drop.Title)}: chosen with the mouse {mouse}, opened with Enter {opened}, chosen with the keys {keys}, a click on the row opens {open} and closes {closed}");
            }
        }
        Expect(looked >= 6, $"  that was every drop-down ({looked})");
        Set(s => s with { Tags = s.Tags.WithCount(3) });
        Ui(() => settings.Open(SettingsSection.Appearance));
        Settle();
        TagColourButton colour = Ui(() => ((AppearanceSection)settings.View(SettingsSection.Appearance)).TagRows[0].ColourButton);
        Ui(colour.BringIntoView);
        Settle();
        TagColour Now() => window.Settings.Current.Tags[0]!.Colour;
        TagColour first = Now();
        MouseClick(colour);
        var chip = Ui(() => colour.Chips.First(c => c.CanChoose && !c.IsOwn));
        MouseClick(chip);
        Expect(Until(() => !colour.IsOpen && Now() == chip.Colour, 3), $"tag colour: a click on {chip.Colour} chooses it ({first} before)");
        MouseClick(colour);
        bool shown = Until(() => colour.IsOpen, 3);
        MouseClick(colour);
        Expect(shown && Until(() => !colour.IsOpen, 3), "  a click on the button opens and closes the list");
        Tap(Enter, to: hwnd);
        Tap(chip.Colour > first ? Left : Right, to: hwnd);
        Tap(Enter, to: hwnd);
        Expect(Until(() => !colour.IsOpen && Now() != chip.Colour, 3), $"  with the keys another one ({Now()})");
        Ui(settings.Close);
        Settle();
        GoTo(0);
        Tap(Right);
        VideoIndex index = player.Index!;
        Expect(Until(() => player.ShownFrame == index.FrameAt(index.TimeOf(0) + AppSettings.SkipChoices[1] + 1e-6)), $"the skip key goes {AppSettings.SkipChoices[1]} s now (frame {player.ShownFrame})");
    }

    // ---- step latency with all of it on ----

    void LatencyWorkspaces()
    {
        Opened();
        WaitForCache();
        string open = player.Index!.Path;
        int middle = player.FrameCount / 2;
        GoTo(middle);
        Measure("warm-up", 3, null);
        var all = new List<Delays> { Measure("workspaces off, bar at 100 %", 10, null) };

        string folder = FreshFolder("latency workspaces");
        string work = Ui(() => window.Workspaces.Create("Work")!.Id);
        Ui(() => window.Workspaces.Update(work, w => w with { Icon = WorkspaceIcon.Work, Colour = Accent.Teal }));
        Set(s => s with { WorkspacesOn = true, BarSize = 130, ReadoutsFollowBar = false });
        SwitchTo("Work");
        string list = Ui(() => window.Playlists.CreateAndAdd("Review", open)!.Id);
        for (int i = 0; i < 12; i++)
        {
            string video = Path.Combine(folder, $"take {i + 1}.mp4");
            File.Copy(TestClips("av", "av_720p30_noaudio.mp4"), video);
            Ui(() => { window.Playlists.Add(list, video); window.Shelf.Like(video); window.Notes.Set(video, $"note {i + 1}"); });
        }
        SideMenu side = window.Side;
        Click(Ui(() => side.TabStrip.TabButtons[1]));
        ClickRow(() => side.PlaylistsList.RowOf(side.TreeRows.First()));
        ClickRow(() => side.PlaylistsList.RowOf(side.TreeRows.First(r => r.Kind == RowKind.Video && r.Path == open)));
        Expect(Until(() => side.Playing == PlaySource.Playlist(list) && side.TreeRows.Count == 14 && side.TreeRows.Count(r => r.HasNote) == 12) && Ui(() => Bar.BarSize) == 130,
            $"in Work, the bar at 130 %, played from an open playlist with twelve notes ({Ui(() => side.TreeRows.Count)} rows)");
        WaitForCache();
        GC.Collect(); // what the check itself left behind is not the user's
        HoldCheck("workspaces on: hold D", NextKey, false, 28, 33, 1, middle);
        HoldCheck("workspaces on: hold A", PreviousKey, false, 28, 33, -1, middle);
        HoldCheck("workspaces on: hold Ctrl+D", NextKey, true, 80, 100, 1, middle);
        GoTo(middle);
        all.Add(Measure("workspaces on, bar at 130 %", 10, null));

        SwitchTo("Default");
        SwitchTo("Work");
        Thread.Sleep(1000); // the rest after which the memory is cleaned up
        all.Add(Measure("a second after a switch", 5, null));

        Table(all);
        foreach (Delays d in all.Skip(1))
            Expect(d.Drawn.Average() < all[0].Drawn.Average() + 0.3, $"{d.Name}: key to draw {d.Drawn.Average():F2} ms on average, against {all[0].Drawn.Average():F2} with all of it off");
    }
}
