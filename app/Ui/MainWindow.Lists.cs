using System.Windows.Threading;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// The list a video is played from (SPEC V4): previous and next, repeat, and what happens at the end of a video.
sealed partial class MainWindow
{
    PlaySource _source = PlaySource.Folder;

    void ConnectLists()
    {
        AppSettings saved = _settings.Current;
        (_side.Tab, _side.OpenPlaylists) = (saved.SideMenuTab, saved.OpenPlaylists);
        _side.TabChosen += (_, _) => _settings.Update(s => s with { SideMenuTab = _side.Tab });
        _side.OpenPlaylistsChanged += (_, _) => _settings.Update(s => s with { OpenPlaylists = [.. _side.OpenPlaylists] });
        _side.OpenRequested += (_, request) => Open(request.Path, request.Source);
        _side.PlaySourceChosen += (_, source) => PlayFrom(source);

        _bar.RepeatClicked += (_, _) => Run(PlayerAction.Repeat);
        _bar.PreviousClicked += (_, _) => Run(PlayerAction.PreviousVideo);
        _bar.NextClicked += (_, _) => Run(PlayerAction.NextVideo);
        _player.Ended += OnEnded;
        // The lists may change on other threads. After waiting input.
        _folder.Changed += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, ShowNeighbours);
        _shelf.Changed += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, ShowNeighbours);
        _playlists.Changed += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, ShowNeighbours);
    }

    /// The open video is played from this list from now on.
    void PlayFrom(PlaySource source)
    {
        _source = source;
        _side.Playing = source;
        ShowNeighbours();
    }

    /// The videos of the list being played, in the order shown.
    IReadOnlyList<string> PlayList() => _source.Kind switch
    {
        PlaySourceKind.Liked => PlayOrder.Paths(_shelf.Items),
        PlaySourceKind.Playlist => _playlists.Find(_source.PlaylistId!) is { } list ? PlayOrder.Paths(list.Videos) : [],
        _ => [.. _folder.Items.Select(v => v.Path)],
    };

    /// Previous and Next are greyed out at the ends of the list, unless the whole list repeats.
    void ShowNeighbours()
    {
        if (_closed) return;
        IReadOnlyList<string> list = _open == null ? [] : PlayList();
        RepeatMode repeat = _applied.Repeat;
        bool previous = PlayOrder.Previous(list, _open, repeat) != null, next = PlayOrder.Next(list, _open, repeat) != null;
        if (_bar.CanGoPrevious != previous) _bar.CanGoPrevious = previous;
        if (_bar.CanGoNext != next) _bar.CanGoNext = next;
    }

    /// Previous or Next: the neighbour in the list being played opens and keeps the play state.
    void OpenNeighbour(int direction)
    {
        if ((_open ?? _opening) is not { } current) return;
        IReadOnlyList<string> list = PlayList();
        string? to = direction < 0 ? PlayOrder.Previous(list, current, _applied.Repeat) : PlayOrder.Next(list, current, _applied.Repeat);
        if (to != null) Open(to, _source, _player.IsPlaying || _playWhenOpen);
    }

    /// The Repeat button or key: off, one video, the whole list.
    void ChangeRepeat(bool byKey)
    {
        _settings.Update(s => s with { Repeat = s.Repeat.Next() }); // the settings show it on the button and tell the player
        if (byKey) Notify(Notice.Repeat(_applied.Repeat));
    }

    /// Playback reached the last frame and stopped there. (Repeating one video never gets here: the player goes round by itself.)
    void OnEnded()
    {
        if (_open == null) return;
        VideoEnd end = PlayOrder.AtEnd(PlayList(), _open, _applied.Repeat);
        if (end.Action == EndAction.OpenNext) Open(end.Next!, _source, play: true);
        else if (end.Action == EndAction.Restart) _player.Play(); // from the first frame
    }
}
