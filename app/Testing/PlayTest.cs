using System.Diagnostics;
using System.IO;
using System.Windows.Input;
using FramePlayer.Engine;
using FramePlayer.Ui;

namespace FramePlayer.Testing;

/// Checks normal playback: speed, sync with the sound clock, stepping afterwards, starting anywhere, and
/// (by recording the output device) the sound itself. Quiet on purpose: volume 1 %, or muted.
sealed class PlayTest(BareWindow window, TestHooks test)
{
    const float TestVolume = 0.01f;
    readonly Player _player = window.Player;

    readonly record struct Shown(int Frame, long At, double SoundTime);

    void Info()
    {
        test.Line(test.FileInfo());
        test.Line($"Sound: {_player.Sound!.Track}");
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

    static double Seconds(long from, long to) => Stopwatch.GetElapsedTime(from, to).TotalSeconds;

    // ---- --playtest ----

    public void PlayThrough()
    {
        Info();
        _player.Muted = true; // the sound clock runs all the same
        VideoIndex index = _player.Index!;
        int last = index.Count - 1;
        double length = index.TimeOf(last) - index.TimeOf(0);
        test.Line();

        List<Shown> shown = Record(() =>
        {
            _player.Play();
            TestHooks.WaitUntil(() => !_player.IsPlaying, "the end", length + 20);
        });
        test.Line($"Sound device: {_player.Sound!.Output}; ran dry {_player.Sound.Underruns} times{(_player.Sound.Trouble is { } t ? "; trouble: " + t : "")}");
        Report(shown, 0);
        double wall = Seconds(shown[0].At, shown[^1].At) + index.TimeOf(shown[0].Frame) - index.TimeOf(0); // frame 0 was on screen before the sound began
        test.Line($"First to last frame: file {length * 1000:F1} ms, wall clock {wall * 1000:F1} ms");
        test.Expect(Math.Abs(wall - length) < 0.020, $"playing took the file's own time, difference {(wall - length) * 1000:+0.0;-0.0} ms (limit 20)");
        test.Expect(_player.ShownFrame == last && _player.CurrentFrame == last, "stopped on the last frame");
        test.Expect(_player.Misses == 0, "0 misses");

        _player.Play();
        TestHooks.WaitUntil(() => _player.ShownFrame is > 0 and < 100, "playing again from the beginning");
        test.Expect(true, "Play at the end starts from the beginning");
        _player.Pause();
        if (length < 8) return;

        // While the cache is refilling: play the moment a far jump has landed.
        foreach (double part in new[] { 0.6, 0.2, 0.75 })
        {
            Thread.Sleep(300);
            int from = (int)(last * part), before = _player.Skipped;
            test.GoTo(from);
            var (lo, hi) = _player.Cache!.Window;
            test.Line();
            test.Line($"Jump to frame {from} and play at once (cache was [{lo}..{hi}]), 3 s:");
            Report(Record(() => { _player.Play(); Thread.Sleep(3000); _player.Pause(); }), before);
        }
    }

    void Report(List<Shown> shown, int skippedBefore)
    {
        VideoIndex index = _player.Index!;
        var late = shown.Select(s => (s.SoundTime - index.TimeOf(s.Frame)) * 1000).Order().ToList();
        var gaps = shown.Zip(shown.Skip(1), (a, b) => Seconds(a.At, b.At) * 1000).ToList();
        test.Line($"Frames shown {shown.Count}, skipped {_player.Skipped - skippedBefore}");
        test.Line($"Shown after its time on the sound clock (ms): avg {late.Average():F2}, p95 {late[(int)(late.Count * 0.95)]:F2}, max {late[^1]:F2}, min {late[0]:F2}");
        test.Line($"Time between frames (ms): min {gaps.Min():F2}, max {gaps.Max():F2}; {gaps.Count(g => g < 1000.0 / 144)} gaps shorter than one refresh of a 144 Hz screen");
        test.Expect(shown.Zip(shown.Skip(1), (a, b) => b.Frame > a.Frame).All(ok => ok), "frames only ever go forward");
    }

    // ---- --playstep ----

    public void StepAfterwards()
    {
        Info();
        _player.Muted = true;
        test.Line();
        foreach (double part in new[] { 0.0, 0.5 })
        {
            int start = (int)(_player.FrameCount * part);
            test.GoTo(start);
            TestHooks.WaitUntil(() => _player.Cache!.Idle, "the cache to fill");
            Play(2);
            int at = _player.CurrentFrame, before = _player.Misses;
            List<Shown> steps = Record(() =>
            {
                var pacer = new Pacer(30);
                for (int i = 0; i < 60; i++) { pacer.WaitNext(); _player.Step(i < 30 ? -1 : 1); }
                Thread.Sleep(100);
            });
            var wanted = Enumerable.Range(1, 30).Select(i => at - i).Concat(Enumerable.Range(-29, 30).Select(i => at + i));
            test.Expect(_player.Misses == before && steps.Select(s => s.Frame).SequenceEqual(wanted),
                $"played from {start}, paused at {at}, 30 back and 30 forward: {_player.Misses - before} misses, every frame shown in order");

            Play(1);
            before = _player.Misses;
            List<Shown> held = Record(() =>
            {
                Thread.Sleep(100);
                window.Dispatcher.Invoke(() => window.Commands.KeyDown(Key.Left, false, false));
                test.Expect(!_player.IsPlaying, "holding a step key pauses playback");
                Thread.Sleep(2000);
                window.Dispatcher.Invoke(() => window.Commands.KeyUp(Key.Left));
                Thread.Sleep(100);
            });
            int turn = held.FindIndex(1, s => s.Frame < held[0].Frame || held.IndexOf(s) > 0 && s.Frame < held[held.IndexOf(s) - 1].Frame);
            var back = held.Skip(turn - 1).ToList();
            test.Expect(_player.Misses == before && back.Zip(back.Skip(1), (a, b) => a.Frame - b.Frame).All(d => d == 1),
                $"play, then hold Left for 2 s: {back.Count - 1} frames back from {back[0].Frame}, none skipped, {_player.Misses - before} misses");
        }
        KeysAndEvents();

        void Play(double seconds)
        {
            int before = _player.ShownFrame;
            _player.Play();
            Thread.Sleep(TimeSpan.FromSeconds(seconds));
            if (_player.ShownFrame <= before) throw new InvalidOperationException("Playback did not move");
            if (seconds < 2) return;
            _player.Pause();
            Thread.Sleep(50);
        }
    }

    void KeysAndEvents()
    {
        int playing = 0, view = 0;
        bool uiThread = true;
        void Count(ref int count) { count++; uiThread &= window.Dispatcher.CheckAccess(); }
        _player.PlayingChanged += () => Count(ref playing);
        _player.ViewChanged += () => Count(ref view);
        Press(Key.Space, false);
        test.Expect(_player.IsPlaying, "Space plays");
        Press(Key.Space, false);
        test.Expect(!_player.IsPlaying && playing == 2, "Space pauses; PlayingChanged came once for each");
        (_player.Muted, _player.Volume) = (false, 0.5);
        Press(Key.M, false);
        test.Expect(_player.Muted, "M mutes");
        Press(Key.Up, true);
        test.Expect(Math.Abs(_player.Volume - 0.55) < 1e-9, "Ctrl+Up: volume 50 % -> 55 %");
        Press(Key.Down, true);
        Press(Key.Down, true);
        test.Expect(Math.Abs(_player.Volume - 0.45) < 1e-9, "Ctrl+Down twice: 45 %");
        Press(Key.Up, false);
        test.Expect(Math.Abs(_player.Volume - 0.45) < 1e-9, "Up without Ctrl does nothing");

        bool start = _player is { IsPanReset: true, IsZoomReset: true };
        _player.ResetPan(); // nothing to do, so no event
        _player.ZoomAt(4, 100, 100);
        bool zoomed = _player is { IsPanReset: false, IsZoomReset: false };
        _player.ResetPan();
        bool centred = _player is { IsPanReset: true, IsZoomReset: false };
        _player.ResetZoom();
        Thread.Sleep(100);
        test.Expect(start && zoomed && centred && _player.IsZoomReset && view == 3, $"IsPanReset and IsZoomReset follow the view; ViewChanged came {view} times for 3 changes");
        test.Expect(uiThread, "all events arrived on the UI thread");

        void Press(Key key, bool ctrl)
        {
            window.Dispatcher.Invoke(() => { window.Commands.KeyDown(key, ctrl, false); window.Commands.KeyUp(key); });
            Thread.Sleep(100);
        }
    }

    // ---- --soundtest (the clips in testclips\av only: a tone with a beep at every whole second) ----

    public void RecordSound()
    {
        Info();
        VideoIndex index = _player.Index!;
        double zero = index.TimeOf(0);
        using var loopback = new Loopback();
        test.Line($"Recording from: {loopback.Description}");
        _player.Volume = TestVolume;
        long t0 = Stopwatch.GetTimestamp();
        Thread.Sleep(1000);
        float before = Peak(loopback.Between(t0, Stopwatch.GetTimestamp()));
        test.Line($"Loudest sample of other programs before the test: {before:G3}");
        test.Line();

        // Sync
        var commands = new List<(long At, string What, int Frame)>();
        void Mark(string what) => commands.Add((Stopwatch.GetTimestamp(), what, _player.CurrentFrame));
        long start = Stopwatch.GetTimestamp();
        Mark("Play");
        List<Shown> shown = Record(() => { _player.Play(); Thread.Sleep(10200); });
        long pausedAt = Stopwatch.GetTimestamp();
        Mark("Pause");
        _player.Pause();
        Thread.Sleep(500);
        float[] played = loopback.Between(start, pausedAt);
        test.Line("Beep in the recorded output against the moment its frame was given to the screen:");
        var offsets = new List<double>();
        foreach (double beep in loopback.Beeps(played))
        {
            // The beeps lie at whole seconds; which one this is follows from what was on screen.
            int near = shown.FindLastIndex(s => Seconds(start, s.At) <= beep);
            if (near < 0) continue; // the beep at 0 s, whose frame was on screen before
            int second = (int)Math.Round(index.TimeOf(shown[near].Frame) - zero);
            int frame = index.FrameAt(zero + second + 0.0005), at = shown.FindIndex(s => s.Frame >= frame); // the next one if playback had to skip it
            if (at < 0 || second == 0) continue;
            double offset = (beep - Seconds(start, shown[at].At)) * 1000;
            offsets.Add(offset);
            test.Line($"  second {second}: frame {frame}{(at >= 0 && shown[at].Frame != frame ? $" skipped, {shown[at].Frame} shown instead" : "")}, beep {offset:+0.0;-0.0} ms after it (the frame was shown {(shown[at].SoundTime - index.TimeOf(shown[at].Frame)) * 1000:F1} ms after its time)");
        }
        test.Expect(offsets.Count == 10 && offsets.All(o => Math.Abs(o) <= 20), $"{offsets.Count} beeps, all within 20 ms of their frame (avg {offsets.DefaultIfEmpty().Average():+0.0;-0.0} ms, spread {offsets.DefaultIfEmpty().Max() - offsets.DefaultIfEmpty().Min():F1} ms)");

        // Pausing
        float level = Peak(played.AsSpan(played.Length - loopback.Rate / 2));
        double tail = Tail(pausedAt);
        test.Expect(tail < 50, $"after Pause the sound is gone in {tail:F1} ms");
        test.Expect(Peak(loopback.Between(pausedAt + Stopwatch.Frequency / 10, pausedAt + Stopwatch.Frequency / 2)) <= before, "and silent from then on");

        // Playing, and what follows a command given in the middle of it
        Interrupted("a step", () => _player.Step(1));
        Interrupted("a jump", () => _player.Jump(_player.CurrentFrame + 90));
        Interrupted("a held step key", () => { _player.HoldStep(1, false, Stopwatch.GetTimestamp()); Thread.Sleep(400); _player.ReleaseStep(1); });
        void Interrupted(string what, Action command)
        {
            Mark($"Play before {what}");
            _player.Play();
            Thread.Sleep(500);
            long from = Stopwatch.GetTimestamp();
            Mark(what);
            command();
            Thread.Sleep(500);
            double gone = Tail(from);
            float after = Peak(loopback.Between(from + Stopwatch.Frequency / 10, from + Stopwatch.Frequency / 2));
            test.Expect(gone < 50 && after <= before && !_player.IsPlaying, $"{what} while playing: sound gone in {gone:F1} ms, then silence (peak {after:G2})");
        }

        // Muted and volume
        long begin = Stopwatch.GetTimestamp();
        _player.Muted = true;
        Mark("Play muted");
        _player.Play();
        Thread.Sleep(1200);
        long muteEnd = Stopwatch.GetTimestamp();
        float muted = Peak(loopback.Between(begin, muteEnd));
        // Not exactly 0: the sound card's own noise floor may show (around 1e-8) while nothing plays.
        test.Expect(muted < Math.Max(before, 1e-6f), $"muted playing is silent (peak {muted:G3} below 1e-6, before the test {before:G3})");
        Mark("unmute");
        _player.Muted = false;
        Thread.Sleep(400);
        Mark("volume change");
        _player.Volume = TestVolume / 2;
        Thread.Sleep(400);
        Mark("mute");
        _player.Muted = true;
        Thread.Sleep(100);
        Mark("second unmute");
        _player.Muted = false;
        Thread.Sleep(300);
        long half = Stopwatch.GetTimestamp();
        Mark("last Pause");
        _player.Pause();
        Thread.Sleep(200);
        // The beeps are louder than the tone, so they are blanked out for these two.
        float full = Peak(WithoutBeeps(played)), quiet = Peak(WithoutBeeps(loopback.Between(half - Stopwatch.Frequency / 5, half)));
        test.Expect(quiet / full is > 0.45f and < 0.55f, $"loudest tone sample at volume 1 %: {full:G3}, at 0.5 %: {quiet:G3}");
        CheckForClicks();

        // Compares every recorded sample with the file's own sound. Between two samples the output may change by what
        // the file does there, plus one step of a 5 ms ramp; anything more is a click made by the player.
        void CheckForClicks()
        {
            using SoundReader reader = SoundReader.Open(index.Path)!;
            int rate = loopback.Rate, clicks = 0, compared = 0;
            float gain = 0, worst = 0;
            string worstAt = "", firstAt = "";
            for (int c = 0; c < commands.Count; c++)
            {
                if (!commands[c].What.StartsWith("Play")) continue;
                int next = commands.FindIndex(c + 1, n => n.What.StartsWith("Play"));
                long from = commands[c].At, to = next < 0 ? Stopwatch.GetTimestamp() : commands[next].At;
                float[] heard = loopback.Between(from, to), file = new float[heard.Length];
                var stereo = new float[file.Length * 2];
                reader.Seek(index.TimeOf(commands[c].Frame), rate);
                reader.Read(stereo);
                for (int i = 0; i < file.Length; i++) file[i] = stereo[i * 2];

                // Where the file's first sample lies in the recording: the best match around the loudest stretch.
                int loud = Array.FindIndex(heard, s => Math.Abs(s) > level * 0.02f) + rate / 50, lag = 0;
                double best = 0;
                for (int l = 0; l <= Math.Min(loud, rate / 5); l++)
                {
                    double both = 0, h = 0, f = 0;
                    for (int i = loud; i < loud + rate / 4; i += 3) { both += heard[i] * file[i - l]; h += heard[i] * heard[i]; f += file[i - l] * file[i - l]; }
                    if (both / Math.Sqrt(h * f) is var match && match > best) (best, lag) = (match, l);
                }
                if (best < 0.999) { test.Expect(false, $"'{commands[c].What}' does not sound like the file: match {best:F4}"); continue; }
                // Windows' own volume for the device is in the recording too; the first run plays at a constant 1 %.
                if (gain == 0) gain = Peak(heard.AsSpan(loud, rate / 4)) / Peak(file.AsSpan(loud - lag, rate / 4));

                for (int i = Math.Max(1, lag + 1); i < heard.Length; i++)
                {
                    float now = file[i - lag], then = file[i - lag - 1];
                    float allowed = gain * (Math.Abs(now - then) + Math.Max(Math.Abs(now), Math.Abs(then)) / (rate * 0.005f)) * 1.02f + level * 0.002f;
                    float excess = Math.Abs(heard[i] - heard[i - 1]) - allowed;
                    compared++;
                    if (excess <= 0) continue;
                    clicks++;
                    long at = from + (long)(i / (double)rate * Stopwatch.Frequency);
                    var (when, what, _) = commands.FindLast(x => x.At <= at);
                    string place = $"{Seconds(when, at) * 1000:F1} ms after '{what}': recorded x 1e6 {Text(heard, i, 1)}; file {Text(file, i - lag, gain)}; {loopback.PiecesAround(at)}";
                    if (clicks == 1) firstAt = "; first " + place;
                    if (excess > worst) (worst, worstAt) = (excess, "; worst " + place);
                }
            }
            test.Expect(clicks == 0 && compared > rate * 10, $"no clicks: {compared} recorded samples compared with the file, {clicks} jumps the file does not have (device ran dry {_player.Sound!.Underruns} times; recorder: {loopback.Holes}){firstAt}{worstAt}");

            static string Text(float[] samples, int i, float gain) =>
                string.Join(" ", samples[Math.Max(0, i - 4)..Math.Min(samples.Length, i + 4)].Select(s => (s * gain * 1e6).ToString("F0")));
        }

        float[] WithoutBeeps(float[] samples)
        {
            // Peak passes over NaN: no comparison with it is true.
            foreach (double beep in loopback.Beeps(samples))
            {
                int from = Math.Max(0, (int)((beep - 0.01) * loopback.Rate));
                samples.AsSpan(from, Math.Min(samples.Length - from, loopback.Rate * 7 / 100)).Fill(float.NaN);
            }
            return samples;
        }

        double Tail(long from)
        {
            float[] after = loopback.Between(from, from + Stopwatch.Frequency / 2);
            return (Array.FindLastIndex(after, s => Math.Abs(s) > Math.Max(before, level * 0.001f)) + 1) * 1000.0 / loopback.Rate;
        }
    }

    // ---- --startanywhere ----

    public void StartAnywhere()
    {
        Info();
        VideoIndex index = _player.Index!;
        double zero = index.TimeOf(0);
        int last = index.Count - 1;
        bool beeps = index.Path.Replace('/', '\\').Contains(@"\av\");
        using var loopback = new Loopback();
        _player.Volume = TestVolume;
        double[] places = [0, 0.37, 0.81, 0.137, 1 - 0.8 / (index.TimeOf(last) - zero), 0];
        foreach (double part in places)
        {
            int frame = (int)(last * part);
            if (_player.CurrentFrame != frame) test.GoTo(frame);
            Thread.Sleep(200);
            long pressed = Stopwatch.GetTimestamp();
            List<Shown> shown = Record(() => { _player.Play(); Thread.Sleep(1500); _player.Pause(); });
            float[] heard = loopback.Between(pressed, Stopwatch.GetTimestamp());
            int first = Array.FindIndex(heard, s => s != 0);
            double begins = first / (double)loopback.Rate, from = index.TimeOf(frame);
            // The sound clock at the moment the first sample was recorded should read the time of the starting frame.
            double clock = shown[0].SoundTime - (Seconds(pressed, shown[0].At) - begins);
            string line = $"frame {frame} ({from - zero:F3} s): first sample {begins * 1000:F0} ms after Play, sound clock then {(clock - from) * 1000:+0.0;-0.0} ms from the frame's time";
            bool ok = first >= 0 && Math.Abs(clock - from) < 1 / index.Fps + 0.005;
            if (beeps)
            {
                double next = Math.Ceiling(from - zero - 1e-6) - (from - zero);
                var found = loopback.Beeps(heard);
                if (part == 0) // the file begins with a beep
                {
                    line += "; beeps at " + string.Join(", ", found.Select(b => $"{(b - begins) * 1000:F1} ms"));
                    ok &= found.Count == 2 && Math.Abs(found[0] - begins) < 0.01 && Math.Abs(found[1] - begins - 1) < 0.01;
                }
                else if (next < 1.4 && from + next < index.TimeOf(last))
                {
                    double off = found.Count == 0 ? double.NaN : (found[0] - begins - next) * 1000;
                    line += $"; next beep {off:+0.0;-0.0} ms from where the file has it";
                    ok &= found.Count >= 1 && Math.Abs(off) < 10;
                }
            }
            test.Expect(ok, line);
        }
    }

    // ---- --stress ----

    public void Stress(string other)
    {
        Info();
        _player.Muted = true;
        for (int i = 0; i < 200; i++)
        {
            if (_player.IsPlaying) _player.Pause(); else _player.Play();
            Thread.Sleep(i % 4 * 5);
        }
        test.Expect(!_player.IsPlaying, "200 quick play/pause toggles");
        Moves("plays afterwards");

        for (int i = 0; i < 6; i++)
        {
            _player.Play();
            Thread.Sleep(300);
            string path = i % 2 == 0 ? other : test.FilePath;
            _player.Open(path);
            TestHooks.WaitUntil(() => _player.Path == path && _player.ShownFrame >= 0, "the other file");
            if (_player.IsPlaying) test.Expect(false, "a newly opened file is paused");
            Thread.Sleep(100);
        }
        test.Expect(true, "another file opened while playing, 6 times: opens paused");
        Moves("plays afterwards");

        Sound sound = _player.Sound!;
        if (sound.HasAudio)
        {
            _player.Play();
            for (int i = 0; i < 5; i++)
            {
                Thread.Sleep(400);
                double before = sound.Time(Stopwatch.GetTimestamp(), out _);
                int frame = _player.ShownFrame;
                sound.DeviceChanged();
                Thread.Sleep(400);
                double moved = sound.Time(Stopwatch.GetTimestamp(), out bool running) - before;
                test.Expect(running && _player.ShownFrame > frame && moved is > 0.1 and < 0.45, $"default device 'changed' while playing: carries on, clock moved {moved * 1000:F0} ms in 400 ms ({sound.Output})");
            }
            var real = SoundOutput.PickDevice;
            SoundOutput.PickDevice = _ => null;
            sound.DeviceChanged();
            Thread.Sleep(500);
            Moves($"every device gone ({sound.Output})");
            SoundOutput.PickDevice = _ => throw new System.Runtime.InteropServices.COMException("made to fail", unchecked((int)0x88890004));
            sound.DeviceChanged();
            Thread.Sleep(500);
            Moves("the device refuses to open");
            SoundOutput.PickDevice = real;
            sound.DeviceChanged();
            Thread.Sleep(500);
            Moves($"device back ({sound.Output})");
        }

        _player.Play();
        Thread.Sleep(300);
        _player.Close();
        TestHooks.WaitUntil(() => _player.Index == null, "closing");
        test.Expect(!_player.IsPlaying, "closed while playing");
        _player.Open(test.FilePath);
        TestHooks.WaitUntil(() => _player.ShownFrame >= 0, "opening again");
        _player.Play(); // and the program ends while playing
        Thread.Sleep(300);

        void Moves(string what)
        {
            if (!_player.IsPlaying) _player.Play();
            int from = _player.ShownFrame;
            Thread.Sleep(600);
            test.Expect(_player.ShownFrame > from, $"{what}: {_player.ShownFrame - from} frames on in 600 ms");
        }
    }

    static float Peak(ReadOnlySpan<float> samples)
    {
        float peak = 0;
        foreach (float s in samples) if (Math.Abs(s) > peak) peak = Math.Abs(s);
        return peak;
    }
}
