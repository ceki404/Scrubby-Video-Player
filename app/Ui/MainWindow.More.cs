using System.Windows.Input;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// The "…" menu (SPEC V7) and the subtitle keys (SPEC V6).
sealed partial class MainWindow
{
    readonly MoreMenu _moreMenu = new();
    readonly MorePopup _more;
    readonly PlayerSubtitles _subtitles;
    bool _moreOpen; // the menu is showing: it gets its keys first (DESIGN.md 5.5)
    bool _subtitlesWanted; // the Subtitles key came before the video's tracks were listed

    internal MoreMenu MoreMenu => _moreMenu;
    internal MorePopup More => _more;

    void ConnectMore()
    {
        (_moreMenu.Playlists, _moreMenu.TagStore, _moreMenu.Subtitles) = (_playlists, _tags, _subtitles);
        _subtitles.Changed += (_, _) =>
        {
            if (!_subtitlesWanted || !_player.SubtitlesListed) return;
            _subtitlesWanted = false;
            if (_subtitles.IsOn) Notify(Notice.Subtitles(true)); else SwitchSubtitles(); // on already: the setting shows them by itself
        };
        // Enter with the ring on the button opens it for the keyboard; a click leaves the focus on the video.
        _bar.MoreClicked += (_, _) => _more.Toggle(_bar.MoreButton, _bar, Math.Max(_home.ActualHeight - 16, 0),
            byKeyboard: _bar.MoreButton.IsKeyboardFocused && InputManager.Current.MostRecentInputDevice is KeyboardDevice);
        _more.Opened += (_, _) => _moreOpen = _bar.IsMoreOpen = true;
        _more.Closed += (_, _) =>
        {
            _moreOpen = _bar.IsMoreOpen = false;
            if (!_more.OpenedByKeyboard && IsActive) _home.Focus();
        };
        _moreMenu.SetUpTagsRequested += (_, _) =>
        {
            OpenSettings();
            _settingsWindow!.OpenResult(SettingsIndex.Line(SettingId.TagList));
        };
    }

    /// The Subtitles key. Right after opening, while the tracks are still being listed, it counts once they are.
    void SwitchSubtitles()
    {
        if (!_player.SubtitlesListed) { _subtitlesWanted = !_subtitlesWanted; return; }
        if (!_subtitles.IsOn && _player.DefaultSubtitles == null) { Notify(Notice.NoSubtitles()); return; }
        _subtitles.SetOn(!_subtitles.IsOn);
        Notify(Notice.Subtitles(_subtitles.IsOn));
    }

    /// The keys Subtitles earlier and later: 50 ms a press. Nothing while no subtitles are shown.
    void MoveSubtitles(int direction)
    {
        if (!_subtitles.IsOn) return;
        _subtitles.SetDelay(_subtitles.DelayMs + direction * MoreMenu.DelayStepMs);
        Notify(Notice.SubtitleDelay(_subtitles.DelayMs));
    }
}
