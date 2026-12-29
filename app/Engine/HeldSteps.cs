using System.Diagnostics;

namespace FramePlayer.Engine;

/// The clock behind a held step key. Windows key repeat is not used. Plain: one step at once, then after
/// 250 ms a steady 30 per second. Scrub: groups of 3 steps at 90 per second; one group at once, further
/// groups after the same 250 ms, and a started group is always finished.
/// Not thread-safe: Player calls it under its lock.
sealed class HeldSteps
{
    static readonly long PlainPeriod = Stopwatch.Frequency / 30, ScrubPeriod = Stopwatch.Frequency / 90;
    static readonly long RepeatDelay = Stopwatch.Frequency / 4;

    int _direction, _left; // _left = steps still to do in the current group
    bool _down, _scrub, _groupIsScrub, _firstGroup;
    long _due, _repeatFrom;

    public void Press(int direction, bool scrub, long now)
    {
        (_direction, _scrub, _down, _firstGroup) = (direction, scrub, true, true);
        (_due, _repeatFrom) = (now, now + RepeatDelay);
        StartGroup();
    }

    /// Ctrl went down or up while the step key is held: takes effect with the next group.
    public void SetScrub(bool scrub) => _scrub = scrub;

    public void Release(int direction) { if (direction == _direction) _down = false; }

    /// Forget everything, including an unfinished group (another command took over).
    public void Cancel() => (_down, _left) = (false, 0);

    /// When the next step is due, or null if none is coming.
    public long? Due => _down || _left > 0 ? _due : null;

    /// Take the next step if it is due. since = the moment it was due.
    public bool Take(long now, out int direction, out long since)
    {
        (direction, since) = (_direction, _due);
        if (Due is not { } due || now < due) return false;
        if (_left == 0) StartGroup();
        _left--;
        long period = _groupIsScrub ? ScrubPeriod : PlainPeriod;
        _due += period;
        if (_due < now) _due = now + period; // held up by a wait for the decoder: carry on evenly, no burst
        if (_left == 0 && _firstGroup) { _firstGroup = false; _due = Math.Max(_due, _repeatFrom); }
        return true;
    }

    void StartGroup() { _groupIsScrub = _scrub; _left = _scrub ? 3 : 1; }
}
