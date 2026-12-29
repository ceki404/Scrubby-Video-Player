using System.Diagnostics;

namespace FramePlayer.Engine;

/// Normal playback. The render thread shows each frame when the sound clock reaches its timestamp. It only
/// ever shows frames that are in the cache; when decoding is late, frames are skipped to catch up.
public sealed partial class Player
{
    const double LateLimit = 0.2; // seconds the picture may lag behind before decoding skips to a later keyframe

    // guarded by _gate
    bool _playing;
    bool _soundStarted; // false while the frame to start from is not on screen yet
    int _skippingTo;    // keyframe the decoder was last sent ahead to, -1 if none
    int _skipped;
    double _volume = 1;
    bool _muted;

    /// IsPlaying has changed: by Play or Pause, by moving, at the end of the file, or because another file opened.
    public event Action? PlayingChanged;
    /// Playback has reached the end of the video and stopped on its last frame. (Not raised when it is told to
    /// stop, and not when RepeatVideo or a loop range sends it round instead.)
    public event Action? Ended;

    public bool IsPlaying { get { lock (_gate) return _playing; } }

    /// Whether the open file has a sound track that can be played.
    public bool HasAudio { get { lock (_gate) return _media?.Sound.HasAudio ?? false; } }

    /// 0 to 1. Kept from file to file.
    public double Volume
    {
        get { lock (_gate) return _volume; }
        set { lock (_gate) { _volume = Math.Clamp(value, 0, 1); SetGain(); } }
    }

    public bool Muted
    {
        get { lock (_gate) return _muted; }
        set { lock (_gate) { _muted = value; SetGain(); } }
    }

    /// Frames playback had to leave out in this file because decoding was late.
    public int Skipped { get { lock (_gate) return _skipped; } }

    internal Sound? Sound { get { lock (_gate) return _media?.Sound; } }

    void SetGain() { if (_media != null) _media.Sound.Gain = _muted ? 0 : (float)_volume; }

    /// Play from the frame on screen; if that is the last one, from the start of the loop range or else the beginning.
    public void Play()
    {
        lock (_gate)
        {
            if (_media == null || _playing) return;
            _held.Cancel();
            if (_target == _media.Index.Count - 1) (_target, _targetIsJump) = (Math.Max(_loopStart, 0), true);
            (_playing, _soundStarted, _skippingTo) = (true, false, -1);
            _media.Cache.Playing = true;
            if (_media.Spare is { } spare) spare.Playing = true;
            Monitor.Pulse(_gate);
            _post(() => PlayingChanged?.Invoke());
        }
    }

    public void Pause() { lock (_gate) StopPlaying(); }

    /// Called under _gate.
    void StopPlaying()
    {
        if (!_playing) return;
        _playing = false;
        if (_soundStarted) _media!.Sound.Stop();
        _media!.Cache.Playing = false;
        if (_media.Spare is { } spare) { spare.Playing = false; OnRenderThread(SettleOnMain); }
        _post(() => PlayingChanged?.Invoke());
    }

    /// Render thread, called under _gate while playing: moves _target to the frame whose time has come.
    /// Returns when to look again.
    long Advance(long now)
    {
        long soon = now + Stopwatch.Frequency / 250;
        VideoIndex index = _media!.Index;
        Sound sound = _media.Sound;
        if (!_soundStarted)
        {
            if (_waiting || _onScreen != _target) return soon;
            sound.SetWraps(Wraps());
            sound.Start(index.TimeOf(_target));
            (_soundStarted, _laps) = (true, 0);
        }
        PrepareTurn();
        double time = sound.Time(now, out bool running, out int laps, out double lapFrom);
        if (!running) return soon;

        int last = index.Count - 1, due = index.FrameAt(time);
        // A range of one frame: the sound clock goes round and round, and there is nothing to show and nothing to hurry for.
        if (_onScreen == _target && LastBeforeTurn(_target) == _target && FirstAfterTurn(_target) == _target) { _laps = laps; return now + Stopwatch.Frequency / 10; }
        if (laps != _laps)
        {
            // The sound has gone round (RepeatVideo, loop range) and the picture follows. If the frames there are not
            // decoded yet, the sound stops and starts again as soon as the first one is on screen.
            _laps = laps;
            int first = index.FrameAt(lapFrom + 1e-6);
            if (first == _target) return soon;
            if (Holds(first))
            {
                // The first frame of the round is always shown, even if this thread woke a moment late.
                TurnsFollowed++;
                (_target, _targetIsJump, _turnFrame) = (first, true, first);
                _since = now - (long)((time - index.TimeOf(first)) * Stopwatch.Frequency);
            }
            else
            {
                TurnsWaitedFor++;
                sound.Stop();
                (_soundStarted, _target, _targetIsJump, _turnFrame) = (false, first, true, -1);
            }
            return soon;
        }
        // The frame after which the picture goes round is never passed, even if the clock is ahead of the sound for a moment.
        int turn = LastBeforeTurn(_target);
        if (turn >= 0) due = Math.Min(due, turn);
        double end = index.TimeOf(last) + (index.Fps > 0 ? 1 / index.Fps : 0); // a single picture has no rate
        var (lo, hi) = Reach(due);
        int to = Math.Min(due, hi);
        if (to > _target && to >= lo)
        {
            _skipped += to - _target - 1;
            _target = to;
            _since = now - (long)((time - index.TimeOf(to)) * Stopwatch.Frequency);
        }
        else if (time >= end && turn < 0)
        {
            if (_onScreen == last) { StopPlaying(); _post(() => Ended?.Invoke()); return now; }
            if (_target == last) return soon; // it is about to be shown
            _skipped += last - _target - 1;
            (_target, _targetIsJump) = (last, true); // much too late: go straight to the last frame
            return soon;
        }
        if (_target == last) return Later(end);
        if (due <= _target) return Later(index.TimeOf(_target + 1));

        // The next frame should be on screen already but is not decoded. If that has gone on for a while, let the
        // decoder carry on from a keyframe that comes up shortly; one further away would freeze the picture.
        int missing = Math.Max(_target + 1, _skippingTo); // a keyframe it was sent to gets its chance to arrive
        if (time - index.TimeOf(missing) > LateLimit)
        {
            int key = index.Keys[Math.Min(index.KeyIndexFor(index.FrameAt(time + LateLimit / 2)) + 1, index.Keys.Length - 1)].Frame;
            if (key > Math.Max(hi, due) && index.TimeOf(key) < time + 0.5 && (turn < 0 || key <= turn)) { _skippingTo = key; Source.SkipTo(key); }
        }
        return soon;

        // At most 50 ms ahead, because the sound clock may be corrected in between.
        long Later(double when) => when > time ? now + (long)(Math.Min(when - time, 0.05) * Stopwatch.Frequency) : soon;
    }
}
