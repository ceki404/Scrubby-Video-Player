using System.Diagnostics;

namespace FramePlayer.Engine;

public sealed partial class Player
{
    /// Tests: the frame the last Skip started from and the one it went to.
    internal (int From, int To) LastSkip { get; private set; } = (-1, -1);

    /// Go back or forward by so many seconds from the current frame, to the frame that is shown at that time;
    /// at the ends it stops on the first or the last frame. Playing carries on from there (the sound fades
    /// out and starts again there), paused stays paused. Can be called at any rate: as with Jump, a position
    /// being decoded is finished and then only the newest one is carried out.
    public void Skip(double seconds)
    {
        lock (_gate)
        {
            if (_media == null) return;
            VideoIndex index = _media.Index;
            _held.Cancel();
            int frame = index.FrameAt(index.TimeOf(_target) + seconds + 1e-6); // FrameAt stops at both ends
            LastSkip = (_target, frame);
            if (frame == _target) return;
            if (_playing)
            {
                // The sound starts again when the frame is on screen, as after Play.
                if (_soundStarted) _media.Sound.Stop();
                (_soundStarted, _skippingTo) = (false, -1);
            }
            (_target, _targetIsJump, _turnFrame) = (frame, true, -1);
            if (_since == 0) _since = Stopwatch.GetTimestamp();
            Monitor.Pulse(_gate);
        }
    }
}
