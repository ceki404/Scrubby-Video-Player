using FramePlayer.Engine;

namespace FramePlayer.Ui;

/// The open video's subtitles as the "…" menu and the subtitle keys see them (SPEC V6). Shown = switched on and a
/// track chosen: every video starts without a track, so subtitles are off until they are switched on for it, or at
/// once with the setting "Show subtitles when a video has them".
sealed class PlayerSubtitles : ISubtitleSource
{
    readonly Player _player;
    readonly Func<bool> _showByDefault;
    IReadOnlyList<SubtitleTrack> _tracks = [];
    string? _startedFor; // the video whose subtitles got their start (the setting) already

    public PlayerSubtitles(Player player, Func<bool> showByDefault)
    {
        (_player, _showByDefault) = (player, showByDefault);
        player.SubtitlesChanged += OnPlayerChanged;
    }

    public IReadOnlyList<SubtitleChoice> Tracks { get; private set; } = [];
    public int SelectedTrack => (_player.SelectedSubtitles ?? _player.DefaultSubtitles) is { } track ? IndexOf(track) : -1;
    public bool IsOn => _player.SubtitlesOn && _player.SelectedSubtitles != null;
    public int DelayMs => _player.SubtitleDelayMs;
    public event EventHandler? Changed;

    /// A video is being opened: it gets the start again, also when it is the same file as before.
    public void Forget() => _startedFor = null;

    public void SetOn(bool on)
    {
        if (on && _player.SelectedSubtitles == null)
        {
            if (_player.DefaultSubtitles is not { } first) return; // nothing to show
            _player.SelectSubtitles(first);
        }
        _player.SubtitlesOn = on;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SelectTrack(int index)
    {
        if (index < 0 || index >= _tracks.Count || !_tracks[index].Supported) return;
        _player.SelectSubtitles(_tracks[index]);
        _player.SubtitlesOn = true;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void SetDelay(int ms)
    {
        _player.SubtitleDelayMs = ms;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    void OnPlayerChanged()
    {
        _tracks = _player.SubtitleTracks;
        Tracks = [.. _tracks.Select(t => new SubtitleChoice(NameOf(t), t.Supported))];
        if (_player.SubtitlesListed && _player.Index?.Path is { } video && video != _startedFor)
        {
            _startedFor = video;
            if (_showByDefault() && _player.DefaultSubtitles is { } first)
            {
                _player.SelectSubtitles(first);
                _player.SubtitlesOn = true;
            }
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    int IndexOf(SubtitleTrack track)
    {
        for (int i = 0; i < _tracks.Count; i++) if (_tracks[i] == track) return i;
        return -1;
    }

    /// DESIGN.md 5.2: "English", "English · Commentary", "Track 2"; a file next to the video "English · SRT file".
    static string NameOf(SubtitleTrack track)
    {
        if (track.External) return $"{SubtitleReader.LanguageName(track.Language) ?? "Subtitle file"} · {track.Codec.ToUpperInvariant()} file";
        string tail = " - " + track.Title;
        return track.Title != null && track.Name.EndsWith(tail, StringComparison.Ordinal) ? $"{track.Name[..^tail.Length]} · {track.Title}" : track.Name;
    }
}
