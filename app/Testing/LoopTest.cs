using System.Diagnostics;
using FramePlayer.Engine;

namespace FramePlayer.Testing;

/// Tests for skipping, the end of the video, RepeatVideo and the loop range:
///   --skiptest            lands on the right frame, at both ends, playing and paused; 30 skips in 2 s
///   --endtest             stops on the last frame, Ended once
///   --repeattest ROUNDS   RepeatVideo: every frame each round, gap at the turn
///   --looptest            loop ranges of several kinds, 10 turns each; stepping and playing outside the range
///   --loopsound           the sound across turns and a skip, recorded from the output device (clips in testclips\av)
///   --with-loop           set a loop range and RepeatVideo before the other tests (for --selftest)
/// All but --loopsound play muted: the sound clock runs all the same.
sealed class LoopTest(BareWindow window, TestHooks test)
{
    public static bool Skips, End, Ranges, Sound, WithLoop;
    public static int RepeatRounds;
    public static bool Any => Skips || End || Ranges || Sound || RepeatRounds > 0;

    /// Takes the switches above; false if this is another one.
    static string? OnlyCase;
    static int CaseRepeats = 1;

    public static bool TakeSwitch(string[] args, ref int i)
    {
        switch (args[i])
        {
            case "--skiptest": Skips = true; return true;
            case "--endtest": End = true; return true;
            case "--repeattest": RepeatRounds = int.Parse(args[++i]); return true;
            case "--looptest": Ranges = true; return true;
            case "--loopcase": (Ranges, OnlyCase, CaseRepeats) = (true, args[++i], int.Parse(args[++i])); return true; // only the range cases with this in their name, N times each
            case "--loopsound": Sound = true; return true;
            case "--with-loop": WithLoop = true; return true;
            default: return false;
        }
    }

    /// --with-loop: the other tests then run with a range set and RepeatVideo on. Neither may change anything for them.
    public static void BeforeTests(Player player, TestHooks test)
    {
        if (!WithLoop) return;
        int count = player.FrameCount;
        player.RepeatVideo = true;
        player.SetLoopRange(count / 2 - 20, count / 2 + 40);
        test.Line($"Loop range {player.LoopRange} set and RepeatVideo on for all that follows.");
    }

    const float TestVolume = 0.01f;
    readonly Player _player = window.Player;
    VideoIndex _index = null!;
    int _last, _ended;
    double _zero;

    readonly record struct Shown(int Frame, long At, double SoundTime);

    public void Run()
    {
        _index = _player.Index!;
        (_last, _zero) = (_index.Count - 1, _index.TimeOf(0));
        test.Line(test.FileInfo());
        test.Line($"Sound: {_player.Sound!.Track}");
        test.Line();
        _player.Ended += () => Interlocked.Increment(ref _ended);
        _player.Muted = true;
        if (Skips) CheckSkips();
        if (End) CheckEnd();
        if (RepeatRounds > 0) CheckRepeat(RepeatRounds);
        if (Ranges) CheckRanges();
        if (Sound) CheckSound();
    }

    List<Shown> Record(Action during)
    {
        var shown = new List<Shown>(20000);
        Sound sound = _player.Sound!;
        _player.StepDrawn = d =>
        {
            long now = Stopwatch.GetTimestamp();
            shown.Add(new Shown(d.Frame, now, sound.Time(now, out _)));
        };
        during();
        Thread.Sleep(20); // the last StepDrawn call
        _player.StepDrawn = null;
        return shown;
    }

    static double Ms(long from, long to) => Stopwatch.GetElapsedTime(from, to).TotalMilliseconds;

    /// Other Scrubbys are other tests using the same graphics card: the timings of this one then say little.
    static bool Alone() => Process.GetProcessesByName("Scrubby").Length == 1;
    static bool WaitAlone() { for (int i = 0; i < 5 && !Alone(); i++) Thread.Sleep(1000); return Alone(); }
    static string Said(bool alone) => alone ? "alone on the graphics card" : "NOT alone on the graphics card (another Scrubby was running)";

    double EndTime => _index.TimeOf(_last) + 1 / _index.Fps;

    /// How long a frame is shown when playing.
    double Length(int frame) => (frame < _last ? _index.TimeOf(frame + 1) : EndTime) - _index.TimeOf(frame);

    void Settle() => TestHooks.WaitUntil(() => _player.ShownFrame == _player.CurrentFrame, "the frame asked for");

    // ---- skip ----

    static readonly double[] Amounts = [3, 5, 10, 15, 30, 45, 60];

    /// Not the player's own search: every frame time is looked at.
    int FrameAt(double time)
    {
        int frame = 0;
        for (int i = 1; i <= _last; i++) if (_index.TimeOf(i) <= time + 1e-6) frame = i;
        return frame;
    }

    void CheckSkips()
    {
        double length = _index.TimeOf(_last) - _zero;
        test.Line($"Skip ({length:F2} s of video):");
        int middle = FrameAt(_zero + length * 0.45) + 1;
        bool paused = true, ends = false, far = false;
        var lines = new List<string>();
        foreach (double amount in Amounts)
            foreach (int sign in new[] { 1, -1 })
            {
                test.GoTo(middle);
                _player.Skip(sign * amount);
                Settle();
                int wanted = FrameAt(_index.TimeOf(middle) + sign * amount);
                paused &= _player.ShownFrame == wanted && !_player.IsPlaying;
                ends |= wanted == 0 || wanted == _last;
                far |= wanted != 0 && wanted != _last;
                lines.Add($"{sign * amount:+0;-0} s: {middle} -> {_player.ShownFrame}{(wanted is var w && (w == 0 || w == _last) ? " (end)" : "")}");
            }
        test.Expect(paused, $"paused, all seven amounts both ways land on the frame shown at that time and stay paused: {string.Join(", ", lines)}");
        test.Expect(ends && far, "some of them stopped at an end of the video, some did not");

        test.GoTo(3);
        _player.Skip(-3);
        Settle();
        bool first = _player.ShownFrame == 0;
        _player.Skip(-3);
        Thread.Sleep(100);
        first &= _player is { ShownFrame: 0, CurrentFrame: 0 };
        test.GoTo(_last - 3);
        _player.Skip(3);
        Settle();
        bool lastOk = _player.ShownFrame == _last;
        _player.Skip(60);
        Thread.Sleep(100);
        test.Expect(first && lastOk && _player.ShownFrame == _last && _player.CurrentFrame == _last, "at the first and at the last frame a skip outwards stays there");

        // Playing
        bool playing = true, alone = WaitAlone();
        lines.Clear();
        double worstLate = 0;
        int leftOut = 0;
        foreach (double amount in Amounts)
            foreach (int sign in new[] { 1, -1 })
            {
                test.GoTo(middle);
                int from = -1, to = -1;
                List<Shown> shown = Record(() =>
                {
                    _player.Play();
                    Thread.Sleep(400);
                    _player.Skip(sign * amount);
                    (from, to) = _player.LastSkip;
                    if (to + 25 >= _last) TestHooks.WaitUntil(() => !_player.IsPlaying, "the end");
                    else
                    {
                        bool there = false; // first near the landing frame, then 20 frames on
                        TestHooks.WaitUntil(() => { int f = _player.ShownFrame; there |= f >= to && f < to + 15; return there && f >= to + 20; }, "the skip to land");
                    }
                });
                int wanted = FrameAt(_index.TimeOf(from) + sign * amount);
                int landed = shown.FindIndex(s => s.Frame == to);
                bool ok = to == wanted && landed > 0 && from >= middle && shown[landed - 1].Frame >= middle && shown[landed - 1].Frame <= from + 1;
                // After it playback carries on from there. (Straight after a jump the decoder has nothing ready ahead, so
                // a frame may be left out here and there, as after Jump and Play in 0.9.0: counted, not failed.)
                var after = shown.Skip(Math.Max(landed, 0)).ToList();
                ok &= after.Zip(after.Skip(1), (a, b) => b.Frame > a.Frame).All(x => x);
                double late = after.Skip(1).Select(s => (s.SoundTime - _index.TimeOf(s.Frame)) * 1000).DefaultIfEmpty().Max();
                leftOut += after.Count == 0 ? 0 : after[^1].Frame - after[0].Frame + 1 - after.Count;
                if (to + 25 < _last) { ok &= _player.IsPlaying && after.Count > 10; worstLate = Math.Max(worstLate, late); }
                else ok &= !_player.IsPlaying && _player.ShownFrame == _last; // played to the last frame and stopped
                playing &= ok;
                lines.Add($"{sign * amount:+0;-0} s: {from} -> {to}{(ok ? "" : $" WRONG (wanted {wanted}, before it {(landed > 0 ? shown[landed - 1].Frame : -1)}, then {string.Join(" ", after.Take(12).Select(s => s.Frame))}; {after.Count} frames, latest {late:F1} ms, playing {_player.IsPlaying})")}");
                _player.Pause();
            }
        test.Expect(playing, $"playing, all seven amounts both ways: lands on the right frame and plays on forward from there ({string.Join(", ", lines)}); in the half second after landing {leftOut} frames were left out in all, and frames were shown at most {worstLate:F1} ms after their time on the sound clock; {Said(alone && Alone())}");

        // 30 skips in two seconds
        foreach (bool play in new[] { false, true })
        {
            test.GoTo(middle);
            if (play) { _player.Play(); Thread.Sleep(300); }
            int pictures = 0, expected = middle;
            double slowest = 0;
            bool each = true;
            string wrong = "";
            bool reachedEnd = false;
            _player.StepDrawn = _ => pictures++;
            var pacer = new Pacer(15);
            var clock = Stopwatch.StartNew();
            for (int i = 0; i < 30; i++)
            {
                pacer.WaitNext();
                long before = Stopwatch.GetTimestamp();
                double amount = i == 14 ? -30 : i % 3 == 2 ? -5 : 3;
                _player.Skip(amount);
                slowest = Math.Max(slowest, Ms(before, Stopwatch.GetTimestamp()));
                var (from, to) = _player.LastSkip;
                // Each one counts from where the one before went (paused), or from where playback has got to since.
                bool ok = to == FrameAt(_index.TimeOf(from) + amount) && (play ? from >= expected && from < expected + _index.Fps / 2 : from == expected);
                if (!ok && each) wrong = $" WRONG at skip {i + 1} ({amount:+0;-0} s): from {from} to {to}; the one before went to {expected}, and from {from} the right frame is {FrameAt(_index.TimeOf(from) + amount)}";
                each &= ok;
                reachedEnd |= to == _last; // a skip to the last frame while playing: it is played and the video has ended
                expected = to;
            }
            double took = clock.Elapsed.TotalSeconds;
            var wait = Stopwatch.StartNew();
            TestHooks.WaitUntil(() => _player.ShownFrame >= expected && (play || _player.ShownFrame == expected), "the last skip");
            double landed = wait.Elapsed.TotalMilliseconds;
            _player.StepDrawn = null;
            bool right = play ? _player.IsPlaying || reachedEnd : _player.ShownFrame == expected && !_player.IsPlaying;
            test.Expect(right && each && slowest < 2, $"30 skips in {took:F1} s while {(play ? "playing" : "paused")}, each to the right frame from where the one before went{wrong}: slowest call {slowest:F2} ms, {pictures} pictures shown on the way, the last frame asked for ({expected}) on screen {landed:F0} ms after the last skip{(!play ? "" : _player.IsPlaying ? ", still playing" : ", stopped because a skip on the way went to the last frame and the video ended there")}");
            _player.Pause();
        }
        test.Line();
    }

    // ---- the end of the video ----

    void CheckEnd()
    {
        test.Line("End of the video:");
        test.GoTo(_last);
        byte[] direct = test.Capture(_last).Bgrx;
        int from = Math.Max(0, FrameAt(_index.TimeOf(_last) - 1.5));
        test.GoTo(from);
        _ended = 0;
        List<Shown> shown = Record(() =>
        {
            _player.Play();
            TestHooks.WaitUntil(() => !_player.IsPlaying, "the end");
            Thread.Sleep(500);
        });
        double stayed = Ms(shown[^1].At, Stopwatch.GetTimestamp());
        test.Expect(shown.Select(s => s.Frame).SequenceEqual(Enumerable.Range(from + 1, _last - from)), $"played {from} to {_last}: every frame shown once, in order");
        test.Expect(_player.ShownFrame == _last && _player.CurrentFrame == _last && !_player.IsPlaying, "stopped on the last frame");
        test.Expect(test.Capture(_last).Bgrx.AsSpan().SequenceEqual(direct), "the picture on screen is the last frame's (byte-identical to jumping there)");
        test.Expect(_ended == 1, $"Ended raised {_ended} time(s)");

        test.GoTo(from);
        _player.Play();
        Thread.Sleep(300);
        _player.Pause();
        Thread.Sleep(300);
        test.Expect(_ended == 1, "paused before the end: no Ended");
        _player.Skip(60);
        Settle();
        Thread.Sleep(200);
        test.Expect(_ended == 1 && _player.ShownFrame == _last, "skipped to the last frame while paused: no Ended");
        _player.Play();
        TestHooks.WaitUntil(() => _player.ShownFrame is > 0 and < 100 || _last < 100, "playing again from the beginning");
        _player.Pause();
        Thread.Sleep(200);
        test.Expect(_ended == 1, "Play on the last frame starts from the beginning: no Ended");
        test.Line();
    }

    // ---- RepeatVideo ----

    sealed record Turns(int Count, double WorstExtra, double AverageExtra, double WorstElsewhere, string Text);

    /// The gaps at the turns (from the frame 'last' back to an earlier one) against the time the frame before the turn
    /// should be shown, and for comparison the same for all other neighbours.
    Turns Gaps(List<Shown> shown)
    {
        var extra = new List<double>();
        double elsewhere = 0;
        int where = -1;
        for (int i = 1; i < shown.Count; i++)
        {
            double over = Ms(shown[i - 1].At, shown[i].At) - Length(shown[i - 1].Frame) * 1000;
            if (shown[i].Frame < shown[i - 1].Frame) extra.Add(over);
            else if (shown[i].Frame == shown[i - 1].Frame + 1 && i > 2 && Math.Abs(over) > elsewhere) (elsewhere, where) = (Math.Abs(over), shown[i].Frame);
        }
        if (extra.Count == 0) return new Turns(0, 0, 0, elsewhere, "no turns");
        return new Turns(extra.Count, extra.Max(), extra.Average(), elsewhere,
            $"{extra.Count} turns; the frame before a turn stayed {extra.Average():+0.00;-0.00} ms longer than its own time on average, at worst {extra.Max():+0.00;-0.00} ms (one frame lasts {1000 / _index.Fps:F2} ms; between other frames the largest deviation was {elsewhere:F2} ms, before frame {where})");
    }

    string TurnCounts((int Followed, int Spare, int Waited) before) =>
        $"{_player.TurnsFollowed - before.Followed} turns followed at once ({_player.TurnsFromSpare - before.Spare} of them with frames from the second cache), {_player.TurnsWaitedFor - before.Waited} waited for";

    (int, int, int) TurnsNow => (_player.TurnsFollowed, _player.TurnsFromSpare, _player.TurnsWaitedFor);

    void CheckRepeat(int rounds)
    {
        test.Line($"RepeatVideo, {rounds} turns:");
        int from = Math.Max(0, FrameAt(_index.TimeOf(_last) - 2));
        test.GoTo(from);
        TestHooks.WaitUntil(() => _player.Cache!.Idle, "the cache to fill", 90);
        _player.RepeatVideo = true;
        (_ended, int skipped, var turns) = (0, _player.Skipped, TurnsNow);
        int misses = _player.Misses;
        bool alone = WaitAlone();
        List<Shown> shown = Record(() =>
        {
            _player.Play();
            int seen = 0, before = from;
            TestHooks.WaitUntil(() =>
            {
                int now = _player.ShownFrame;
                if (now < before) seen++;
                before = now;
                return seen == rounds && now > Math.Min(_last, 3 * (int)_index.Fps) || !_player.IsPlaying;
            }, $"{rounds} turns", rounds * (_index.TimeOf(_last) - _zero) + 60);
            // The last round ends as a video without repeat does.
            _player.RepeatVideo = false;
            TestHooks.WaitUntil(() => !_player.IsPlaying, "the end", _index.TimeOf(_last) - _zero + 20);
            Thread.Sleep(300);
        });
        var frames = shown.Select(s => s.Frame).ToList();
        var wanted = Enumerable.Range(from + 1, _last - from).Concat(Enumerable.Repeat(0, rounds).SelectMany(_ => Enumerable.Range(0, _last + 1))).ToList();
        bool all = frames.SequenceEqual(wanted);
        test.Expect(all, $"from frame {from}: to the end, then {rounds} whole rounds 0..{_last}: {(all ? $"all {frames.Count} frames shown, each once and in order" : FirstDifference(frames, wanted))}");
        Turns gaps = Gaps(shown);
        test.Expect(gaps.Count == rounds && gaps.WorstExtra < 1000 / _index.Fps, gaps.Text);
        test.Line($"       {TurnCounts(turns)}; skipped {_player.Skipped - skipped}, misses {_player.Misses - misses}; {Said(alone && Alone())}");
        var late = shown.Select(s => (s.SoundTime - _index.TimeOf(s.Frame)) * 1000).Order().ToList();
        test.Line($"       shown after its time on the sound clock (ms): avg {late.Average():F2}, p95 {late[(int)(late.Count * 0.95)]:F2}, max {late[^1]:F2}");
        test.Expect(_ended == 1 && _player.ShownFrame == _last, $"RepeatVideo switched off in the last round: stopped on the last frame, Ended raised {_ended} time(s) in all");
        test.Line();
    }

    static string FirstDifference(List<int> frames, List<int> wanted)
    {
        int at = 0;
        while (at < frames.Count && at < wanted.Count && frames[at] == wanted[at]) at++;
        return $"{frames.Count} frames shown, {wanted.Count} expected; first difference at position {at}: shown {string.Join(" ", frames.Skip(Math.Max(0, at - 3)).Take(8))}, expected {string.Join(" ", wanted.Skip(Math.Max(0, at - 3)).Take(8))}";
    }

    // ---- loop range ----

    void CheckRanges()
    {
        FrameCache cache = _player.Cache!;
        int fps = (int)Math.Round(_index.Fps);
        // A keyframe near the middle with room on both sides, and one early enough for a long range.
        // (A clip with too few keyframes for that: the middle frame stands in.)
        var keys = _index.Keys.Select(k => k.Frame).Where(k => k > 2 && k + 110 < _last).ToList();
        int key = keys.Count == 0 ? _last / 2 : keys.MinBy(k => Math.Abs(k - _last / 2));
        int shortLength = Math.Min(40, _last - key - 5), longLength = Math.Min(Math.Max(cache.Capacity / 2 + 2 * fps, cache.Capacity * 3 / 4), _last - 5);
        int early = keys.Where(k => k + 1 + longLength <= _last).DefaultIfEmpty(1).MinBy(k => Math.Abs(k - (_last - longLength) / 2));
        test.Line($"Loop range (cache {cache.Capacity} frames; keyframes used: {key}, {early}):");
        test.Line($"  a range longer than about half the cache ({cache.Capacity / 2} frames) does not stay in it as a whole: its beginning is then decoded again ahead of each turn by a second, small cache.");

        var cases = new List<(string Name, int Start, int End, int Turns)>
        {
            ("starts on a keyframe", key, key + shortLength, 10),
            ("starts just after a keyframe", key + 1, key + 1 + shortLength, 10),
            ("starts just before a keyframe", key - 1, key - 1 + shortLength, 10),
            ("ends on the last frame", _last - shortLength, _last, 10),
            ("two frames", key + 5, key + 6, 10),
        };
        if (longLength > cache.Capacity / 2 && early + 1 + longLength <= _last)
        {
            cases.Add(("long, starts on a keyframe", early, early + longLength, 10));
            cases.Add(("long, starts just after a keyframe", early + 1, early + 1 + longLength, 10));
            cases.Add(("long, starts just before a keyframe", early - 1, early - 1 + longLength, 10));
            cases.Add(("long, ends on the last frame", _last - longLength, _last, 10));
        }
        else test.Line("  (the whole video fits into the cache: no long ranges to test)");

        if (OnlyCase != null) cases = Enumerable.Repeat(cases.Where(c => c.Name.Contains(OnlyCase)), CaseRepeats).SelectMany(c => c).ToList();
        foreach (var (name, start, end, count) in cases)
            foreach (bool inside in new[] { false, true })
            {
                string stall = "";
                long stoodSince = 0;
                // Playing into the range from before it, and starting in the middle of it.
                int from = inside ? (start + end) / 2 : Math.Max(0, start - fps / 2);
                if (inside && end - start < 4) continue;
                test.GoTo(from);
                TestHooks.WaitUntil(() => cache.Idle, "the cache to fill", 90);
                _player.SetLoopRange(start, end);
                (int skipped, int misses, var turns) = (_player.Skipped, _player.Misses, TurnsNow);
                bool alone = WaitAlone();
                List<Shown> shown = Record(() =>
                {
                    _player.Play();
                    int seen = 0, before = from;
                    TestHooks.WaitUntil(() =>
                    {
                        int now = _player.ShownFrame;
                        if (now < before) seen++;
                        // A picture that stands for more than 0.3 s: what the player says about itself at that moment.
                        if (now != before || stoodSince == 0) stoodSince = Stopwatch.GetTimestamp();
                        else if (stall == "" && Stopwatch.GetElapsedTime(stoodSince).TotalSeconds > 0.3)
                            stall = $"       the picture stood on {now} for 0.3 s; then: {_player.LoopState}; cache idle {cache.Idle}; other Scrubbys running: {Process.GetProcessesByName("Scrubby").Length - 1}";
                        before = now;
                        return seen == count && now >= Math.Min(end, start + 3) || !_player.IsPlaying;
                    }, $"{count} turns", 120 + count * (end - start + 1) / _index.Fps);
                    _player.Pause();
                });
                var frames = shown.Select(s => s.Frame).ToList();
                int stop = frames[^1];
                var wanted = Enumerable.Range(from + 1, end - from).Concat(Enumerable.Repeat(0, count - 1).SelectMany(_ => Enumerable.Range(start, end - start + 1)))
                    .Concat(Enumerable.Range(start, stop - start + 1)).ToList();
                bool all = frames.SequenceEqual(wanted);
                Turns gaps = Gaps(shown);
                var late = shown.Select(s => (s.SoundTime - _index.TimeOf(s.Frame)) * 1000).ToList();
                test.Expect(all && gaps.Count == count && gaps.WorstExtra < 1000 / _index.Fps && _player.Skipped == skipped,
                    $"{name} [{start}..{end}], played from {from}: {(all ? $"every frame of the range each round, none outside ({frames.Count} frames)" : FirstDifference(frames, wanted))}; {gaps.Text}");
                test.Line($"       {TurnCounts(turns)}; skipped {_player.Skipped - skipped}, misses {_player.Misses - misses}; shown after its time on the sound clock: avg {late.Average():F2}, max {late.Max():F2} ms; {Said(alone && Alone())}");
                if (stall != "") test.Line(stall);
            }
        if (OnlyCase != null) return;

        // One frame
        int one = key + 7;
        test.GoTo(one - 5);
        _player.SetLoopRange(one, one);
        var process = Process.GetCurrentProcess();
        int decoded = 0, pictures = 0;
        TimeSpan cpu = default;
        (int f, int s, int w) t0 = default;
        List<Shown> single = Record(() =>
        {
            _player.Play();
            TestHooks.WaitUntil(() => _player.ShownFrame == one, "the range");
            TestHooks.WaitUntil(() => cache.Idle, "the cache to fill", 90); // what it decodes after the jump has nothing to do with the range
            Thread.Sleep(500);
            process.Refresh();
            (cpu, decoded, t0) = (process.TotalProcessorTime, cache.Forward.Count + cache.Backward.Count, TurnsNow);
            _player.StepDrawn = _ => pictures++;
            Thread.Sleep(3000);
            process.Refresh();
            cpu = process.TotalProcessorTime - cpu;
            decoded = cache.Forward.Count + cache.Backward.Count - decoded;
        });
        double clock = _player.Sound!.Time(Stopwatch.GetTimestamp(), out bool running, out int laps, out _);
        bool inFrame = clock >= _index.TimeOf(one) - 1e-9 && clock < _index.TimeOf(one) + Length(one);
        test.Expect(_player.IsPlaying && _player.ShownFrame == one && pictures == 0 && inFrame && running,
            $"one frame [{one}..{one}]: stays on it, still playing, the clock goes round inside the frame's time ({laps} rounds so far)");
        test.Expect(cpu.TotalMilliseconds < 450 && decoded == 0, $"  in 3 s of it: {cpu.TotalMilliseconds:F0} ms of processor time for the whole program (limit 450), {decoded} frames decoded, {pictures} pictures drawn");
        _player.Pause();

        // Nothing but playback is limited
        (int a, int b) = (key, key + shortLength);
        _player.SetLoopRange(a, b);
        test.GoTo(b - 2);
        var steps = new List<int>();
        _player.StepDrawn = d => steps.Add(d.Frame);
        foreach (int n in new[] { 1, 1, 1, 1, 1, -1, -1, -1 }) { _player.Step(n); Settle(); }
        test.GoTo(a + 2);
        foreach (int n in new[] { -1, -1, -1, -1, -1, 1, 1, 1 }) { _player.Step(n); Settle(); }
        test.GoTo(b - 3);
        steps.Add(-1);
        _player.HoldStep(1, false, Stopwatch.GetTimestamp());
        Thread.Sleep(700);
        _player.ReleaseStep(1);
        Settle();
        Thread.Sleep(50);
        _player.StepDrawn = null;
        int held = steps.Count - steps.IndexOf(-1) - 1;
        test.Expect(steps.Take(17).SequenceEqual([b - 1, b, b + 1, b + 2, b + 3, b + 2, b + 1, b, a + 2, a + 1, a, a - 1, a - 2, a - 3, a - 2, a - 1, a])
            && held >= 8 && steps.Skip(steps.IndexOf(-1) + 1).SequenceEqual(Enumerable.Range(b - 2, held)),
            $"stepping out of the range [{a}..{b}] and back at both ends, and a held step key through its end ({held} frames, to {steps[^1]}): every frame shown as asked");
        _player.Jump(b + 20);
        Settle();
        bool free = _player.ShownFrame == b + 20;
        _player.Skip(-60);
        Settle();
        test.Expect(free && _player.ShownFrame == 0 && _player.LoopRange == (a, b), "jumping and skipping go outside the range; the range stays as it was");

        test.GoTo(b + 5);
        _ended = 0;
        List<Shown> behind = Record(() => { _player.Play(); Thread.Sleep(700); });
        test.Expect(_player.IsPlaying && behind.Count > 5 && behind.Zip(behind.Skip(1), (x, y) => y.Frame == x.Frame + 1).All(x => x) && behind[^1].Frame > b + 10,
            $"playback started behind the range plays on ({behind[0].Frame} to {behind[^1].Frame})");
        _player.Skip(3600);
        TestHooks.WaitUntil(() => !_player.IsPlaying, "the end");
        Thread.Sleep(200);
        test.Expect(_player.ShownFrame == _last && _ended == 1, "and stops on the last frame of the video with Ended");

        // Range and repeat together: from behind the range to the end, to the first frame, and then round the range.
        if (a > fps / 2)
        {
            _player.RepeatVideo = true;
            int from = Math.Max(b + 1, FrameAt(_index.TimeOf(_last) - 0.7));
            test.GoTo(from);
            var turns = TurnsNow;
            _player.SetLoopRange(fps / 4, fps / 4 + 20);
            List<Shown> both = Record(() =>
            {
                _player.Play();
                int seen = 0, before = from;
                TestHooks.WaitUntil(() => { int now = _player.ShownFrame; if (now < before) seen++; before = now; return seen == 3; }, "three turns");
                _player.Pause();
            });
            var wanted = Enumerable.Range(from + 1, _last - from).Concat(Enumerable.Range(0, fps / 4 + 21)).Concat(Enumerable.Range(fps / 4, 21)).ToList();
            var got = both.Select(s => s.Frame).ToList();
            test.Expect(got.Take(wanted.Count).SequenceEqual(wanted), $"RepeatVideo and a range [{fps / 4}..{fps / 4 + 20}], played from {from} behind it: on to the last frame, round to frame 0, then round the range ({TurnCounts(turns)}; {Gaps(both).Text})");
            _player.RepeatVideo = false;
        }

        // Changing the range while playing inside it
        _player.SetLoopRange(a, b);
        test.GoTo(a);
        int end2 = -1;
        List<Shown> changed = Record(() =>
        {
            _player.Play();
            Thread.Sleep(300);
            _player.SetLoopRange(a, b + 30); // further away: nothing to hear or see
            TestHooks.WaitUntil(() => _player.ShownFrame > b + 10, "playing past the old end");
            _player.SetLoopRange(a, end2 = _player.CurrentFrame + 2); // right ahead: the sound has to start afresh
            TestHooks.WaitUntil(() => _player.ShownFrame < b - 10, "the turn at the new end");
            _player.ClearLoopRange();
            TestHooks.WaitUntil(() => _player.ShownFrame > end2 + 10 || !_player.IsPlaying, "playing on past it");
            _player.Pause();
        });
        var order = changed.Select(s => s.Frame).ToList();
        int back = Enumerable.Range(1, Math.Max(0, order.Count - 1)).FirstOrDefault(i => order[i] < order[i - 1], -1);
        test.Expect(back > 0 && order.Take(back).Zip(order.Skip(1).Take(back - 1), (x, y) => y > x).All(x => x) && order[back - 1] <= end2 && order[back - 1] > b + 10
            && order[back] >= a && order[back] < a + 5 && order.Skip(back).Zip(order.Skip(back + 1), (x, y) => y > x).All(x => x) && order[^1] > end2 + 10,
            $"range end moved while playing: past the old end {b}, round at the new one ({order[Math.Max(0, back - 1)]} -> {order[Math.Max(0, back)]}; set to {end2}), and on past it once the range was cleared (to {order[^1]})");

        // Another file
        int events = 0;
        _player.LoopRangeChanged += () => Interlocked.Increment(ref events);
        _player.SetLoopRange(a, b);
        VideoIndex before = _player.Index!;
        _player.Open(before.Path);
        TestHooks.WaitUntil(() => _player.Index is { } now && now != before && _player.ShownFrame >= 0, "opening the file");
        Thread.Sleep(200);
        test.Expect(_player.LoopRange == null && events == 2, $"another file opened: the range is gone, LoopRangeChanged came for setting and for losing it ({events})");
        _player.SetLoopRange(_last + 50, -7);
        var clamped = _player.LoopRange;
        _player.SetLoopRange(5, 2);
        test.Expect(clamped == (_last, _last) && _player.LoopRange == (5, 5), $"values outside the video or the wrong way round are brought into line: {clamped}, {_player.LoopRange}");
        _player.ClearLoopRange();
        (_index, _player.Muted) = (_player.Index!, true);
        test.Line();
    }

    // ---- the sound itself ----

    /// What the device should have been given: the file's sound from a time on, going round where the list says.
    float[] Reference(double from, IReadOnlyList<(double At, double To)> turns, int rate, int samples, out List<int> splices)
    {
        using SoundReader reader = SoundReader.Open(_index.Path)!;
        var result = new float[samples];
        splices = [];
        int position = 0;
        double lapTime = from;
        reader.Seek(from, rate);
        foreach (var (at, to) in turns.Append((double.MaxValue, 0)))
        {
            int count = (int)Math.Min(samples - position, at == double.MaxValue ? int.MaxValue : Math.Round((at - lapTime) * rate));
            var stereo = new float[count * 2];
            reader.Read(stereo);
            for (int i = 0; i < count; i++) result[position + i] = stereo[i * 2];
            position += count;
            if (position >= samples) break;
            splices.Add(position);
            lapTime = to;
            reader.Seek(to, rate);
        }
        return result;
    }

    /// Lines the recording up with the reference and compares sample by sample. Between two samples the output may
    /// change by what the reference does there plus one step of a 5 ms ramp (a fade is allowed, a jump is not); at a
    /// turn the reference itself jumps, and there only the ramp is allowed.
    (bool Ok, string Text) Compare(float[] heard, float[] reference, List<int> splices, int rate, ref float gain, int matchUntil = int.MaxValue)
    {
        float level = Peak(heard);
        int loud = Array.FindIndex(heard, s => Math.Abs(s) > level * 0.05f) + rate / 50, lag = 0;
        if (loud < rate / 50 || loud + rate / 4 > heard.Length) return (false, "nothing was heard");
        double best = 0;
        for (int l = 0; l <= Math.Min(loud, rate / 2); l++)
        {
            double both = 0, h = 0, f = 0;
            for (int i = loud; i < loud + rate / 4; i += 3) { both += heard[i] * reference[i - l]; h += heard[i] * heard[i]; f += reference[i - l] * reference[i - l]; }
            if (both / Math.Sqrt(h * f) is var match && match > best) (best, lag) = (match, l);
        }
        if (best < 0.999) return (false, $"the beginning does not sound like the file: match {best:F4}");
        if (gain == 0) gain = Peak(heard.AsSpan(loud, rate / 4)) / Peak(reference.AsSpan(loud - lag, rate / 4));

        int clicks = 0, compared = 0, end = Math.Min(heard.Length, reference.Length + lag);
        float worst = 0;
        string worstAt = "";
        for (int i = lag + 1; i < end; i++)
        {
            float now = reference[i - lag], then = reference[i - lag - 1];
            float change = splices.Contains(i - lag) ? 0 : Math.Abs(now - then);
            float allowed = gain * (change + Math.Max(Math.Abs(now), Math.Abs(then)) / (rate * 0.005f)) * 1.02f + level * 0.002f;
            float excess = Math.Abs(heard[i] - heard[i - 1]) - allowed;
            compared++;
            if (excess <= 0) continue;
            clicks++;
            if (excess > worst) (worst, worstAt) = (excess, $"; worst {(i - lag) * 1000.0 / rate:F1} ms into the sound ({NearestSplice(i - lag)}): recorded x 1e6 {Text(heard, i, 1)}; reference {Text(reference, i - lag, gain)}");
        }
        // Stretch by stretch: the same sound at the same sample, so nothing was lost or added at a turn.
        double weakest = 1;
        var edges = splices.Prepend(0).Append(end - lag).ToList();
        for (int e = 0; e + 1 < edges.Count; e++)
        {
            int a = edges[e] + rate / 50, b = Math.Min(Math.Min(edges[e + 1], end - lag), matchUntil - lag) - rate / 50;
            if (b - a < rate / 20) continue;
            double both = 0, h = 0, f = 0;
            for (int i = a; i < b; i++) { both += heard[i + lag] * reference[i]; h += heard[i + lag] * heard[i + lag]; f += reference[i] * reference[i]; }
            if (f > 0 && h > 0) weakest = Math.Min(weakest, both / Math.Sqrt(h * f));
        }
        return (clicks == 0 && weakest > 0.995 && compared > rate / 2,
            $"{compared} recorded samples against the file ({splices.Count} turns in them), sound begins {lag * 1000.0 / rate:F1} ms after the command: {clicks} jumps the file does not have; weakest match of a stretch between turns {weakest:F4}{worstAt}");

        string NearestSplice(int at) => splices.Count == 0 ? "no turn" : splices.Select(s => at - s).MinBy(Math.Abs) is var d ? $"{d * 1000.0 / rate:+0.0;-0.0} ms from a turn" : "";
        static string Text(float[] samples, int i, float gain) =>
            string.Join(" ", samples[Math.Max(0, i - 4)..Math.Min(samples.Length, i + 4)].Select(s => (s * gain * 1e6).ToString("F0")));
    }

    static float Peak(ReadOnlySpan<float> samples)
    {
        float peak = 0;
        foreach (float s in samples) if (Math.Abs(s) > peak) peak = Math.Abs(s);
        return peak;
    }

    /// Every beep in the recording against the moment the frame at its whole second was given to the screen.
    (int Count, double Worst) Beeps(Loopback loopback, float[] heard, long start, List<Shown> shown)
    {
        int count = 0;
        double worst = 0;
        foreach (double beep in loopback.Beeps(heard))
        {
            int near = shown.FindLastIndex(s => Ms(start, s.At) / 1000 <= beep);
            if (near < 1) continue;
            int second = (int)Math.Round(_index.TimeOf(shown[near].Frame) - _zero), frame = _index.FrameAt(_zero + second + 0.0005);
            // The frame comes round again and again: the showing nearest to the beep counts. If the frame itself was
            // left out that time (a busy graphics card), the nearest frame that was shown stands in, by its own time.
            double offset = shown.Where(s => Math.Abs(s.Frame - frame) <= 3 && Math.Abs(beep * 1000 - Ms(start, s.At)) < 500)
                .OrderBy(s => Math.Abs(s.Frame - frame)).ThenBy(s => Math.Abs(beep * 1000 - Ms(start, s.At)))
                .Select(s => beep * 1000 - Ms(start, s.At) + (_index.TimeOf(s.Frame) - _index.TimeOf(frame)) * 1000).DefaultIfEmpty(double.NaN).First();
            if (double.IsNaN(offset)) continue;
            count++;
            worst = Math.Abs(offset) > Math.Abs(worst) ? offset : worst;
        }
        return (count, worst);
    }

    void CheckSound()
    {
        using var loopback = new Loopback();
        int rate = loopback.Rate, fps = (int)Math.Round(_index.Fps);
        test.Line($"Sound across turns, recorded from: {loopback.Description}");
        bool beepClip = _index.Path.Replace('/', '\\').Contains(@"\av\"), alone = WaitAlone(); // the clips in testclips\av have a beep at every whole second
        (_player.Muted, _player.Volume) = (false, TestVolume);
        long quiet = Stopwatch.GetTimestamp();
        Thread.Sleep(600);
        float noise = Peak(loopback.Between(quiet, Stopwatch.GetTimestamp())), gain = 0;
        test.Line($"Loudest sample of other programs before the test: {noise:G3}");

        // A loop range with two beeps in it, of a length at which the tone does not happen to fit together at the turn.
        int start = _index.FrameAt(_zero + 2.5) + 1, length = fps * 5 / 3;
        while (length % 3 == 0) length++;
        int end = start + length - 1, from = _index.FrameAt(_zero + 2.2);
        double at = _index.TimeOf(end + 1), to = _index.TimeOf(start);
        const int count = 10;
        _player.SetLoopRange(start, end);
        test.GoTo(from);
        var turns = TurnsNow;
        long began = 0, stopped = 0;
        List<Shown> shown = Record(() =>
        {
            began = Stopwatch.GetTimestamp();
            _player.Play();
            int seen = 0, before = from;
            TestHooks.WaitUntil(() => { int now = _player.ShownFrame; if (now < before) seen++; before = now; return seen == count && now > start + fps / 2; }, $"{count} turns", 120);
            stopped = Stopwatch.GetTimestamp();
            _player.Pause();
        });
        Thread.Sleep(300);
        float[] heard = loopback.Between(began, stopped);
        float[] reference = Reference(_index.TimeOf(from), [.. Enumerable.Repeat((at, to), count + 1)], rate, heard.Length, out List<int> splices);
        var (ok, text) = Compare(heard, reference, splices, rate, ref gain);
        test.Expect(ok, $"range [{start}..{end}] ({length / _index.Fps:F3} s), {count} turns: {text}");
        var (beeps, worst) = Beeps(loopback, heard, began, shown);
        test.Expect(!beepClip || beeps >= count * 2 && Math.Abs(worst) <= 20, $"  {(beepClip ? $"{beeps} beeps, each within 20 ms of the moment its frame was shown (worst {worst:+0.0;-0.0} ms)" : "(no beeps in this clip)")}; {Gaps(shown).Text}; {TurnCounts(turns)}; {Said(alone && Alone())}");
        test.Line($"  device ran dry {_player.Sound!.Underruns} times; recorder: {loopback.Holes}");
        int dry = _player.Sound.Underruns;
        _player.ClearLoopRange();

        // RepeatVideo: the end of the video and its beginning
        _player.RepeatVideo = true;
        from = FrameAt(_index.TimeOf(_last) - 2.3);
        test.GoTo(from);
        TestHooks.WaitUntil(() => _player.Cache!.Idle, "the cache to fill", 90);
        turns = TurnsNow;
        alone = WaitAlone();
        shown = Record(() =>
        {
            began = Stopwatch.GetTimestamp();
            _player.Play();
            TestHooks.WaitUntil(() => _player.ShownFrame < from && _player.ShownFrame > fps * 5 / 2, "the turn and 2.5 s more", 60);
            stopped = Stopwatch.GetTimestamp();
            _player.Pause();
        });
        Thread.Sleep(300);
        heard = loopback.Between(began, stopped);
        reference = Reference(_index.TimeOf(from), [(EndTime, _zero)], rate, heard.Length, out splices);
        (ok, text) = Compare(heard, reference, splices, rate, ref gain);
        test.Expect(ok, $"RepeatVideo from frame {from} over the end to frame {shown[^1].Frame}: {text}");
        (beeps, worst) = Beeps(loopback, heard, began, shown);
        test.Expect(!beepClip || beeps >= 4 && Math.Abs(worst) <= 20, $"  {(beepClip ? $"{beeps} beeps, each within 20 ms of its frame (worst {worst:+0.0;-0.0} ms)" : "(no beeps in this clip)")}; {Gaps(shown).Text}; {TurnCounts(turns)}; {Said(alone && Alone())}");
        test.Line($"  device ran dry {_player.Sound.Underruns - dry} times; recorder: {loopback.Holes}");
        dry = _player.Sound.Underruns;
        _player.RepeatVideo = false;

        // A skip while playing: the sound fades, and starts again at the new place
        from = _index.FrameAt(_zero + 5.3);
        test.GoTo(from);
        long skipped = 0;
        int landing = -1;
        shown = Record(() =>
        {
            began = Stopwatch.GetTimestamp();
            _player.Play();
            Thread.Sleep(900);
            skipped = Stopwatch.GetTimestamp();
            _player.Skip(10);
            landing = _player.LastSkip.To;
            TestHooks.WaitUntil(() => _player.ShownFrame > landing + fps * 3 / 2, "1.5 s after the skip");
            stopped = Stopwatch.GetTimestamp();
            _player.Pause();
        });
        Thread.Sleep(300);
        float[] first = loopback.Between(began, skipped + Stopwatch.Frequency / 10), second = loopback.Between(skipped + Stopwatch.Frequency / 10, stopped);
        // The first part runs on into the fade and the silence after the skip: against the file as if it had played on.
        // (The match with the file is taken up to the skip only: after it the sound fades and is silent.)
        var (ok1, text1) = Compare(first, Reference(_index.TimeOf(from), [], rate, first.Length, out _), [], rate, ref gain, first.Length - rate / 10);
        var (ok2, text2) = Compare(second, Reference(_index.TimeOf(landing), [], rate, second.Length, out _), [], rate, ref gain);
        float[] tail = loopback.Between(skipped, skipped + Stopwatch.Frequency / 10);
        double gone = (Array.FindLastIndex(tail, s => Math.Abs(s) > Math.Max(noise, Peak(first) * 0.001f)) + 1) * 1000.0 / rate;
        test.Expect(ok1, $"skip +10 s while playing ({_player.LastSkip.From} -> {landing}), before it and through the fade: {text1}");
        test.Expect(ok2 && gone < 60, $"  after it: {text2}; the old sound was gone {gone:F1} ms after the skip");
        (beeps, worst) = Beeps(loopback, loopback.Between(began, stopped), began, shown);
        test.Expect(!beepClip || beeps >= 2 && Math.Abs(worst) <= 20, beepClip ? $"  {beeps} beeps, each within 20 ms of its frame (worst {worst:+0.0;-0.0} ms)" : "  (no beeps in this clip)");
        test.Line($"  device ran dry {_player.Sound.Underruns - dry} times (a gap that is not the player's: the sound thread did not get its turn in time); recorder: {loopback.Holes}; {Said(Alone())}");
        test.Line();
    }
}
