using System.Diagnostics;
using System.Windows.Input;
using FramePlayer.Engine;
using FramePlayer.Ui;

namespace FramePlayer.Testing;

/// Steps through the file in different patterns and measures how long each step takes to appear.
sealed class SelfTest(BareWindow window, TestHooks test)
{
    readonly Player _player = window.Player;
    readonly List<string> _slow = [];

    /// What each phase measured: steps, misses, and ms from the step to its draw call (average, 95 %, longest).
    public readonly List<(string Name, int Steps, int Misses, double Avg, double P95, double Max)> Phases = [];

    public void Run()
    {
        test.Line(test.FileInfo());
        int middle = _player.FrameCount / 2;
        var clock = Stopwatch.StartNew();
        test.GoTo(middle);
        double shown = clock.Elapsed.TotalMilliseconds;
        FrameCache cache = _player.Cache!;
        TestHooks.WaitUntil(() => cache.Idle, "the cache to fill");
        test.Line($"Jump to frame {middle}: shown after {shown:F0} ms, cache settled after {clock.Elapsed.TotalMilliseconds:F0} ms, window {cache.Window}");
        test.Line();
        test.Line("'issued' = step to draw call issued (the step latency). 'gpu' = step to GPU finished drawing it. 'present' = longest Present call.");
        test.Line("phase                          steps misses | issued avg    p95    max | gpu avg    p95    max | present |  steps/s | frames");
        _player.MeasureGpu = true;

        Paced("a) 300 forward @30/s", 300, 30, _ => 1);
        Paced("b) 300 back @30/s", 300, 30, _ => -1);
        Paced("c) 300 back @60/s", 300, 60, _ => -1);
        Paced("d) 600 forward @60/s", 600, 60, _ => 1);
        Paced("e) 200 alternating 5/5 @30/s", 200, 30, i => i / 5 % 2 == 0 ? 1 : -1);
        Paced("f) 300 back, no pacing", 300, 0, _ => -1);
        Paced("g) 300 forward, no pacing", 300, 0, _ => 1);
        Held("h) Ctrl held forward 3 s", 3, Key.Right, 1, ctrl: true);
        Held("i) Ctrl held back 3 s", 3, Key.Left, -1, ctrl: true);
        Held("j) plain held forward 2 s", 2, Key.Right, 1, ctrl: false);
        Held("k) single Ctrl press", 0.05, Key.Left, -1, ctrl: true);
        for (int i = 0; i < 4; i++) Turns($"m{i + 1} Ctrl, sudden turns", _player.FrameCount / 3 + i * 37);
        _player.MeasureGpu = false;
        Dragged("l) 120 jumps @60/s, as from a dragged timeline");

        test.Line();
        test.Line($"Forward fill:  {cache.Forward}");
        test.Line($"Backward fill: {cache.Backward}");
        test.Line("(frames added to the cache per second of continuous filling, seeks and skipped frames included)");
        test.Line();
        test.Line("Steps issued later than 5 ms:");
        foreach (string line in _slow.DefaultIfEmpty("  none")) test.Line(line);
        test.Line();
        test.Line("Checks:");
        foreach (var (ok, what) in _checks) test.Expect(ok, what);
    }

    readonly List<(bool, string)> _checks = [];

    void Paced(string name, int steps, double rate, Func<int, int> direction)
    {
        Record(name, rate > 0, () =>
        {
            var pacer = new Pacer(rate > 0 ? rate : 1);
            for (int i = 0; i < steps; i++)
            {
                if (rate > 0) pacer.WaitNext();
                _player.Step(direction(i), Stopwatch.GetTimestamp());
                if (rate == 0) while (_player.ShownFrame != _player.CurrentFrame) Thread.Sleep(0);
            }
        });
    }

    /// Goes through the same key handling as a real key press.
    void Held(string name, double seconds, Key key, int direction, bool ctrl)
    {
        int from = _player.CurrentFrame;
        List<DrawnStep> drawn = Record(name, true, () =>
        {
            window.Dispatcher.Invoke(() => window.Commands.KeyDown(key, ctrl, false));
            Thread.Sleep(TimeSpan.FromSeconds(seconds));
            window.Dispatcher.Invoke(() => window.Commands.KeyUp(key));
            Thread.Sleep(200); // a started group of 3 is finished
        });
        bool unbroken = drawn.Select((d, i) => d.Frame == from + direction * (i + 1)).All(ok => ok);
        _checks.Add((unbroken, $"{name[..2]} {drawn.Count} frames drawn, every one in order, none skipped or repeated"));
        if (ctrl) _checks.Add((drawn.Count % 3 == 0, $"{name[..2]} whole groups of 3"));
        if (seconds < 0.25) { _checks.Add((drawn.Count == 3, $"{name[..2]} one press shows 3 frames")); return; }

        // The rate once repeating has begun (after the first press and its 250 ms pause).
        var steady = drawn.Skip(ctrl ? 3 : 1).ToList();
        double rate = (steady.Count - 1) / Seconds(steady[0], steady[^1]), wanted = ctrl ? 90 : 30;
        var gaps = steady.Zip(steady.Skip(1), (a, b) => Seconds(a, b) * 1000).ToList();
        _checks.Add((Math.Abs(rate - wanted) < wanted * 0.02, $"{name[..2]} steady rate {rate:F1}/s; time between draws min {gaps.Min():F1} / max {gaps.Max():F1} ms"));

        static double Seconds(DrawnStep a, DrawnStep b) => Stopwatch.GetElapsedTime(a.Time, b.Time).TotalSeconds;
    }

    /// Scrubs back and forth without a pause at the turns, when the cache is still arranged for the old direction.
    void Turns(string name, int start)
    {
        test.GoTo(start);
        TestHooks.WaitUntil(() => _player.Cache!.Idle, "the cache to fill");
        List<DrawnStep> drawn = Record(name, true, () =>
        {
            foreach (var (key, seconds) in new[] { (Key.Right, 2.5), (Key.Left, 5), (Key.Right, 2), (Key.Left, 1.5) })
            {
                window.Dispatcher.Invoke(() => window.Commands.KeyDown(key, true, false));
                Thread.Sleep(TimeSpan.FromSeconds(seconds));
                window.Dispatcher.Invoke(() => window.Commands.KeyUp(key));
            }
            Thread.Sleep(200);
        });
        _checks.Add((drawn.Zip(drawn.Skip(1), (a, b) => Math.Abs(a.Frame - b.Frame)).All(d => d == 1), $"{name[..2]} {drawn.Count} frames drawn, no jumps"));
    }

    void Dragged(string name)
    {
        Thread.Sleep(1000);
        int shown = 0, last = _player.FrameCount - 1, frame = 0;
        _player.StepDrawn = _ => shown++;
        var pacer = new Pacer(60);
        for (int i = 1; i <= 120; i++) // there and back again over the whole file
        {
            pacer.WaitNext();
            frame = i <= 60 ? last * i / 60 : last * (120 - i) / 60 + last / 7;
            _player.Jump(frame);
        }
        var clock = Stopwatch.StartNew();
        TestHooks.WaitUntil(() => _player.ShownFrame == _player.CurrentFrame, "the last jump");
        test.Line($"{name}: {shown} pictures shown on the way, the last one {clock.Elapsed.TotalMilliseconds:F0} ms after the last jump");
        _player.StepDrawn = null;
        _checks.Add((_player.ShownFrame == Math.Min(frame, last), $"{name[..2]} landed exactly on the last requested frame"));
    }

    List<DrawnStep> Record(string name, bool judged, Action steps)
    {
        Thread.Sleep(1000);
        FrameCache cache = _player.Cache!;
        StepRun run = StepMeter.Measure(_player, steps, d =>
        {
            if (d.Issued > 5) _slow.Add($"  {name[..2]} frame {d.Frame}: issued after {d.Issued:F1} ms, of which {d.PickedUp:F1} ms until the render thread had it; window {cache.Window}");
        });
        List<DrawnStep> drawn = run.Drawn;
        Phases.Add((name, drawn.Count, run.Misses, drawn.Average(d => d.Issued), run.Percentile95(d => d.Issued), drawn.Max(d => d.Issued)));
        test.Line($"{name,-31}{drawn.Count,5} {run.Misses,6} |    {run.Stats(d => d.Issued)} | {run.Stats(d => d.GpuDone)} | {drawn.Max(d => d.Present),7:F2} | {drawn.Count / run.Seconds,8:F1} | {run.From} -> {run.To}");
        if (judged)
        {
            _checks.Add((run.Misses == 0, $"{name[..2]} {run.Misses} misses"));
            _checks.Add((run.Percentile95(d => d.Issued) < 2, $"{name[..2]} issued p95 under 2 ms"));
        }
        return drawn;
    }
}
