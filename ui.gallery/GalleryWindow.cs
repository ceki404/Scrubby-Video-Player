using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using FramePlayer.Core;

namespace FramePlayer.Ui.Gallery;

/// <summary>
/// The kit put together with a fake video, to click through by hand. A strip of buttons at the top triggers the states
/// that need an engine. File Explorer and the file dialogs are the real ones here.
/// </summary>
internal sealed class GalleryWindow : Window
{
    private readonly SettingsStore _settings;
    private readonly KeyBindings _keys;
    private readonly KeyRouter _router;
    private readonly DurationQueue _durations = new((path, cancel) =>
    {
        cancel.WaitHandle.WaitOne(30);
        return cancel.IsCancellationRequested ? null : Dummy.DurationOf(path);
    });
    private readonly FolderVideoList _folder;
    private readonly LikedShelf _shelf;
    private readonly SideMenu _side = new();
    private readonly TopBar _top = new() { CaptionButtonsWidth = 0 };
    private readonly ControlsBar _bar = new();
    private readonly PaneMessage _pane = new();
    private readonly TextBlock _picture = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _video = new() { Focusable = true, FocusVisualStyle = null };
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(8) };
    private readonly Stopwatch _clock = new();
    private NoticeWindow? _noticeWindow;
    private SettingsWindow? _settingsWindow;
    private string? _open;
    private int _frame, _playedFrom, _step;
    private bool _fast, _resume;

    public GalleryWindow(string dataFolder)
    {
        Directory.CreateDirectory(dataFolder);
        _settings = new SettingsStore(dataFolder, Dummy.Folders(dataFolder));
        _keys = new KeyBindings(_settings);
        _router = new KeyRouter(_keys);
        Tip.Keys = _keys;
        _folder = new FolderVideoList(_durations);
        _shelf = new LikedShelf(dataFolder);

        string videos = Path.Combine(dataFolder, "Videos");
        if (!Directory.Exists(videos))
        {
            Directory.CreateDirectory(videos);
            for (int i = 1; i <= 40; i++) Dummy.Make(videos, $"IMG_{i}.MOV");
            Dummy.Make(videos, "A very long file name of the kind that editing programs like to make 2026-12-24 final.mp4");
        }

        Title = "Interface kit gallery";
        (Width, Height, MinWidth, MinHeight) = (1280, 840, 640, 480);
        SetResourceReference(BackgroundProperty, "bg");
        SetResourceReference(StyleProperty, "surface");
        SourceInitialized += (_, _) => Theme.FitWindow(this);

        _picture.SetResourceReference(StyleProperty, "title");
        Theme.KeepDark(_video); // on black in both themes
        _video.SetResourceReference(Border.BackgroundProperty, "video-bg");
        _video.Child = _picture;

        var pane = new Grid { Margin = new Thickness(0, Metrics.TopBarHeight, 0, 0) };
        pane.RowDefinitions.Add(new RowDefinition());
        pane.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        pane.Children.Add(_video);
        pane.Children.Add(_pane);
        Grid.SetRow(_bar, 1);
        pane.Children.Add(_bar);
        var player = new Grid();
        player.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        player.ColumnDefinitions.Add(new ColumnDefinition());
        _side.Margin = new Thickness(0, Metrics.TopBarHeight, 0, 0);
        player.Children.Add(_side);
        Grid.SetColumn(pane, 1);
        player.Children.Add(pane);
        Grid.SetColumnSpan(_top, 2);
        player.Children.Add(_top);

        var strip = Strip(videos);
        DockPanel.SetDock(strip, Dock.Top);
        Content = new DockPanel { Children = { strip, player } };

        Connect(videos);
        _side.Attach(_folder, _durations, _shelf);
        Closing += (_, _) => _settingsWindow?.Close();
        Closed += (_, _) =>
        {
            _side.Detach();
            _folder.Dispose();
            _durations.Dispose();
            _shelf.Dispose();
            _settings.Dispose();
        };
        Loaded += (_, _) => _video.Focus();
    }

    private WrapPanel Strip(string videos)
    {
        var strip = new WrapPanel { Margin = new Thickness(8) };
        void Add(string text, Action run)
        {
            var button = new KitButton { Content = text, Margin = new Thickness(0, 0, 6, 0) };
            button.Click += (_, _) => run();
            strip.Children.Add(button);
        }
        Add("No video", () => OpenVideo(null));
        Add("Can't open", () => { OpenVideo(null); _pane.ShowCannotOpen("IMG_7.MOV is damaged."); });
        Add("Opening…", () => { OpenVideo(null); _pane.ShowOpening("IMG_7.MOV"); });
        Add("No sound", () => _bar.Volume.HasSound = !_bar.Volume.HasSound);
        Add("Can reset", () => _bar.CanResetPan = _bar.CanResetZoom = !_bar.CanResetPan);
        Add("Saving…", () => Notify(Notice.Saving()));
        Add("Save failed", () => Notify(Notice.SaveFailed("the save folder can't be found", OpenSettings)));
        Add("Fullscreen notice", () => ShowInWindow(Notice.LeaveFullscreen(_keys[PlayerAction.ShowControlsInFullscreen]?.ToString())));
        Add("…with a button", () => ShowInWindow(Notice.RemovedFromLiked(() => { })));
        Add("Contrast colours", () => Theme.OverrideContrast(Theme.Contrast ? null : true));
        Add("Dark / light", () => Theme.Apply(Theme.IsDark ? ThemeKind.Light : ThemeKind.Dark));
        Add("Base controls…", () => new PagesWindow { Owner = this }.Show());
        Add("Side menu and … menu…", () => SideDemo.Show(this, Path.GetDirectoryName(videos)!));
        Add("New file", () => Dummy.Make(videos, $"NEW_{DateTime.Now:HHmmss}.MOV"));
        return strip;
    }

    private void Connect(string videos)
    {
        var settings = _settings.Current;
        (_side.MenuWidth, _side.SplitRatio) = (settings.SideMenuWidth, settings.SplitRatio);
        (_bar.Volume.Volume, _bar.Volume.IsMuted) = (settings.Volume, settings.Muted);
        ShowSideMenu(settings.SideMenuShown);

        _side.OpenRequested += (_, request) => OpenVideo(request.Path);
        _side.NoticeRequested += (_, notice) => Notify(notice);
        _side.LayoutChosen += (_, _) => _settings.Update(s => s with { SideMenuWidth = _side.MenuWidth, SplitRatio = _side.SplitRatio });
        _shelf.Changed += (_, _) => Dispatcher.BeginInvoke(() => _bar.IsLiked = _open != null && _shelf.IsLiked(_open));

        _top.SideMenuClicked += (_, _) => Run(PlayerAction.SideMenu);
        _top.OpenClicked += (_, _) => Run(PlayerAction.Open);
        _top.SettingsClicked += (_, _) => Run(PlayerAction.Settings);
        _pane.OpenClicked += (_, _) => Run(PlayerAction.Open);

        _bar.PlayPauseClicked += (_, _) => Run(PlayerAction.PlayPause);
        _bar.SaveFrameClicked += (_, _) => Run(PlayerAction.SaveFrame);
        _bar.LikeClicked += (_, _) => Run(PlayerAction.Like);
        _bar.RotateClicked += (_, _) => Run(PlayerAction.Rotate);
        _bar.ResetPanClicked += (_, _) => Run(PlayerAction.ResetPan);
        _bar.ResetZoomClicked += (_, _) => Run(PlayerAction.ResetZoom);
        _bar.FullscreenClicked += (_, _) => Run(PlayerAction.Fullscreen);
        PagesBar.Demo(_bar, () => _frame, _top.Notices);
        _bar.Volume.VolumeChanged += (_, _) => _settings.Update(s => s with { Volume = _bar.Volume.Volume, Muted = _bar.Volume.IsMuted });
        _bar.Timeline.DragStarted += (_, _) => { _resume = _bar.IsPlaying; Play(false); };
        _bar.Timeline.ValueChanging += (_, frame) => GoTo(frame);
        _bar.Timeline.DragCompleted += (_, _) => { if (_resume) Play(true); };
        _bar.Timeline.DragCancelled += (_, frame) => { GoTo(frame); if (_resume) Play(true); };
        _bar.Readout.JumpOpened += (_, _) => { Release(); Play(false); };
        _bar.Readout.JumpRequested += (_, frame) => GoTo(frame);
        _bar.Readout.JumpClosed += (_, _) => _video.Focus();

        _timer.Tick += (_, _) => Tick();
        PreviewKeyDown += (_, e) =>
        {
            var route = _router.KeyDown(e, new KeySituation(false, _bar.Readout.IsJumpBoxOpen, _bar.Timeline.IsDragging));
            e.Handled = route.Handled;
            Follow(route);
        };
        PreviewKeyUp += (_, e) => Follow(_router.KeyUp(e));
        Deactivated += (_, _) => Release();
        // After any mouse click the focus goes home to the video.
        PreviewMouseUp += (_, _) => Dispatcher.BeginInvoke(() => { if (IsActive && !_bar.Readout.IsJumpBoxOpen) _video.Focus(); });
        OpenVideo(Path.Combine(videos, "IMG_7.MOV"));
    }

    private void Follow(KeyRoute route)
    {
        switch (route.Kind)
        {
            case KeyRouteKind.RunAction: Run(route.Action!.Value); break;
            case KeyRouteKind.StepDown:
                if (_open is null) break;
                Motion.StepKeyHeld = true;
                Tip.CloseOpen();
                _noticeWindow?.CloseNow();
                Play(false);
                (_step, _fast) = (route.Direction, route.Fast);
                GoTo(_frame + (_fast ? 3 * _step : _step));
                _clock.Restart();
                _timer.Start();
                break;
            case KeyRouteKind.StepSpeed: _fast = route.Fast; break;
            case KeyRouteKind.StepUp: StopStep(); break;
            case KeyRouteKind.CancelDrag: _bar.Timeline.CancelDrag(); break;
        }
    }

    private void Release()
    {
        if (_router.ReleaseHeld().Kind == KeyRouteKind.StepUp) StopStep();
    }

    private void StopStep()
    {
        _step = 0;
        Motion.StepKeyHeld = false;
        if (!_bar.IsPlaying) _timer.Stop();
    }

    private void Run(PlayerAction action)
    {
        switch (action)
        {
            case PlayerAction.PlayPause: if (_open != null) { if (_frame == Dummy.Video.FrameCount - 1) GoTo(0); Play(!_bar.IsPlaying); } break;
            case PlayerAction.JumpToPosition: _bar.Readout.OpenJumpBox(); break;
            case PlayerAction.Mute: _bar.Volume.ToggleMute(); break;
            case PlayerAction.VolumeUp: _bar.Volume.Step(1); break;
            case PlayerAction.VolumeDown: _bar.Volume.Step(-1); break;
            case PlayerAction.ResetPan: _bar.CanResetPan = false; break;
            case PlayerAction.ResetZoom: _bar.CanResetZoom = false; break;
            case PlayerAction.Fullscreen: _bar.IsFullscreen = !_bar.IsFullscreen; break;
            case PlayerAction.SideMenu: ShowSideMenu(_side.Visibility != Visibility.Visible); break;
            case PlayerAction.Open: if (WindowsShell.ChooseVideo(_folder.Folder) is { } path) OpenVideo(path); break;
            case PlayerAction.Settings: OpenSettings(); break;
            case PlayerAction.SaveFrame when _open != null:
                string name = $"{Path.GetFileNameWithoutExtension(_open)}_{_bar.Readout.Label}.png";
                _bar.ShowSaved();
                Notify(Notice.Saved(name, () => Notify(new Notice("(the gallery saves nothing)", Time: TimeSpan.FromSeconds(2)))));
                break;
            case PlayerAction.Like when _open != null:
                if (_shelf.Toggle(_open, _durations.Get(_open))) _bar.ShowLiked(); else _bar.IsLiked = false;
                break;
        }
    }

    private void OpenSettings()
    {
        if (_settingsWindow != null) { _settingsWindow.Activate(); return; }
        _settingsWindow = SettingsDemo.Open(_settings, _keys, owner: this, onScreen: true).Window;
        _settingsWindow.Closed += (_, _) => { _settingsWindow = null; _video.Focus(); };
    }

    private void OpenVideo(string? path)
    {
        Play(false);
        _open = path;
        _top.FileName = Path.GetFileName(path);
        _pane.ShowNoVideo();
        _pane.Visibility = path is null ? Visibility.Visible : Visibility.Collapsed;
        _bar.SetVideo(path is null ? null : Dummy.Video);
        if (path != null) _bar.IsLiked = _shelf.IsLiked(path);
        _folder.SetOpenVideo(path);
        GoTo(0);
    }

    private void GoTo(int frame)
    {
        _frame = Math.Clamp(frame, 0, Dummy.Video.FrameCount - 1);
        _bar.SetFrame(_frame);
        _picture.Text = $"fake picture {_frame}";
        if (_bar.IsPlaying) { _playedFrom = _frame; _clock.Restart(); }
    }

    private void Play(bool play)
    {
        _bar.IsPlaying = play;
        _playedFrom = _frame;
        _clock.Restart();
        if (play) { _durations.Pause(); _timer.Start(); } else { _durations.Resume(); if (_step == 0) _timer.Stop(); }
    }

    private void Tick()
    {
        if (_step != 0)
        {
            if (_clock.ElapsedMilliseconds < 250) return; // hold for a moment before it runs
            GoTo(_frame + _step);
            return;
        }
        int frame = _playedFrom + (int)(_clock.Elapsed.TotalSeconds * 60);
        _frame = Math.Min(frame, Dummy.Video.FrameCount - 1);
        _bar.SetFrame(_frame);
        _picture.Text = $"fake picture {_frame}";
        if (_frame == Dummy.Video.FrameCount - 1) Play(false);
    }

    private void Notify(Notice notice) => _top.Notices.Show(notice);

    private void ShowInWindow(Notice notice)
    {
        _noticeWindow ??= new NoticeWindow { Owner = this };
        var corner = _video.PointToScreen(new Point(0, 0));
        var end = _video.PointToScreen(new Point(_video.ActualWidth, _video.ActualHeight));
        _noticeWindow.Show(notice, new Int32Rect((int)corner.X, (int)corner.Y, (int)(end.X - corner.X), (int)(end.Y - corner.Y)));
    }

    private void ShowSideMenu(bool shown)
    {
        _side.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        _settings.Update(s => s with { SideMenuShown = shown });
    }
}
