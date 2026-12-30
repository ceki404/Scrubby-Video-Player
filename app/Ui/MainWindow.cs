using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using FramePlayer.Core;
using FramePlayer.Engine;

namespace FramePlayer.Ui;

/// The app's window: puts the controls of the interface kit around the video and connects them with the player.
/// The other parts: MainWindow.Actions (keys and commands), .Video (opening, saving frames), .Lists (the list being
/// played, previous and next, repeat), .Loop (loop range, saving clips), .More (the "…" menu, subtitles),
/// .Settings (the settings window and what the settings change here), .Workspaces (the lists of the workspace in use),
/// .Frame (Windows frame, fullscreen).
/// Everything here runs on the interface thread.
sealed partial class MainWindow : Window
{
    readonly Player _player;
    readonly SettingsStore _settings;
    readonly KeyBindings _keys;
    readonly KeyRouter _router;
    readonly DurationQueue _durations = new(VideoIndex.ReadDuration);
    readonly FolderVideoList _folder;
    readonly TagStore _tags;

    readonly SideMenu _side = new();
    readonly TopBar _top = new() { VerticalAlignment = VerticalAlignment.Top };
    readonly ControlsBar _bar = new();
    readonly PaneMessage _message = new();
    readonly VideoHost _video;
    /// Around the video. Holds the keyboard focus whenever no control was reached with Tab.
    readonly Border _home = new() { Focusable = true, FocusVisualStyle = null };
    readonly Grid _pane = new();
    bool _tooNarrow, _closed;

    // What reaches outside the app; tests replace these.
    internal Func<string?, string?> ChooseVideo = WindowsShell.ChooseVideo, ChooseFolder = WindowsShell.ChooseFolder;
    internal Action<string> ShowFile = WindowsShell.ShowFile, ShowFolder = WindowsShell.ShowFolder;

    /// <param name="dataFolder">Likes, playlists, notes, tags and workspaces.</param>
    public MainWindow(Player player, SettingsStore settings, string dataFolder)
    {
        _player = player;
        _settings = settings;
        _applied = settings.Current;
        _keys = new KeyBindings(_settings);
        _router = new KeyRouter(_keys);
        Tip.Keys = _keys;
        _folder = new FolderVideoList(_durations);
        _workspaces = new WorkspaceStore(dataFolder, settings);
        (_shelf, _playlists, _notes) = OpenLists();
        _tags = new TagStore(dataFolder);
        _video = new VideoHost(player) { Visibility = Visibility.Hidden, Focusable = false, FileDropped = OpenSoon, IsWindowEdge = IsResizeEdge };
        _subtitles = new PlayerSubtitles(player, () => _settings.Current.SubtitlesByDefault);
        _performance = new PlayerPerformance(player, KeepInputAway);
        _more = new MorePopup(_moreMenu);

        Title = AppInfo.Name;
        SetResourceReference(StyleProperty, "surface");
        BuildLayout();
        SetTabOrder();
        ConnectControls();
        ConnectPlayer();
        ConnectFrame();
        _side.Attach(_folder, _durations, _shelf, _playlists, _tags, _notes);
        ConnectLists();
        ConnectWorkspaces();
        ConnectLoop();
        ConnectMore();
        ConnectSettings();
        ShowClosed();
        ShowParts();
        Loaded += (_, _) => _home.Focus();
    }

    void BuildLayout()
    {
        _home.SetResourceReference(Border.BackgroundProperty, "video");
        _home.Child = new Grid { Children = { _video, _message } };
        _pane.RowDefinitions.Add(new RowDefinition());
        _pane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(_bar, 1);
        _pane.Children.Add(_home);
        _pane.Children.Add(_bar);

        var root = new Grid();
        root.SetResourceReference(StyleProperty, "surface");
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        root.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(_pane, 1);
        Grid.SetColumnSpan(_top, 2);
        _side.Margin = new Thickness(0, Metrics.TopBarHeight, 0, 0); // it stands below the top bar
        root.Children.Add(_side);
        root.Children.Add(_pane);
        root.Children.Add(_top);
        root.SizeChanged += (_, e) => { if (e.WidthChanged) FitSideMenu(e.NewSize.Width); };
        Content = root;
    }

    /// DESIGN.md 13.2: the video, the three buttons of the top bar and the workspace selector, then the side menu and the controls bar. Those two
    /// have their stops in the right order already, and they come after everything that has a number.
    void SetTabOrder()
    {
        UIElement[] first = [_home, _top.SideMenuButton, _top.SettingsButton, _top.OpenButton, _top.Selector];
        for (int i = 0; i < first.Length; i++) KeyboardNavigation.SetTabIndex(first[i], i);
    }

    void ConnectControls()
    {
        AppSettings saved = _settings.Current;
        _side.SplitRatio = saved.SplitRatio;
        (_bar.Volume.Volume, _bar.Volume.IsMuted) = (_player.Volume, _player.Muted) = (saved.Volume, saved.Muted);

        _side.NoticeRequested += (_, notice) => Notify(notice);
        double? dragged = null; // a width the narrow window forced on the menu is not the user's choice
        _side.MenuWidthChanged += (_, _) =>
        {
            dragged = _side.MenuWidth;
            _top.SideMenuWidth = _side.MenuWidth;
        };
        _side.LayoutChosen += (_, _) =>
        {
            _settings.Update(s => s with { SideMenuWidth = dragged ?? s.SideMenuWidth, SplitRatio = _side.SplitRatio });
            dragged = null;
        };
        _side.ChooseVideo = folder => ChooseVideo(folder);
        _side.ShowInExplorer = path => ShowFile(path);
        _folder.Changed += (_, _) => Dispatcher.BeginInvoke(FollowRename);

        _top.SideMenuClicked += (_, _) => Run(PlayerAction.SideMenu);
        _top.OpenClicked += (_, _) => Run(PlayerAction.Open);
        _top.SettingsClicked += (_, _) => Run(PlayerAction.Settings);
        _message.OpenClicked += (_, _) => Run(PlayerAction.Open);

        _bar.PlayPauseClicked += (_, _) => Run(PlayerAction.PlayPause);
        _bar.SaveFrameClicked += (_, _) => Run(PlayerAction.SaveFrame);
        _bar.LikeClicked += (_, _) => Run(PlayerAction.Like);
        _bar.RotateClicked += (_, _) => Run(PlayerAction.Rotate);
        _bar.ResetPanClicked += (_, _) => Run(PlayerAction.ResetPan);
        _bar.ResetZoomClicked += (_, _) => Run(PlayerAction.ResetZoom);
        _bar.FullscreenClicked += (_, _) => Run(PlayerAction.Fullscreen);
        _bar.Volume.VolumeChanged += (_, _) =>
        {
            (_player.Volume, _player.Muted) = (_bar.Volume.Volume, _bar.Volume.IsMuted);
            _settings.Update(s => s with { Volume = _bar.Volume.Volume, Muted = _bar.Volume.IsMuted });
        };

        // The thumb and the two handles of the loop range drag the same way.
        bool resume = false;
        _bar.Timeline.DragStarted += (_, _) => { ReleaseSteps(); resume = _player.IsPlaying; _player.Pause(); };
        _bar.Timeline.ValueChanging += (_, frame) => _player.Jump(frame);
        // Dragged to the very end it stays there: Play would start again from the beginning. With a loop range on it goes round.
        _bar.Timeline.DragCompleted += (_, frame) => { if (resume && (frame < _player.FrameCount - 1 || _loop.IsOn)) _player.Play(); };
        _bar.Timeline.DragCancelled += (_, frame) => { _player.Jump(frame); if (resume) _player.Play(); };

        _bar.Readout.JumpOpened += (_, _) =>
        {
            ReleaseSteps();
            _player.Pause();
            if (_player.ShownFrame >= 0) _bar.SetFrame(_player.ShownFrame);
        };
        _bar.Readout.JumpRequested += (_, frame) => _player.Jump(frame);
        _bar.Readout.JumpClosed += (_, _) =>
        {
            _home.Focus();
            if (_barForJump) { _barForJump = false; ShowParts(); }
        };
        _video.Pressed += () => { _bar.Readout.CloseJumpBox(); _more.Close(); _home.Focus(); };

        PreviewKeyDown += (_, e) => OnKey(e);
        PreviewKeyUp += (_, e) => Follow(_router.KeyUp(e));
        _afterStepping.Tick += (_, _) => AfterStepping();
        Deactivated += (_, _) => ReleaseSteps();
        InputManager.Current.EnterMenuMode += OnMenuOpened;
        // After any mouse click the focus goes home to the video, unless it went into a text field.
        PreviewMouseUp += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (IsActive && !IsTyping(Keyboard.FocusedElement) && !InputManager.Current.IsInMenuMode && !_more.IsOpen) _home.Focus();
        });

        AllowDrop = true;
        PreviewDragEnter += OnDragOver;
        PreviewDragOver += OnDragOver;
        PreviewDrop += (_, e) => { OnDragOver(e.Source, e); if (VideoDrop.VideoIn(e.Data) is { } file) OpenSoon(file); };
    }

    void ConnectPlayer()
    {
        _slowOpening.Tick += OnSlowOpening;
        _player.FileOpened += OnFileOpened;
        _player.OpenFailed += OnOpenFailed;
        _player.Failed += OnPlayerFailed;
        _player.FrameShown += frame => { _bar.SetFrame(frame); if (_video.Visibility != Visibility.Visible && _open != null) ShowVideo(); };
        _player.PlayingChanged += () =>
        {
            if (_bar.IsPlaying != _player.IsPlaying) _bar.IsPlaying = _player.IsPlaying;
            RestDurations();
        };
        _player.ViewChanged += ShowViewState;
    }

    static void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = VideoDrop.VideoIn(e.Data) != null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    void OnMenuOpened(object? sender, EventArgs e) => ReleaseSteps();

    // ---- layout ----

    /// DESIGN.md 3.10: the pane keeps its 624; the side menu gives way first and then hides.
    void FitSideMenu(double width)
    {
        if (_fullscreen) return;
        _tooNarrow = !_side.FitWindow(width);
        _side.MenuWidth = _settings.Current.SideMenuWidth;
        ShowParts();
    }

    /// Which parts of the window are there, from the settings, the width and fullscreen.
    void ShowParts()
    {
        bool side = !_fullscreen && !_tooNarrow && _settings.Current.SideMenuShown;
        _side.Visibility = side ? Visibility.Visible : Visibility.Collapsed;
        _top.SideMenuWidth = side ? _side.MenuWidth : 0; // the workspace selector stands above it
        _top.Visibility = _fullscreen ? Visibility.Collapsed : Visibility.Visible;
        if (_top.SideMenuAvailable == _tooNarrow) _top.SideMenuAvailable = !_tooNarrow;
        _pane.Margin = new Thickness(0, _fullscreen ? 0 : Metrics.TopBarHeight, 0, 0);
        _bar.Visibility = !_fullscreen || _settings.Current.FullscreenControls || _barForJump ? Visibility.Visible : Visibility.Collapsed;
        if (_bar.Visibility != Visibility.Visible) _more.Close();
    }

    // ---- closing ----

    protected override void OnClosing(CancelEventArgs e)
    {
        if (AsksAboutKeys()) { e.Cancel = true; return; } // before Closing is raised: on it the program stops taking files from later starts
        base.OnClosing(e);
        if (e.Cancel) return;
        _closed = true;
        RememberPlace();
        _more.Close();
        _settingsWindow?.CloseNow();
        InputManager.Current.EnterMenuMode -= OnMenuOpened;
        _slowOpening.Stop();
        _pointerTimer.Stop();
        StopClip(); // before the player goes: its file is given up and taken away
        _performance.StopTest(); // the same: it drives the player from a thread of its own
        _side.Detach();
        _player.Dispose(); // finishes running saves and stops drawing while the video window still exists
        _folder.Dispose();
        _durations.Dispose();
        _shelf.Dispose();
        _playlists.Dispose();
        _notes.Dispose();
        _tags.Dispose();
        _workspaces.Dispose();
        _settings.Dispose();
    }

    // ---- for the app test ----

    internal SideMenu Side => _side;
    internal TopBar TopBar => _top;
    internal ControlsBar Bar => _bar;
    internal PaneMessage Message => _message;
    internal FrameworkElement Home => _home;
    internal SettingsStore Settings => _settings;
    internal KeyBindings Keys => _keys;
    internal LikedShelf Shelf => _shelf;
    internal PlaylistStore Playlists => _playlists;
    internal TagStore Tags => _tags;
    internal string? OpenPath => _open;
}
