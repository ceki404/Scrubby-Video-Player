using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using FramePlayer.Core;

namespace FramePlayer.Ui.Gallery;

/// <summary>Made-up subtitles for the "…" menu: what the engine will be behind ISubtitleSource.</summary>
internal sealed class FakeSubtitles : ISubtitleSource
{
    public FakeSubtitles(params SubtitleChoice[] tracks)
    {
        Tracks = tracks;
        SelectedTrack = Array.FindIndex(tracks, t => t.IsSupported);
    }

    /// <summary>English in the file, a commentary, picture subtitles that cannot be shown, and a file next to the video.</summary>
    public static FakeSubtitles Three() => new(new("English"), new("English · Commentary"), new("German · PGS", IsSupported: false), new("English · SRT file"));

    public IReadOnlyList<SubtitleChoice> Tracks { get; }
    public int SelectedTrack { get; private set; }
    public bool IsOn { get; private set; }
    public int DelayMs { get; private set; }
    public event EventHandler? Changed;
    /// <summary>Every call the menu made, for the checks: "on", "off", "track 1", "delay 50".</summary>
    public List<string> Calls { get; } = [];

    public void SetOn(bool on) => Set(on ? "on" : "off", () => IsOn = on);
    public void SelectTrack(int index) => Set("track " + index, () => SelectedTrack = index);
    public void SetDelay(int ms) => Set("delay " + ms, () => DelayMs = ms);

    private void Set(string call, Action change)
    {
        Calls.Add(call);
        change();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>
/// A folder of made-up videos with likes, playlists and tags, for the side menu and the "…" menu: the gallery window
/// shows it to click through, --side-shots takes its pictures.
/// </summary>
internal sealed class SideDemo : IDisposable
{
    public const string LongName = "A very long file name of the kind that editing programs make 2026-12-24 final.mp4";

    public readonly string Folder, Other;
    public readonly DurationQueue Durations = new((p, _) => Dummy.DurationOf(p));
    public readonly FolderVideoList List;
    public readonly LikedShelf Shelf;
    public readonly PlaylistStore Playlists;
    public readonly TagStore Tags;
    public readonly NoteStore Notes;
    public TagSet TagSet = TagSet.Default.WithCount(5).WithName(0, "Forehand").WithName(1, "Backhand").WithName(2, "Serve").WithName(3, "Slow motion").WithName(4, "Keep");
    public string Open = "";
    public string Serve = "", Best = "";

    public SideDemo(string root)
    {
        Folder = Dummy.FreshFolder(root, "Videos");
        Other = Dummy.FreshFolder(root, "Holiday 2026");
        string data = Path.Combine(root, "data");
        List = new FolderVideoList(Durations);
        Shelf = new LikedShelf(data);
        Playlists = new PlaylistStore(data);
        Tags = new TagStore(data);
        Notes = new NoteStore(data);
    }

    public string Video(string name) => Path.Combine(Folder, name);

    /// <summary>Twelve videos, one of them open; four likes, one missing; three playlists; tags on some.</summary>
    public async Task Fill()
    {
        foreach (int i in new[] { 4819, 4820, 4821, 4822, 4823, 4900, 4901, 5000, 5001, 5002, 5003 }) Dummy.Make(Folder, $"IMG_{i}.MOV");
        Dummy.Make(Folder, LongName);
        Open = Video("IMG_4821.MOV");
        string gone = Dummy.Make(Other, "IMG_4102.MOV"), lost = Dummy.Make(Other, "IMG_4200.MOV"), beach = Dummy.Make(Other, "Beach walk with a rather long name for this list.mov");

        Shelf.Like(gone);
        Shelf.Like(beach, TimeSpan.FromSeconds(3734));
        Shelf.Like(Video(LongName), Dummy.DurationOf(LongName));
        Shelf.Like(Open, Dummy.DurationOf(Open));

        Serve = Playlists.Create("Serve practice")!.Id;
        foreach (string path in new[] { Video("IMG_4820.MOV"), Open, lost, Video(LongName), Video("IMG_5000.MOV") }) Playlists.Add(Serve, path, Dummy.DurationOf(path));
        Best = Playlists.Create("Best of 2026")!.Id;
        foreach (string path in new[] { beach, Video("IMG_4900.MOV") }) Playlists.Add(Best, path, Dummy.DurationOf(path));
        Playlists.Create("To sort out later, a playlist with quite a long name");

        Tag(Video("IMG_4819.MOV"), 1);
        Tag(Open, 0, 2);
        Tag(Video("IMG_4822.MOV"), 0, 1, 3);
        Tag(Video("IMG_4900.MOV"), 0, 1, 2, 3, 4);
        Tag(Video(LongName), 2, 4);
        Tag(beach, 3);
        Notes.Set(beach, "Sunset, the last clip of the day");
        Notes.Set(Open, "Second set");

        File.Delete(gone);
        File.Delete(lost);
        await Shelf.RecheckAsync();
        await Playlists.RecheckAsync();
        List.SetOpenVideo(Open);
        await Drive.Until(() => List.Items.Count == 12 && List.Items.All(i => Durations.Get(i.Path) != null));
    }

    public void Tag(string path, params int[] tags)
    {
        foreach (int tag in tags) Tags.Set(path, tag, true);
    }

    public SideMenu NewMenu(double width = Metrics.SideMenuWidth, SideMenuTab tab = SideMenuTab.Liked, PlaySource? playing = null, params string[] open)
    {
        var menu = new SideMenu { MenuWidth = width, Tags = TagSet, Tab = tab, ShowInExplorer = _ => { }, ChooseVideo = _ => null };
        menu.Attach(List, Durations, Shelf, Playlists, Tags, Notes);
        menu.OpenPlaylists = open;
        menu.Playing = playing ?? PlaySource.Folder;
        return menu;
    }

    public MoreMenu NewMore(ISubtitleSource? subtitles = null, bool video = true) =>
        new() { Playlists = Playlists, TagStore = Tags, Tags = TagSet, Subtitles = subtitles, VideoPath = video ? Open : null, VideoDuration = Dummy.DurationOf(Open) };

    /// <summary>The gallery's window to click through: top bar, side menu, and a More button that opens the "…" menu.</summary>
    public static async void Show(Window owner, string dataFolder)
    {
        var demo = new SideDemo(Dummy.FreshFolder(dataFolder, "side-demo"));
        await demo.Fill();
        var side = demo.NewMenu(open: demo.Serve);
        var top = new TopBar { FileName = Path.GetFileName(demo.Open), CaptionButtonsWidth = 0 };
        IReadOnlyList<Workspace> workspaces = [new(Workspace.DefaultId, "Personal") { Icon = WorkspaceIcon.Home }, new("work", "Work") { Icon = WorkspaceIcon.Work, Colour = Accent.Sky }];
        top.ShowWorkspaces(workspaces);
        top.SideMenuWidth = side.MenuWidth;
        top.WorkspaceChosen += (_, id) => top.ShowWorkspaces(workspaces, id);
        side.MenuWidthChanged += (_, _) => top.SideMenuWidth = side.MenuWidth;
        side.IsVisibleChanged += (_, _) => top.SideMenuWidth = side.IsVisible ? side.MenuWidth : 0;
        var more = new IconButton { Icon = "more", Label = "More", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 12, 0) };
        var bar = new Border { Height = 56, Child = more };
        bar.SetResourceReference(Border.BackgroundProperty, "bg");
        var video = new Border { Focusable = true, FocusVisualStyle = null };
        video.SetResourceReference(Border.BackgroundProperty, "video-bg");
        var popup = new MorePopup(demo.NewMore(FakeSubtitles.Three()));
        popup.Opened += (_, _) => more.IsOn = true;
        popup.Closed += (_, _) => { more.IsOn = false; video.Focus(); };
        more.Click += (_, _) => popup.Toggle(more, bar, video.ActualHeight - 16, byKeyboard: more.IsKeyboardFocused);

        var pane = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(side, Dock.Left);
        DockPanel.SetDock(bar, Dock.Bottom);
        foreach (var part in new FrameworkElement[] { top, side, bar, video }) pane.Children.Add(part);
        var window = new Window { Title = "Side menu and … menu", Owner = owner, Width = 1100, Height = 760, Content = pane };
        window.SetResourceReference(Control.BackgroundProperty, "bg");
        window.SetResourceReference(FrameworkElement.StyleProperty, "surface");
        window.SourceInitialized += (_, _) => Theme.FitWindow(window);

        top.SideMenuClicked += (_, _) => side.Visibility = side.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        side.NoticeRequested += (_, notice) => top.Notices.Show(notice);
        side.OpenRequested += (_, request) =>
        {
            demo.List.SetOpenVideo(request.Path);
            (side.Playing, top.FileName, popup.Menu.VideoPath) = (request.Source, Path.GetFileName(request.Path), request.Path);
        };
        side.PlaySourceChosen += (_, source) => side.Playing = source;
        // As the main window will: the menu's keys first; the rest would be step keys and bound actions.
        window.PreviewKeyDown += (_, e) =>
        {
            if (popup.IsOpen && !popup.Menu.IsNaming && popup.Menu.HandleKey(e.Key, System.Windows.Input.Keyboard.Modifiers)) e.Handled = true;
        };
        window.Closed += (_, _) =>
        {
            side.Detach();
            demo.Dispose();
        };
        window.Show();
        video.Focus();
    }

    public void Dispose()
    {
        List.Dispose();
        Durations.Dispose();
        Shelf.Dispose();
        Playlists.Dispose();
        Tags.Dispose();
        Notes.Dispose();
    }
}

/// <summary>
/// Pictures of the top bar, the side menu and the "…" menu in the dark and the light theme. --side-shots writes them
/// to ui.gallery\shots\side.
/// </summary>
internal static class SideShots
{
    public static async Task Run(string folder, string dataFolder)
    {
        Motion.Override = false;
        foreach (var kind in new[] { ThemeKind.Dark, ThemeKind.Light })
        {
            string tag = kind.ToString().ToLowerInvariant();
            Theme.Apply(kind, Theme.DefaultAccent);
            await RunOnce(Path.Combine(folder, tag), Path.Combine(dataFolder, "side-" + tag));
        }
        Theme.Apply(ThemeKind.Dark, Theme.DefaultAccent);
        Console.WriteLine($"Pictures in {folder}");
    }

    private static async Task RunOnce(string folder, string dataFolder)
    {
        void Save(string name, FrameworkElement content, double width, double height, double scale = 1, string background = "bg", Action? prepare = null) =>
            Drive.Save(Drive.Picture(content, width, height, scale, background, prepare), Path.Combine(folder, name + ".png"));

        // ---- Top bar ----
        const string name = "IMG_4821.MOV";
        foreach (double width in new[] { 640.0, 1000, 1600 }) Save($"top-{width}", new TopBar { FileName = name }, width, Metrics.TopBarHeight);
        Save("top-150", new TopBar { FileName = name }, 1000, Metrics.TopBarHeight, 1.5);
        Save("top-no-video", new TopBar(), 1000, Metrics.TopBarHeight);
        IReadOnlyList<Workspace> workspaces = [new(Workspace.DefaultId, "Personal") { Icon = WorkspaceIcon.Home }, new("work", "Work") { Icon = WorkspaceIcon.Work, Colour = Accent.Sky }];
        foreach (var workspace in workspaces)
        {
            var top = new TopBar { FileName = name, SideMenuWidth = Metrics.SideMenuWidth };
            top.ShowWorkspaces(workspaces, workspace.Id);
            Save("top-workspace-" + workspace.Name.ToLowerInvariant(), top, 1000, Metrics.TopBarHeight);
        }
        var icons = new WrapPanel { Margin = new Thickness(12) };
        foreach (var icon in Enum.GetValues<WorkspaceIcon>())
            icons.Children.Add(new WorkspaceButton { Icon = WorkspaceButton.KindOf(icon), Content = WorkspaceButton.LabelOf(icon), Width = 110, Margin = new Thickness(4) });
        Save("top-workspace-icons", icons, 380, 190, 3);
        Save("top-opening", new TopBar { OpeningName = name }, 1000, Metrics.TopBarHeight);
        Save("top-long-name-menu-unavailable", new TopBar { FileName = SideDemo.LongName, SideMenuAvailable = false }, 640, Metrics.TopBarHeight);
        var noticed = new TopBar { FileName = name };
        noticed.Notices.Show(new Notice("Playlist deleted", ButtonText: "Undo", ButtonAction: () => { }, Detail: "Serve practice"));
        Save("top-notice", noticed, 1000, Metrics.TopBarHeight);

        // ---- Side menu ----
        using var empty = new SideDemo(Dummy.FreshFolder(dataFolder, "empty"));
        foreach (var tab in new[] { SideMenuTab.Liked, SideMenuTab.Playlists })
        {
            var none = empty.NewMenu(tab: tab);
            Save($"side-empty-{tab.ToString().ToLowerInvariant()}", none, 300, 600);
            none.Detach();
        }

        using var demo = new SideDemo(Dummy.FreshFolder(dataFolder, "demo"));
        await demo.Fill();
        string[] opened = [demo.Serve, demo.Playlists.Items[2].Id];
        var sizes = new (string Name, double Width, double Height, double Scale, SideMenuTab Tab, PlaySource Playing)[]
        {
            ("side-300x800-liked", 300, 800, 1, SideMenuTab.Liked, PlaySource.Folder),
            ("side-300x800-playlists", 300, 800, 1, SideMenuTab.Playlists, PlaySource.Playlist(demo.Serve)),
            ("side-300x800-liked-played", 300, 800, 1, SideMenuTab.Liked, PlaySource.Liked),
            ("side-240x420-playlists", 240, 420, 1, SideMenuTab.Playlists, PlaySource.Playlist(demo.Serve)),
            ("side-480x900-playlists", 480, 900, 1, SideMenuTab.Playlists, PlaySource.Folder),
            ("side-480x900-liked", 480, 900, 1, SideMenuTab.Liked, PlaySource.Folder),
            ("side-300x700-playlists-150", 300, 700, 1.5, SideMenuTab.Playlists, PlaySource.Playlist(demo.Serve)),
        };
        foreach (var size in sizes)
        {
            var menu = demo.NewMenu(size.Width, size.Tab, size.Playing, opened);
            Save(size.Name, menu, size.Width, size.Height, size.Scale, prepare: () =>
            {
                if (menu.FolderList.RowOf(menu.FolderRows[1]) is { } row) Pages.Hot(row);
            });
            menu.Detach();
        }
        var closed = demo.NewMenu(tab: SideMenuTab.Playlists);
        Save("side-300x500-playlists-closed", closed, 300, 500);
        closed.Detach();

        // In a real window: the ring, renaming, the right-click menus.
        var side = demo.NewMenu(tab: SideMenuTab.Playlists, playing: PlaySource.Playlist(demo.Serve), open: opened);
        var window = await Drive.HostActive(side, 300, 800);
        double dpi = VisualTreeHelper.GetDpi(window).DpiScaleX;
        void Photo(string file) => Drive.Save(Drive.Photo(window, 300, 800, dpi), Path.Combine(folder, file + ".png"));
        var list = side.TreeRows[0];
        side.PlaylistsList.FocusRow(side.TreeRows[2]);
        Drive.Pump();
        Photo("side-ring-on-tree-row");
        side.PlaylistsList.FocusRow(side.TreeRows.First(r => r.HasNote));
        Drive.Pump();
        Photo("side-note-row-ring");
        side.TabStrip.TabButtons[1].Focus();
        Drive.Pump();
        Photo("side-ring-on-tab");
        side.BeginRename(list);
        Drive.Pump();
        Photo("side-rename");
        side.RenameField!.Text = "Best of 2026";
        side.EndRename(save: true);
        Drive.Pump();
        Photo("side-rename-refused");
        side.EndRename(save: false);

        var menus = new (string Name, ContextMenu? Menu)[]
        {
            ("menu-folder", side.FolderMenu(side.FolderRows.First(r => r.Name == "IMG_4822.MOV"))),
            ("menu-folder-open-video", side.FolderMenu(side.FolderRows.First(r => r.IsOpen))),
            ("menu-liked", side.LikedMenu(side.LikedRows[0])),
            ("menu-liked-missing", side.LikedMenu(side.LikedRows.First(r => r.IsMissing))),
            ("menu-playlist", side.TreeMenu(list)),
            ("menu-playlist-video", side.TreeMenu(side.TreeRows[1])),
            ("menu-playlist-video-missing", side.TreeMenu(side.TreeRows.First(r => r.IsMissing))),
        };
        foreach (var (file, menu) in menus)
        {
            if (menu is null) continue;
            menu.PlacementTarget = side;
            menu.IsOpen = true;
            menu.UpdateLayout();
            Drive.Pump();
            Drive.Save(Drive.Photo(menu, menu.ActualWidth, menu.ActualHeight, VisualTreeHelper.GetDpi(menu).DpiScaleX), Path.Combine(folder, file + ".png"));
            menu.IsOpen = false;
        }
        side.Detach();
        window.Close();

        // ---- The "…" menu ----
        void More(string file, MoreMenu menu, Action? prepare = null, double scale = 1)
        {
            prepare?.Invoke();
            menu.Measure(new Size(menu.Width, double.PositiveInfinity));
            Save(file, menu, menu.Width, Math.Ceiling(menu.DesiredSize.Height), scale, "video-bg");
        }
        var subtitles = FakeSubtitles.Three();
        subtitles.SetOn(true);
        subtitles.SetDelay(150);
        More("more", demo.NewMore(subtitles));
        More("more-150", demo.NewMore(subtitles), scale: 1.5);
        var tracks = demo.NewMore(subtitles);
        More("more-track-list", tracks, () => { tracks.HandleKey(System.Windows.Input.Key.Down); tracks.HandleKey(System.Windows.Input.Key.Down); tracks.HandleKey(System.Windows.Input.Key.Enter); tracks.HandleKey(System.Windows.Input.Key.Down); });
        var off = FakeSubtitles.Three();
        off.SetDelay(-50);
        More("more-subtitles-off", demo.NewMore(off));
        More("more-no-subtitles", demo.NewMore());
        More("more-no-video", demo.NewMore(video: false));
        var bare = new MoreMenu { Playlists = empty.Playlists, TagStore = empty.Tags, Tags = TagSet.Default.WithCount(0), VideoPath = demo.Open };
        More("more-no-playlists-no-tags", bare);
        var ring = demo.NewMore(subtitles);
        More("more-ring-on-playlist", ring, () => { for (int i = 0; i < 4; i++) ring.HandleKey(System.Windows.Input.Key.Down); Pages.Hot(ring.Row("tag:1")!); });
        var small = demo.NewMore(subtitles);
        small.MaxPanelHeight = 300;
        More("more-scrolls-at-300", small, () => small.HandleKey(System.Windows.Input.Key.End));

        // The name field takes the keyboard: in a real window.
        var naming = demo.NewMore(subtitles);
        var host = await Drive.HostActive(new Border { Child = naming, VerticalAlignment = VerticalAlignment.Top }, naming.Width, 640);
        host.SetResourceReference(Control.BackgroundProperty, "video-bg");
        void Field(string file)
        {
            Drive.Pump();
            Drive.Save(Drive.Photo(host, naming.Width, naming.ActualHeight, dpi), Path.Combine(folder, file + ".png"));
        }
        naming.Row("new")!.Use!();
        Field("more-name-field");
        naming.NameField!.Text = "Slow serves";
        Field("more-name-typed");
        naming.NameField.Text = "best of 2026";
        Drive.Key(naming.NameField.Box, System.Windows.Input.Key.Enter);
        Field("more-name-refused");
        host.Close();
    }
}
