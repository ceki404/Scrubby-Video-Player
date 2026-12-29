namespace FramePlayer.Engine;

/// The cues of one track, in order of their start. Filled by the reading thread while others look things up.
sealed class SubtitleCues
{
    readonly List<SubtitleCue> _cues = [];
    long _longest; // the longest cue: nothing that began earlier than this before a moment can still show at it

    public int Count { get { lock (_cues) return _cues.Count; } }

    public SubtitleCue[] All { get { lock (_cues) return [.. _cues]; } }

    public void Add(SubtitleCue cue)
    {
        if (cue.End <= cue.Start) return;
        lock (_cues)
        {
            int at = _cues.Count;
            if (at > 0 && _cues[at - 1].Start > cue.Start) at = After(cue.Start); // nearly always it is the end
            for (int i = at - 1; i >= 0 && _cues[i].Start == cue.Start; i--)
                if (_cues[i] == cue) return; // read a second time
            _cues.Insert(at, cue);
            _longest = Math.Max(_longest, cue.End - cue.Start);
        }
    }

    /// Index of the first cue that starts after this time.
    int After(long time)
    {
        int lo = 0, hi = _cues.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (_cues[mid].Start <= time) lo = mid + 1; else hi = mid;
        }
        return hi;
    }

    /// What shows at this time: the text of every cue that covers it (the earlier cue above the later
    /// one, "" if none), and the stretch From..To (To not included) around the time over which that
    /// does not change.
    public (long From, long To, string Text) At(long time)
    {
        lock (_cues)
        {
            int hi = After(time);
            long from = long.MinValue, to = hi < _cues.Count ? _cues[hi].Start : long.MaxValue;
            string text = "";
            int i = hi - 1;
            for (; i >= 0 && _cues[i].Start > time - 2 * _longest; i--)
            {
                SubtitleCue cue = _cues[i];
                if (cue.End > time)
                {
                    from = Math.Max(from, cue.Start);
                    to = Math.Min(to, cue.End);
                    text = text.Length == 0 ? cue.Text : cue.Text + "\n" + text;
                }
                else from = Math.Max(from, cue.End);
            }
            if (i >= 0) from = Math.Max(from, time - _longest); // whatever began earlier ended before that
            return (from, to, text);
        }
    }
}
