using System.Diagnostics;

namespace FramePlayer.Engine;

/// Playback that goes round: RepeatVideo (after the last frame comes the first) and the loop range (after its
/// end frame comes its start frame). The sound goes round by itself, without a gap (Sound.SetWraps), and the
/// picture follows its clock.
///
/// For the picture to follow without a pause, the frames after the turn must be decoded before it comes. A
/// range that fits into the frame cache simply stays in it. For a longer one a second, small cache ("spare")
/// is sent to the frame the turn leads to; at the turn the frames come from there, and the main cache takes
/// over again at the next keyframe, which it can have ready in time. Stepping is not concerned: frames come from
/// the spare only while playing, and for the moment after a pause that the main cache needs to arrive.
public sealed partial class Player
{
    // guarded by _gate
    int _loopStart = -1, _loopEnd = -1; // -1: no range
    bool _repeat;
    bool _spareMaking, _closing;
    Task _spareWork = Task.CompletedTask; // making and disposing spares, one after the other

    // render thread only (Advance and its helpers run on it, under _gate)
    int _laps;                      // turns of the sound clock that the picture has followed
    int _turnFrame = -1;            // the frame _target was set to because the sound went round
    bool _onSpare;                  // frames are coming from the spare cache
    int _spareAim = -1;             // the frame the spare was last sent to
    int _mainAim = -1;              // while on the spare: the frame the main cache was sent to; -1 none yet
    bool _mainFollows;              // while paused on the spare: the main cache has been sent to the current frame
    Media? _spareBroken;            // the file whose spare has died
    FrameCache? _textureFrom, _beforeFrom; // the caches _texture and the renderer's DrawnBefore belong to

    /// Tests: turns the picture followed without a pause (and how many of those with frames from the spare), and
    /// turns at which the sound had to stop until the frame was decoded.
    internal int TurnsFollowed, TurnsFromSpare, TurnsWaitedFor;

    /// Tests: where things stand, for the report of a test that got stuck.
    internal string LoopState
    {
        get
        {
            lock (_gate)
            {
                if (_media is not { } m) return "no file";
                double time = m.Sound.Time(Stopwatch.GetTimestamp(), out bool running, out int laps, out double lapFrom);
                return $"target {_target}, on screen {_onScreen}, playing {_playing}, waiting {_waiting}, sound started {_soundStarted}, clock {time:F3} s {(running ? "running" : "standing")}, laps {laps} (picture {_laps}), last turn to {lapFrom:F3} s; " +
                    $"main [{m.Cache.Window.Lo}..{m.Cache.Window.Hi}], spare {(m.Spare is { } s ? $"[{s.Window.Lo}..{s.Window.Hi}] aimed at {_spareAim}" : _spareMaking ? "being made" : "none")}{(_spareBroken == m ? " (broken)" : "")}, on spare {_onSpare}, main aimed at {_mainAim}; " +
                    $"turns followed {TurnsFollowed} (spare {TurnsFromSpare}), waited for {TurnsWaitedFor}; wraps {string.Join(" ", Wraps().Select(w => $"{w.At:F3}->{w.To:F3}"))}";
            }
        }
    }

    /// The loop range has changed (also: dropped because another file was opened).
    public event Action? LoopRangeChanged;

    /// After the last frame playback carries on with the first instead of stopping. Kept from file to file.
    public bool RepeatVideo
    {
        get { lock (_gate) return _repeat; }
        set { lock (_gate) { if (_repeat == value) return; _repeat = value; TurnsChanged(); } }
    }

    /// First and last frame of the loop range, or null. While it is set, playback that reaches the last frame
    /// carries on with the first. Nothing else is limited by it: stepping, scrubbing, jumping and skipping go
    /// anywhere, and playback started behind the range runs on to the end of the video.
    public (int Start, int End)? LoopRange { get { lock (_gate) return _loopStart < 0 ? null : (_loopStart, _loopEnd); } }

    /// Set the loop range. start is kept inside the video, end between start and the last frame.
    public void SetLoopRange(int start, int end)
    {
        lock (_gate)
        {
            if (_media == null) return;
            int last = _media.Index.Count - 1;
            start = Math.Clamp(start, 0, last);
            end = Math.Clamp(end, start, last);
            if ((start, end) == (_loopStart, _loopEnd)) return;
            (_loopStart, _loopEnd) = (start, end);
            _post(() => LoopRangeChanged?.Invoke());
            TurnsChanged();
        }
    }

    public void ClearLoopRange()
    {
        lock (_gate)
        {
            if (_loopStart < 0) return;
            _loopStart = _loopEnd = -1;
            _post(() => LoopRangeChanged?.Invoke());
            TurnsChanged();
        }
    }

    /// Called under _gate.
    void TurnsChanged()
    {
        if (_media == null) return;
        // Sound that is already decoded ahead may not fit any more: then it starts afresh from the frame on screen.
        if (_playing && _soundStarted && !_media.Sound.SetWraps(Wraps())) { _media.Sound.Stop(); _soundStarted = false; }
        OnRenderThread(DropSpare);
    }

    /// Called under _gate: where the sound goes round, for Sound.SetWraps.
    (double At, double To)[] Wraps()
    {
        VideoIndex index = _media!.Index;
        int last = index.Count - 1;
        double end = index.TimeOf(last) + (index.Fps > 0 ? 1 / index.Fps : 0);
        var wraps = new List<(double, double)>(2);
        if (_loopStart >= 0) wraps.Add((_loopEnd < last ? index.TimeOf(_loopEnd + 1) : end, index.TimeOf(_loopStart)));
        if (_repeat && last > 0) wraps.Add((end, index.TimeOf(0)));
        return [.. wraps];
    }

    /// Called under _gate: the frame after which playback from this frame goes round, or -1 if it runs to the end and stops.
    int LastBeforeTurn(int frame) => _loopStart >= 0 && frame <= _loopEnd ? _loopEnd : _repeat && _media!.Index.Count > 1 ? _media.Index.Count - 1 : -1;

    /// ... and the frame it carries on with then.
    int FirstAfterTurn(int frame) => _loopStart >= 0 && frame <= _loopEnd ? _loopStart : 0;

    /// Called under _gate: another file is open (or none).
    void LeaveFile()
    {
        if (_loopStart >= 0) _post(() => LoopRangeChanged?.Invoke());
        (_loopStart, _loopEnd, _laps, _turnFrame) = (-1, -1, 0, -1);
        (_onSpare, _spareAim, _mainAim, _mainFollows, _textureFrom, _beforeFrom) = (false, -1, -1, false, null, null);
    }

    // ---- which cache the frames come from ----

    static bool In((int Lo, int Hi) window, int frame) => frame >= window.Lo && frame <= window.Hi;

    FrameCache? Spare(Media media) => _spareBroken == media ? null : media.Spare;

    /// The cache frames are coming from.
    FrameCache Source => _onSpare && Spare(_media!) is { } spare ? spare : _media!.Cache;

    /// Whether a frame is decoded and waiting, in either cache.
    bool Holds(int frame) => In(_media!.Cache.Window, frame) || Spare(_media) is { } spare && In(spare.Window, frame);

    /// The decoded frames playback can move on to when this one is due.
    (int Lo, int Hi) Reach(int due)
    {
        var main = _media!.Cache.Window;
        return _onSpare && !In(main, due) && Spare(_media) is { } spare ? spare.Window : main;
    }

    /// Whether the main cache keeps the first frame of a range decoded until playback has reached its last one.
    static bool Fits(FrameCache cache, VideoIndex index, int first, int last) => last - first < cache.Capacity / 2 || cache.Capacity >= index.Count;

    /// Render thread: the texture of a frame from whichever cache has it; null if it must be decoded first
    /// (FrameReady follows). from = the cache it belongs to.
    CachedTexture? Fetch(Media media, int frame, bool jump, out FrameCache from)
    {
        FrameCache main = from = media.Cache;
        bool turned = frame == _turnFrame, playing;
        _turnFrame = -1;
        if (Spare(media) is not { } spare) { _onSpare = false; return main.MoveTo(frame, jump); }
        lock (_gate) playing = _playing;

        if (!_onSpare)
        {
            // At a turn the frames may be waiting in the spare.
            if (!turned || In(main.Window, frame) || !In(spare.Window, frame)) return main.MoveTo(frame, jump);
            (_onSpare, _mainAim, _mainFollows) = (true, -1, false);
            TurnsFromSpare++;
            from = spare;
            return spare.MoveTo(frame);
        }

        // Frames are coming from the spare. The main cache takes over as soon as it has the frame wanted.
        CachedTexture? texture;
        bool there = In(main.Window, frame);
        if (jump && !turned) { (_onSpare, _spareAim) = (false, -1); return main.MoveTo(frame, true); } // the user went somewhere else
        if (there && (texture = main.MoveTo(frame)) != null) { (_onSpare, _spareAim) = (false, -1); return texture; }
        if (playing)
        {
            _mainFollows = false;
            if (_beforeFrom == spare) AimMain(media, frame); // not earlier: until then the renderer may still hold a picture of the main cache
        }
        else
        {
            // Paused in the short stretch after a turn: the main cache comes to where the user is, and until it
            // is there, steps are served from the spare.
            texture = main.MoveTo(frame, !_mainFollows && !there);
            (_mainFollows, _mainAim) = (true, -1);
            if (texture != null) { (_onSpare, _spareAim) = (false, -1); return texture; }
        }
        from = spare;
        return spare.MoveTo(frame, jump);
    }

    /// Render thread, playing from the spare: send the main cache where it can take over. Decoding from a
    /// keyframe ahead it is there at once, however slow the decoder; so that is where it goes if there is one
    /// before the next turn.
    void AimMain(Media media, int frame)
    {
        FrameCache main = media.Cache;
        VideoIndex index = media.Index;
        if (_mainAim >= frame) return; // on its way
        int turn, first, to, lead = Math.Max(4, (int)(index.Fps / 8)), last = index.Count - 1;
        lock (_gate) (turn, first) = (LastBeforeTurn(frame), FirstAfterTurn(frame));
        if (turn >= 0 && Fits(main, index, first, turn)) to = first; // the whole range fits: from now on it stays in the main cache
        else
        {
            int k = index.KeyIndexFor(frame + lead);
            int key = index.Keys[k].Frame >= frame + lead ? index.Keys[k].Frame : k + 1 < index.Keys.Length ? index.Keys[k + 1].Frame : -1;
            if (key >= 0 && key <= (turn < 0 ? last : turn))
            {
                // Only shortly before it: the two decoders share one graphics card, and until then the spare has it to itself.
                if (key - frame > Math.Max(lead * 2, (int)(index.Fps / 4))) return;
                to = key;
            }
            else to = turn >= 0 ? first : last; // no keyframe on the way: be ready where playback goes next
        }
        _mainAim = to < frame ? int.MaxValue : to;
        main.MoveTo(to, true);
    }

    /// Render thread, after a pause: bring the main cache to the frame on screen if it came from the spare.
    void SettleOnMain()
    {
        Media? media;
        int target;
        lock (_gate) (media, target) = (_media, _target);
        if (!_onSpare || media == null || _mainFollows) return;
        (_mainFollows, _mainAim) = (true, -1);
        media.Cache.MoveTo(target, !In(media.Cache.Window, target));
    }

    /// Render thread, called under _gate while playing: see to it that the frames after the next turn are decoded
    /// when it comes.
    void PrepareTurn()
    {
        Media media = _media!;
        int turn = LastBeforeTurn(_target), first = FirstAfterTurn(_target);
        if (turn < 0) DropSpare();
        if (turn < 0 || _onSpare) return;
        FrameCache main = media.Cache;
        // The main cache has them if the range fits into it and playback either comes through its start or started there.
        if (Fits(main, media.Index, first, turn) && (_target < first || In(main.Window, first))) return;
        if (_spareBroken == media) return;
        if (media.Spare is not { } spare) { MakeSpare(media); return; }
        if (_spareAim == first || _textureFrom == spare || _beforeFrom == spare) return;
        // Not while the main cache is short of frames ahead (it has just taken over): decoding for the spare slows it
        // down. Two seconds before the turn it has to be done all the same.
        int ahead = main.Window.Hi - _target, fps = (int)Math.Ceiling(media.Index.Fps);
        if (ahead < Math.Min(main.Capacity / 4, fps / 2) && main.Window.Hi < media.Index.Count - 1 && turn - _target > 2 * fps) return;
        _spareAim = first;
        spare.MoveTo(first, true);
    }

    /// Called under _gate. The spare gets an eighth of the cache's memory (at least 16 frames) on top of it.
    void MakeSpare(Media media)
    {
        if (_spareMaking || _closing) return;
        _spareMaking = true;
        long spareBytes = BufferNow / 8; // of the size set at this moment; a later change of the buffer size does not resize it
        _spareWork = _spareWork.ContinueWith(_ =>
        {
            FrameCache? cache = null;
            try
            {
                cache = new FrameCache(media.Index, _gpu, _renderer.Draws, spareBytes, _forceSoftware);
                cache.FrameReady += OnFrameReady;
                // Without it turns take a moment, nothing worse. A frame being waited for comes from the main cache instead.
                cache.Failed += _ => { lock (_gate) { (_spareBroken, _frameReady) = (media, true); Monitor.Pulse(_gate); } };
                FrameCache made = cache;
                bool wanted = RunOnRenderThread(() =>
                {
                    lock (_gate)
                    {
                        _spareMaking = false;
                        if (_media != media) return false;
                        made.Start(); // before anyone else can see it, and dispose of it
                        (media.Spare, made.Playing, _spareAim) = (made, _playing, -1);
                        return true;
                    }
                });
                if (!wanted) cache.Dispose();
            }
            catch (Exception)
            {
                cache?.Dispose();
                lock (_gate) (_spareMaking, _spareBroken) = (false, media);
            }
        }, TaskScheduler.Default);
    }

    /// Render thread: give the spare's memory back when no turn is coming and nothing of it is in use.
    void DropSpare()
    {
        lock (_gate)
        {
            if (_media is not { Spare: { } spare } media || _onSpare || _textureFrom == spare || _beforeFrom == spare) return;
            if (_repeat || _loopStart >= 0 || _closing) return;
            (media.Spare, _spareAim) = (null, -1);
            _spareWork = _spareWork.ContinueWith(_ => spare.Dispose(), TaskScheduler.Default);
        }
    }

    /// Before the render thread stops: no spare is made any more, and what is being made or disposed is finished.
    void FinishSpareWork()
    {
        Task work;
        lock (_gate) { _closing = true; work = _spareWork; }
        work.Wait();
    }
}
