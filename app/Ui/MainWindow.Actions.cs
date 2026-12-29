using System.Diagnostics;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using FramePlayer.Core;
using FramePlayer.Engine;

namespace FramePlayer.Ui;

/// Keys and commands.
sealed partial class MainWindow
{
    readonly SmartReset _smart = new();
    ViewTouches _touches;  // the user's zooming, panning and rotating that smart reset has been told of
    NoticeWindow? _noticeWindow;
    Notice? _laterNotice; // came in fullscreen while a step key was held
    long _steppedAt;      // when a step key last went down
    readonly DispatcherTimer _afterStepping = new() { Interval = TimeSpan.FromMilliseconds(250) };
    bool _tidyMemory;     // a video has been opened: .NET's memory is to be cleaned up at the next rest
    bool _barForJump;     // the controls bar is in clean fullscreen only for the jump box
    bool _scrubbing = true; // the setting "Frame scrubbing": off, the step keys do nothing

    const double ProgressAfterStep = 1.5; // seconds

    internal NoticeWindow? FullscreenNotice => _noticeWindow;
    /// Test hook: a step key has been handed to the player.
    internal Action? StepHandedOver;
    /// For the app test: how long the last clean-up of .NET's memory at rest took; null before the first.
    internal TimeSpan? MemoryTidied;

    void OnKey(KeyEventArgs e)
    {
        long now = Stopwatch.GetTimestamp();
        IInputElement? focus = Keyboard.FocusedElement;
        bool typing = IsTyping(focus);
        // Only while the menu is open: its keys come first, except those that step (they may be Up, Down, Home or End).
        if (_moreOpen && !typing && !_router.IsStepKey(e) && _moreMenu.HandleKey(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers)) { e.Handled = true; return; }
        if (!ReferenceEquals(focus, _home) && !typing && IsOwnKey(focus, e)) return;
        KeyRoute route = _router.KeyDown(e, new KeySituation(InputManager.Current.IsInMenuMode, typing, _bar.Timeline.IsDragging, _fullscreen));
        e.Handled = route.Handled;
        Follow(route, now);
        // Esc with nothing else to do takes the ring off a control (DESIGN.md 13.1, rule 4).
        if (route.Kind == KeyRouteKind.LeaveToFocused && e.Key == Key.Escape && !typing && !ReferenceEquals(focus, _home) && !e.IsRepeat) e.Handled = _home.Focus();
    }

    /// A text field is being typed in (jump box, playlist name, rename): it gets every key.
    static bool IsTyping(IInputElement? focus) => focus is TextBoxBase;

    /// DESIGN.md 13.1, rule 7: a control that was reached with Tab keeps its own keys; all others stay the player's.
    bool IsOwnKey(IInputElement? focus, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return false;
        Key key = e.Key;
        if (focus is VideoRow)
            return key is Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown or Key.Enter or Key.Delete or Key.Apps
                || key is Key.Left or Key.Right or Key.F2 && _side.PlaylistsList.IsKeyboardFocusWithin;
        if (ReferenceEquals(focus, _bar.Timeline)) return key is Key.Home or Key.End or Key.PageUp or Key.PageDown;
        if (ReferenceEquals(focus, _bar.Volume.Slider)) return key is Key.Home or Key.End;
        if (focus is ButtonBase) return key == Key.Enter || key is Key.Left or Key.Right && _side.TabStrip.IsKeyboardFocusWithin;
        return false;
    }

    void Follow(KeyRoute route, long eventTime = 0)
    {
        switch (route.Kind)
        {
            case KeyRouteKind.StepDown:
                if (!_scrubbing) { _router.ReleaseHeld(); break; }
                _player.HoldStep(route.Direction, route.Fast, eventTime); // first of all: nothing below may delay it
                StepHandedOver?.Invoke();
                _steppedAt = eventTime;
                Motion.StepKeyHeld = true;
                Tip.CloseOpen();
                if (_noticeWindow is { IsVisible: true }) _noticeWindow.CloseNow();
                if (_moreOpen) _more.Close();
                RestDurations();
                break;
            case KeyRouteKind.StepSpeed: _player.SetScrub(route.Fast); break;
            case KeyRouteKind.StepUp: StopStepping(route.Direction); break;
            case KeyRouteKind.RunAction: Run(route.Action!.Value, byKey: true); break;
            case KeyRouteKind.CancelDrag: _bar.Timeline.CancelDrag(); break;
            case KeyRouteKind.LeaveFullscreen: SetFullscreen(false); break;
        }
    }

    /// The step key counts as released: the keyboard belongs to something else now.
    void ReleaseSteps() => Follow(_router.ReleaseHeld());

    void StopStepping(int direction)
    {
        _player.ReleaseStep(direction);
        _afterStepping.Stop();
        _afterStepping.Start();
    }

    /// No step key has gone down for a quarter of a second after the last one came up: what waited for the stepping
    /// goes on (list updates, notices, animations, reading durations). Not at the release itself: when the key is
    /// tapped, that work would run in the gap before the next press and make it wait.
    void AfterStepping()
    {
        _afterStepping.Stop();
        if (_closed || _router.IsStepKeyHeld) return; // held again: its release starts the wait anew
        Motion.StepKeyHeld = false;
        RestDurations();
        if (_laterNotice is { } notice) { _laterNotice = null; Notify(notice); }
        if (_tidyMemory && !_player.IsPlaying) TidyMemory();
    }

    /// .NET's first clean-ups after a start or an opening have to go through all that was made for it, and stop every
    /// thread for up to 7 ms; left to .NET, one comes in the middle of stepping. Done now, those that follow take a
    /// fraction of that. Twice: what survives two clean-ups is left alone by the ordinary ones from then on.
    void TidyMemory()
    {
        long start = Stopwatch.GetTimestamp();
        _tidyMemory = false;
        GC.Collect(1);
        GC.Collect(1);
        MemoryTidied = Stopwatch.GetElapsedTime(start);
    }

    /// Reading durations uses the disk; it waits while a video plays or is stepped.
    void RestDurations()
    {
        if (Motion.StepKeyHeld || _player.IsPlaying) _durations.Pause(); else _durations.Resume();
    }

    /// <param name="byKey">By its key, not by a click on its button: only then a notice says what changed (DESIGN.md 3.x, notices).</param>
    internal void Run(PlayerAction action, bool byKey = false)
    {
        if (_testing || !_applied.Bar.Allows(action)) return; // the buffer test has the player, or the action's part of the bar is switched off
        bool video = _open != null;
        switch (action)
        {
            case PlayerAction.PlayPause when video: if (_player.IsPlaying) _player.Pause(); else _player.Play(); break;
            case PlayerAction.SkipBack when video: _player.Skip(-_applied.SkipBackSeconds); break;
            case PlayerAction.SkipForward when video: _player.Skip(_applied.SkipForwardSeconds); break;
            case PlayerAction.PreviousVideo: OpenNeighbour(-1); break;
            case PlayerAction.NextVideo: OpenNeighbour(1); break;
            case PlayerAction.Repeat: ChangeRepeat(byKey); break;
            case PlayerAction.JumpToPosition when video: OpenJumpBox(); break;
            case PlayerAction.Mute: _bar.Volume.ToggleMute(); break;
            case PlayerAction.VolumeUp: _bar.Volume.Step(1); break;
            case PlayerAction.VolumeDown: _bar.Volume.Step(-1); break;
            case PlayerAction.Subtitles when video: SwitchSubtitles(); break;
            case PlayerAction.SubtitlesEarlier when video: MoveSubtitles(-1); break;
            case PlayerAction.SubtitlesLater when video: MoveSubtitles(1); break;
            case PlayerAction.Rotate: _player.RotateCw(); break;
            case PlayerAction.ResetPan when video: Reset(ResetKind.Pan); break;
            case PlayerAction.ResetZoom when video: Reset(ResetKind.Zoom); break;
            case PlayerAction.ResetPanAndZoom when video: Reset(ResetKind.PanAndZoom); break;
            case PlayerAction.ResetAll when video: Reset(ResetKind.All); break;
            case PlayerAction.Fullscreen: SetFullscreen(!_fullscreen); break;
            case PlayerAction.ShowControlsInFullscreen when _fullscreen:
                _settings.Update(s => s with { FullscreenControls = !s.FullscreenControls });
                _noticeWindow?.CloseNow();
                ShowParts();
                break;
            case PlayerAction.SideMenu when !_fullscreen && !_tooNarrow:
                _settings.Update(s => s with { SideMenuShown = !s.SideMenuShown });
                ShowParts();
                break;
            case PlayerAction.Open: if (ChooseVideo(_folder.Folder) is { } path) Open(path); break;
            case PlayerAction.SaveFrame when video: SaveFrame(); break;
            case PlayerAction.Like when video:
                if (_shelf.Toggle(_open!, _durations.Get(_open!))) _bar.ShowLiked(); else _bar.IsLiked = false;
                break;
            case PlayerAction.LoopRange when video: SwitchLoop(byKey); break;
            case PlayerAction.LoopStart when video: SetLoopEnd(start: true); break;
            case PlayerAction.LoopEnd when video: SetLoopEnd(start: false); break;
            case PlayerAction.SaveClip when video: SaveClip(byKey); break;
            case PlayerAction.Settings: OpenSettings(); break;
        }
    }

    void OpenJumpBox()
    {
        if (_bar.Visibility != Visibility.Visible)
        {
            _barForJump = true;
            ShowParts();
            UpdateLayout();
        }
        _bar.OpenJumpBox();
    }

    // ---- the view: reset keys with smart reset (SPEC V12) ----

    /// A reset key or button. With smart reset on, a second press brings back the view from before the first.
    void Reset(ResetKind kind)
    {
        SeeTouches();
        View now = _player.View;
        ViewState next = _smart.Press(kind, new ViewState(now.Scale, now.PanX, now.PanY, now.Rotation)).View;
        _player.SetView(new View(next.Scale, next.PanX, next.PanY, next.Rotation));
        ShowViewState(); // what the key remembers has changed, even where the view has not
    }

    /// Tells smart reset what the user has zoomed, panned or rotated since it was last told.
    void SeeTouches()
    {
        ViewTouches now = _player.ViewTouches;
        ViewParts parts = (now.Zoom != _touches.Zoom ? ViewParts.Zoom : 0) | (now.Pan != _touches.Pan ? ViewParts.Pan : 0)
            | (now.Rotation != _touches.Rotation ? ViewParts.Rotation : 0);
        _touches = now;
        if (parts != 0) _smart.UserChanged(parts);
    }

    /// The reset buttons are greyed out while there is nothing to reset and nothing to bring back.
    void ShowViewState()
    {
        SeeTouches();
        bool pan = !_player.IsPanReset || _smart.Remembers(ResetKind.Pan), zoom = !_player.IsZoomReset || _smart.Remembers(ResetKind.Zoom);
        if (_bar.CanResetPan != pan) _bar.CanResetPan = pan;
        if (_bar.CanResetZoom != zoom) _bar.CanResetZoom = zoom;
    }

    // ---- notices ----

    void Notify(Notice notice)
    {
        if (!_fullscreen) _top.Notices.Show(notice);
        else if (Motion.StepKeyHeld) _laterNotice = notice; // its window must not cost a step
        else
        {
            _noticeWindow ??= new NoticeWindow { Owner = this };
            _noticeWindow.Show(notice, VideoArea());
        }
    }

    /// The progress notice of a clip being saved (null takes it away): under every other notice, until the clip is done.
    void NotifyProgress(Notice? notice)
    {
        if (notice == null) { _top.Notices.ShowBase(null); _noticeWindow?.ShowBase(null, VideoArea()); }
        else if (!_fullscreen) _top.Notices.ShowBase(notice);
        // Its window must not cost a step: a step key closes it, and it comes back when the stepping has stopped for a while.
        else if (!Motion.StepKeyHeld && Stopwatch.GetElapsedTime(_steppedAt).TotalSeconds > ProgressAfterStep) (_noticeWindow ??= new NoticeWindow { Owner = this }).ShowBase(notice, VideoArea());
    }

    Int32Rect VideoArea()
    {
        Point corner = _home.PointToScreen(new Point(0, 0)), end = _home.PointToScreen(new Point(_home.ActualWidth, _home.ActualHeight));
        return new Int32Rect((int)corner.X, (int)corner.Y, (int)(end.X - corner.X), (int)(end.Y - corner.Y));
    }
}
