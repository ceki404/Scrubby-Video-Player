using System.Windows;
using FramePlayer.Core;
using FramePlayer.Engine;

namespace FramePlayer.Ui;

/// The settings window, and what the settings change in this window and in the player: everything at once (SPEC V10).
sealed partial class MainWindow
{
    readonly PlayerPerformance _performance;
    SettingsWindow? _settingsWindow;
    AppSettings _applied;  // the settings this window and the player follow now
    bool _testing;         // the buffer test drives the player: the user's keys and mouse stay away from the video
    bool _closeWanted;     // this window closes once the settings window's question about unsaved keys is answered

    internal SettingsWindow? OpenSettingsWindow => _settingsWindow;
    internal PlayerPerformance Performance => _performance;

    void ConnectSettings()
    {
        _settings.Changed += (_, _) => { if (Dispatcher.CheckAccess()) OnSettingsChanged(); else Dispatcher.BeginInvoke(OnSettingsChanged); };
        _player.DisplayChanged += ShowMonitor;
        FollowSettings(null, _applied);
    }

    void OnSettingsChanged()
    {
        if (_closed) return;
        AppSettings before = _applied;
        _applied = _settings.Current;
        FollowSettings(before, _applied);
    }

    /// <param name="before">Null at the start: everything is set.</param>
    void FollowSettings(AppSettings? before, AppSettings now)
    {
        Theme.Apply(now.Theme == AppTheme.Light ? ThemeKind.Light : ThemeKind.Dark, SettingsText.AccentKey(now.Accent)); // every open window follows
        if (before?.Bar != now.Bar)
        {
            _bar.Parts = now.Bar;
            _scrubbing = now.Bar.FrameScrubbing && !_testing;
            if (!_scrubbing) ReleaseSteps();
            // Frame scrubbing off: only the small buffer playback needs. (At the start "on" changes nothing: a test may have asked for the small one.)
            if (before != null || !now.Bar.FrameScrubbing) _player.SmallBuffer = !now.Bar.FrameScrubbing;
            if (before?.Bar.PanAndZoom != now.Bar.PanAndZoom)
            {
                _player.PanZoomEnabled = now.Bar.PanAndZoom; // off: back to the whole picture
                _smart.Forget();
            }
            if (!now.Bar.ClipOptions && _loop.IsSet) SetLoop(LoopRange.None(_loop.FrameCount)); // a set range is dropped
        }
        _smart.Enabled = now.SmartReset;
        if (before?.ViewInHdr != now.ViewInHdr) _player.ViewInHdr = now.ViewInHdr;
        if (before?.Repeat != now.Repeat)
        {
            _bar.Repeat = now.Repeat;
            _player.RepeatVideo = now.Repeat == RepeatMode.One; // goes round without a gap
        }
        if (before != null && before.BufferGb != now.BufferGb)
            _player.SetBuffer(now.BufferGb is { } gb ? (long)(gb * BufferPlan.Gb) : _player.BufferLimits.Default);
        if (before == null || (before.BarSize, before.ReadoutsFollowBar, before.TimelineLabel) != (now.BarSize, now.ReadoutsFollowBar, now.TimelineLabel)) ShowBarSizes();
        if (before?.WorkspacesOn != now.WorkspacesOn) ShowWorkspaces();
        if (before?.Tags != now.Tags) _side.Tags = _moreMenu.Tags = now.Tags;
        ShowNeighbours();
        ShowViewState();
    }

    /// The bar's height changes with these, and the video's place with it: not while a step key is held.
    void ShowBarSizes()
    {
        if (Motion.PutOff(ShowBarSizes)) return;
        (_bar.BarSize, _bar.ReadoutsFollowBar, _bar.TimelineLabel) = (_applied.BarSize, _applied.ReadoutsFollowBar, _applied.TimelineLabel);
    }

    void OpenSettings()
    {
        ReleaseSteps();
        if (_settingsWindow != null) { _settingsWindow.Activate(); return; }
        ControlsBar preview = ControlsBar.CreatePreview(); // the real bar as a picture, for Control bar setup
        var window = _settingsWindow = new SettingsWindow(_settings, _keys, folder => ChooseFolder(folder), folder => ShowFolder(folder), _performance, _workspaces)
            { Owner = this, BarPreviewElement = preview, MonitorHdr = MonitorNow() };
        window.BarPreviewChanged += (_, _) => preview.ShowPreview(window.BarPreview);
        preview.ShowPreview(window.BarPreview);
        window.Closed += (_, _) =>
        {
            _settingsWindow = null;
            if (_closeWanted) { _closeWanted = false; Close(); }
            else _home.Focus();
        };
        window.Show();
    }

    /// "This monitor" in Settings: what the monitor this window is on does with HDR.
    MonitorHdr MonitorNow() => _player.Display is not { } display ? MonitorHdr.None : display.Hdr ? MonitorHdr.On : display.CanHdr ? MonitorHdr.Off : MonitorHdr.None;

    void ShowMonitor()
    {
        if (_settingsWindow != null) _settingsWindow.MonitorHdr = MonitorNow();
    }

    /// This window is to close while the settings window has key changes that are not saved: the settings window asks
    /// its question (DESIGN.md 6.10; a question cannot lie over the video), and after Save or Discard both close.
    bool AsksAboutKeys()
    {
        if (_settingsWindow is not { HasUnsavedKeys: true } window) return false;
        window.Close(); // does not close: asks
        if (_settingsWindow == null || window.OpenQuestion is not { } question) return _settingsWindow != null;
        _closeWanted = true;
        question.Unloaded += (_, _) =>
        {
            if (!_closeWanted || _settingsWindow == null) return;
            _closeWanted = false; // "Keep editing": this window stays too
            // Saved or discarded, but the question had been asked for a change of section: only the section changed.
            if (!window.HasUnsavedKeys) Dispatcher.BeginInvoke(Close);
        };
        return true;
    }

    /// While the buffer test runs it steps and scrubs the open video itself: keys and mouse do nothing for the video
    /// here. (Opening another video still works, and ends the test.)
    void KeepInputAway(bool away)
    {
        if (_closed) return;
        _testing = away;
        _scrubbing = !away && _applied.Bar.FrameScrubbing;
        ((UIElement)Content).IsHitTestVisible = !away;
        _video.IsEnabled = !away;
        if (!away) return;
        ReleaseSteps();
        _bar.Timeline.CancelDrag();
        _bar.Readout.CloseJumpBox();
        _more.Close();
    }
}
