namespace FramePlayer.Engine;

/// Subtitles. They are drawn by the engine into the video area, bottom centre, for the frame on screen:
/// while playing and while stepping. See Subtitles.cs for how that stays out of the way of a step.
public sealed partial class Player
{
    readonly Subtitles _subs;

    /// The track list of the open video, the chosen track or SubtitleState has changed. Raised once for
    /// every opened video when its tracks have been listed (which happens in the background, shortly
    /// after FileOpened), also when there are none.
    public event Action? SubtitlesChanged;

    /// Text and picture tracks inside the open video, then the subtitle files next to it. Tracks with
    /// Supported = false (picture subtitles) cannot be selected.
    public IReadOnlyList<SubtitleTrack> SubtitleTracks => _subs.Tracks;

    /// Whether the open video's tracks have been listed yet. From then on DefaultSubtitles is final.
    public bool SubtitlesListed => _subs.Listed;

    /// The track being shown, or null. Every newly opened video starts with none.
    public SubtitleTrack? SelectedSubtitles => _subs.Selected;

    /// The track to choose for "show subtitles when a video has them": a subtitle file next to the
    /// video first, else the first text track inside it. Null if there is none.
    public SubtitleTrack? DefaultSubtitles => _subs.Default;

    /// Loading while the chosen track is still being read (what has been read shows already).
    public SubtitleLoadState SubtitleState => _subs.State;

    /// Show this track; null = none. Returns at once.
    public void SelectSubtitles(SubtitleTrack? track) => _subs.Select(track);

    /// Add a subtitle file from anywhere to the open video's track list ("Open subtitle file"). Returns
    /// its track, to be passed to SelectSubtitles; null if no video is open.
    public SubtitleTrack? AddSubtitleFile(string path) => _subs.AddFile(path);

    /// Whether the chosen track is drawn. Kept from file to file.
    public bool SubtitlesOn
    {
        get => _subs.On;
        set => _subs.On = value;
    }

    /// Positive = subtitles appear later. Back to 0 with every opened video.
    public int SubtitleDelayMs
    {
        get => (int)(_subs.DelayUs / 1000);
        set => _subs.DelayUs = value * 1000L;
    }

    internal Subtitles Subtitles => _subs;

    /// Render thread: the subtitle picture for this frame of the open file in a video area of this size. Never waits.
    SubtitlePicture? SubtitleFor(Media? media, int frame, int width, int height) =>
        media == null || frame < 0 || frame >= media.Index.Count ? null
        : _subs.At(Microseconds(media.Index.TimeOf(frame)), Microseconds(media.Index.TimeOf(0)), width, height);

    static long Microseconds(double seconds) => (long)Math.Round(seconds * 1e6);

    /// From the subtitle thread: the subtitle for the frame on screen is ready, or must go.
    void RedrawSubtitles()
    {
        lock (_gate)
        {
            if (_onScreen < 0) return; // nothing to draw it on
            _redraw = true;
            Monitor.Pulse(_gate);
        }
    }

    /// Testing: draw the window's picture again and read back exactly what goes to the screen (see Renderer.ReadWindowRgba).
    internal Task<(int Width, int Height, float[] Rgba, float SdrWhite)?> ReadWindowRgba()
    {
        var done = new TaskCompletionSource<(int, int, float[], float)?>(TaskCreationOptions.RunContinuationsAsynchronously);
        OnRenderThread(() =>
        {
            try
            {
                if (_texture == null) { done.SetResult(null); return; }
                Media media; View view; Sizes sizes;
                lock (_gate) (media, view, sizes) = (_media!, _view, Sizes());
                _renderer.Resize(sizes.WindowW, sizes.WindowH);
                _renderer.Draw(_textureFrom, _texture, media.Index, view.Place(sizes));
                _renderer.DrawSubtitle(SubtitleFor(media, _onScreen, sizes.WindowW, sizes.WindowH));
                var read = _renderer.ReadWindowRgba();
                _renderer.Present();
                done.SetResult(read);
            }
            catch (Exception e) { done.SetException(e); }
        });
        return done.Task;
    }
}
