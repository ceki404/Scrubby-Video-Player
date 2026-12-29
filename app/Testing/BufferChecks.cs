using System.Diagnostics;
using System.Security.Cryptography;
using FramePlayer.Core;
using FramePlayer.Engine;

namespace FramePlayer.Testing;

/// --buffertest PART: the changeable frame buffer. PART = limits | storm | small | routine | all.
///   limits   the graphics card's facts, measured memory per frame, sizes the card does not have (real and pretended cards, a full card)
///   storm    200 size changes at random moments while stepping, scrubbing and playing; every picture checked; memory afterwards
///   small    the playback-only size: memory, playing through changes of mode
///   routine  the test the user can run: twice to the end, cancelled at three moments, interrupted, started twice
///   sweep    (not part of all) the routine's patterns at every quarter GB up to 4 GB: where late steps begin
sealed class BufferChecks(BareWindow window, TestHooks test)
{
    const long Mb = BufferPlan.Mb, Gb = BufferPlan.Gb;
    readonly Player _player = window.Player;
    VideoIndex _index = null!;
    long _perFrame;

    /// How far two readings of the graphics memory may lie apart and still be "the same": the engine keeps up to
    /// two textures more than the buffer holds (one spare, one that was on screen last), a window is not always
    /// filled to the last frame, and a picture taken for a check is freed a moment later.
    long Slack => 4 * _perFrame + 16 * Mb;

    public void Run(string part)
    {
        _index = _player.Index!;
        _perFrame = _player.Cache!.BytesPerFrame;
        _player.Muted = true;
        test.Line(test.FileInfo());
        Line(Card("Graphics card", _player.QueryGpu()));
        Line($"Buffer: {Describe(_player.BufferLimits)}; set to {InGb(_player.BufferBytes)}");
        Line(Committed() >= 0 ? "Graphics memory below = what this process has allocated (performance counter 'GPU Process Memory', Total Committed)"
            : "Graphics memory below = this process's usage on the card (no performance counter here); Windows moves idle frames off a crowded card, so it can read low");
        if (part is "limits" or "all") Section("Limits", Limits);
        if (part is "storm" or "all") Section("Storm", Storm);
        if (part is "small" or "all") Section("Small mode", Small);
        if (part is "routine" or "all") Section("The test routine", Routine);
        if (part is "sweep") Section("Sweep", Sweep);
    }

    void Section(string name, Action run)
    {
        Line();
        Line($"== {name}");
        var clock = Stopwatch.StartNew();
        run();
        Line($"({name}: {clock.Elapsed.TotalSeconds:F0} s)");
    }

    // ---- limits ----

    void Limits()
    {
        GpuFacts card = _player.QueryGpu();
        BufferLimits real = _player.BufferLimits;
        long before = _player.BufferBytes;
        test.Expect(card.Name.Length > 0 && (card.DedicatedBytes > 0 || card.SharedBytes > 0), $"the card has a name and memory: {card.Name}");
        test.Expect(!card.MemoryKnown || card is { BudgetBytes: > 0, UsageBytes: > 0 }, $"Windows' budget {InGb(card.BudgetBytes)} and this program's usage {InGb(card.UsageBytes)} make sense{(card.MemoryKnown ? "" : " (not reported by this adapter)")}");
        test.Expect(real == BufferPlan.Limits(card.DedicatedBytes, card.SharedBytes) && before >= real.Min && before <= real.Max, "the engine's limits are BufferPlan's for this card, and the size set lies inside them");

        // What a buffered frame really costs on this card, against the formula.
        long small = Math.Min(1 * Gb, real.Max), large = Math.Min(3 * Gb, real.SafeLimit);
        var (usageSmall, framesSmall) = Fill(small);
        var (usageLarge, framesLarge) = Fill(large);
        if (framesLarge > framesSmall)
        {
            double measured = (usageLarge - usageSmall) / (double)(framesLarge - framesSmall);
            Line($"Graphics memory with {framesSmall} frame textures {InMb(usageSmall)}, with {framesLarge} {InMb(usageLarge)}: {measured / Mb:F2} MB a frame measured, {_perFrame / (double)Mb:F2} MB by the formula");
            Line($"Used besides the buffered frames (decoder's own pictures, window, one spare frame): {InMb(usageSmall - (long)(framesSmall * measured))}");
            test.Expect(Math.Abs(measured / _perFrame - 1) < 0.05, $"a buffered frame takes what BufferPlan.BytesPerFrame says, to within 5 % ({(measured / _perFrame - 1) * 100:+0.0;-0.0} %)");
            var (usageAgain, framesAgain) = Fill(small);
            long expected = usageSmall + (framesAgain - framesSmall) * _perFrame;
            test.Expect(Math.Abs(usageAgain - expected) < Slack, $"back at {InGb(small)}: {framesAgain} frame textures take {InMb(usageAgain)} ({InMb(expected)} expected from the first time)");
        }
        else Line($"The whole video ({_index.Count} frames) fits in {InGb(small)}: memory per frame not measured");

        // More than the card has, and less than the minimum.
        _player.SetBuffer(before);
        BufferChange much = _player.SetBuffer(64 * Gb);
        _player.SetBuffer(before); // at once: nothing that large is to be filled on a card others are using
        test.Expect(much.AppliedBytes == real.Max && much.Note != null, $"64 GB asked on the real card: set to {InGb(much.AppliedBytes)}; \"{much.Note}\"");
        BufferChange little = _player.SetBuffer(1);
        test.Expect(little.AppliedBytes == real.Min && little.Note != null, $"1 byte asked: set to {InGb(little.AppliedBytes)}; \"{little.Note}\"");
        BufferChange fine = _player.SetBuffer(before);
        test.Expect(fine is { Note: null } && fine.AppliedBytes == before, "a size inside the limits is taken as it is, without a note");
        Settle();

        // Smaller cards, pretended: the size follows the card, and asking for more does no harm.
        foreach (var (dedicated, shared) in new[] { (2 * Gb, 16 * Gb), (4 * Gb, 16 * Gb), (128 * Mb, 8 * Gb), (0, 2 * Gb), (0, 0) })
        {
            _player.PretendCard((dedicated, shared));
            BufferLimits limits = _player.BufferLimits;
            long start = _player.BufferBytes;
            BufferChange asked = _player.SetBuffer(8 * Gb);
            Settle();
            BufferStatus status = _player.Buffer;
            int frames = BufferPlan.Frames(limits.Max, _index.Width, _index.Height, _index.TenBit, _index.Count);
            bool steps = StepsWork();
            test.Expect(limits == BufferPlan.Limits(dedicated, shared) && start == limits.Default && asked.AppliedBytes == limits.Max && asked.Note != null
                && status.Frames == frames && !status.OutOfMemory && steps,
                $"card with {InGb(dedicated)} + {InGb(shared)} shared: starts at {InGb(start)}; 8 GB asked gives {InGb(asked.AppliedBytes)} = {status.Frames} frames, stepping works; \"{asked.Note}\"");
        }
        _player.PretendCard(null);
        test.Expect(_player.BufferLimits == real && _player.BufferBytes == real.Default, "the real card is back");

        // The card is full before the size is reached: the engine keeps what it got.
        _player.SetBuffer(real.Min);
        Settle();
        int limit = _player.Buffer.Frames + 24, wanted = BufferPlan.Frames(2 * Gb, _index.Width, _index.Height, _index.TenBit, _index.Count);
        if (wanted > limit)
        {
            int changed = 0;
            void Count() => changed++;
            _player.BufferChanged += Count;
            FrameCache.TestTextureLimit = limit;
            _player.SetBuffer(2 * Gb);
            Settle();
            BufferStatus full = _player.Buffer;
            bool steps = StepsWork();
            window.Dispatcher.Invoke(() => { }); // posted events
            test.Expect(full is { OutOfMemory: true } && full.Frames == limit - 1 && steps && changed >= 2,
                $"card 'full' after {limit} textures while {wanted} frames were wanted: no failure, buffer holds {full.Frames} frames, OutOfMemory is reported, BufferChanged came {changed} times, stepping works");
            FrameCache.TestTextureLimit = int.MaxValue;
            _player.SetBuffer(real.Min);
            _player.SetBuffer(2 * Gb);
            Settle();
            _player.BufferChanged -= Count;
            test.Expect(_player.Buffer is { OutOfMemory: false } now && now.Frames == wanted, $"room again: the same size holds {_player.Buffer.Frames} frames");
        }
        else Line("The video is too short to fill 2 GB: the full-card check was skipped");
        _player.SetBuffer(before);
        Settle();
    }

    (long Usage, int Frames) Fill(long bytes)
    {
        _player.SetBuffer(bytes);
        test.GoTo(_index.Count / 2);
        Settle();
        return (Allocated(), _player.Cache!.TestTextures);
    }

    /// 15 steps back and 15 forward arrive, one frame at a time.
    bool StepsWork()
    {
        int from = _player.CurrentFrame;
        bool ok = true;
        for (int i = 0; i < 30; i++)
        {
            int to = _player.CurrentFrame + (i < 15 ? -1 : 1);
            _player.Step(i < 15 ? -1 : 1);
            TestHooks.WaitUntil(() => _player.ShownFrame == _player.CurrentFrame, "a step");
            ok &= _player.ShownFrame == Math.Clamp(to, 0, _index.Count - 1);
        }
        return ok && _player.CurrentFrame == from;
    }

    // ---- storm ----

    void Storm()
    {
        BufferLimits limits = _player.BufferLimits;
        long before = _player.BufferBytes;
        int mid = _index.Count / 2, span = Math.Min(300, mid - 5), a = mid - span, b = mid + span, edge = Math.Min(150, span / 2);

        // What every frame in the range looks like in the window, from a calm pass forward.
        var reference = new Dictionary<int, string>();
        test.GoTo(a);
        for (int f = a; f <= b; f++)
        {
            if (f > a) { _player.Step(1); TestHooks.WaitUntil(() => _player.ShownFrame == f, $"frame {f}"); }
            reference[f] = Hash(test.Capture(f, true));
        }
        Line($"Reference: frames {a}..{b} as the window shows them, {reference.Values.Distinct().Count()} different pictures of {reference.Count}");
        test.GoTo(mid);
        Settle();
        var (usageBefore, besidesBefore) = Memory();
        int framesBefore = _player.Buffer.Frames;

        // Sizes from the smallest to as large as the card can take tonight without crowding others out.
        GpuFacts card = _player.QueryGpu();
        long room = card.MemoryKnown ? card.BudgetBytes - (card.UsageBytes - framesBefore * _perFrame) - Gb : limits.SafeLimit;
        long[] sizes = [.. new[] { Gb / 4, Gb / 2, Gb, 3 * Gb / 2, 2 * Gb, 3 * Gb, 4 * Gb, 6 * Gb }.Where(s => s <= Math.Min(room, limits.Max))];
        Line($"Sizes used: {string.Join(", ", sizes.Select(InGb))} and the playback-only size ({BufferPlan.PlaybackFrames(_index.Fps)} frames); budget {InGb(card.BudgetBytes)}, graphics memory before {InMb(usageBefore)}");

        const int Seed = 20261228;
        var random = new Random(Seed);
        var drawn = new List<int>();
        int changes = 0, pictures = 0, unchecked_ = 0, segments = 0, smallToggles = 0, jumps = 0;
        var wrong = new List<string>();
        var broken = new List<string>();
        int missesBefore = _player.Misses;
        _player.StepDrawn = d => { lock (drawn) drawn.Add(d.Frame); };

        void Change()
        {
            if (random.Next(6) == 0) { _player.SmallBuffer = !_player.SmallBuffer; smallToggles++; }
            else _player.SetBuffer(sizes[random.Next(sizes.Length)]);
            changes++;
        }
        void Picture()
        {
            if (_player.Capture(true).Result is not (int frame, PictureData picture)) return;
            if (!reference.TryGetValue(frame, out string? expected)) { unchecked_++; return; }
            pictures++;
            if (Hash(picture) != expected) wrong.Add($"frame {frame} with {_player.Buffer}");
        }

        while (changes < 200)
        {
            int at = _player.CurrentFrame, kind = random.Next(5); // 0, 1: a held step key; 2, 3: Ctrl with it; 4: playing
            int direction = at > b - edge ? -1 : at < a + edge ? 1 : random.Next(2) * 2 - 1;
            double seconds = 0.4 + random.NextDouble();
            if (kind == 4 && at > b - edge * 4 / 3) test.GoTo(a + random.Next(edge / 2));
            lock (drawn) drawn.Clear();
            if (kind == 4) _player.Play(); else _player.HoldStep(direction, kind >= 2, Stopwatch.GetTimestamp());
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < seconds && changes < 200)
            {
                Thread.Sleep(random.Next(15, 180));
                Change();
                if (random.Next(2) == 0) { Thread.Sleep(random.Next(0, 25)); Picture(); }
            }
            if (kind == 4) _player.Pause(); else _player.ReleaseStep(direction);
            Thread.Sleep(random.Next(0, 300)); // sometimes the next one starts before the last group of three is through
            segments++;

            // No frame may be left out or shown out of order, whatever happened to the buffer meanwhile.
            int[] frames;
            lock (drawn) frames = [.. drawn];
            for (int i = 1; i < frames.Length; i++)
            {
                int step = frames[i] - frames[i - 1];
                if (kind == 4 ? step > 0 : step == direction) continue;
                broken.Add($"{(kind == 4 ? "playing" : kind >= 2 ? "Ctrl held" : "held")} {direction:+0;-0}: frame {frames[i - 1]} was followed by {frames[i]}");
                break;
            }

            if (random.Next(5) == 0)
            {
                // A jump with a size change on either side of it.
                Change();
                int to = a + edge + random.Next(b - a - 2 * edge);
                _player.Jump(to);
                Change();
                jumps++;
                TestHooks.WaitUntil(() => _player.ShownFrame == to && _player.CurrentFrame == to, $"the jump to {to}");
                Picture();
            }
        }
        _player.Pause();
        _player.ReleaseStep(1);
        _player.ReleaseStep(-1);
        TestHooks.WaitUntil(() => _player.ShownFrame == _player.CurrentFrame, "the last step");
        Thread.Sleep(50);
        _player.StepDrawn = null;
        Picture();
        int misses = _player.Misses - missesBefore;

        Line($"Seed {Seed}: {changes} changes ({smallToggles} of them the playback-only size on or off) in {segments} stretches of held stepping, Ctrl scrubbing and playing, {jumps} jumps");
        Line($"Steps that had to wait for the decoder: {misses} (expected when the buffer shrinks under a scrub)");
        test.Expect(changes == 200, "200 size changes, no crash, no failure reported by the player");
        test.Expect(wrong.Count == 0 && pictures >= 50, $"{pictures} pictures taken off the screen in the middle of it, each identical to its frame's reference ({unchecked_} outside the reference range){(wrong.Count > 0 ? ": WRONG " + string.Join("; ", wrong.Take(5)) : "")}");
        test.Expect(broken.Count == 0, $"every stretch showed its frames in order, none left out{(broken.Count > 0 ? ": " + string.Join("; ", broken.Take(5)) : "")}");

        // Afterwards: the size set before, the same place, and the graphics memory of before.
        _player.SmallBuffer = false;
        _player.SetBuffer(before);
        test.GoTo(mid);
        Settle();
        Thread.Sleep(1000);
        var (usageAfter, besidesAfter) = Memory();
        int textures = _player.Cache!.TestTextures;
        test.Expect(_player.Buffer.Frames == framesBefore && textures <= framesBefore + 2 && Level(besidesAfter, besidesBefore),
            $"graphics memory back to the start level: before {InMb(usageBefore)}, after {InMb(usageAfter)} with {textures} frame textures for a buffer of {_player.Buffer.Frames} frames again; besides the frame textures {InMb(besidesBefore)} before, {InMb(besidesAfter)} after");
        test.Expect(Hash(test.Capture(mid, true)) == reference[mid] && StepsWork(), "the picture is right and stepping works afterwards");

        // Many changes with nothing else going on: memory must follow each one, not pile up.
        for (int i = 0; i < 40; i++)
        {
            _player.SetBuffer(sizes[i % sizes.Length]);
            if (i % 4 == 0) Settle(); else Thread.Sleep(random.Next(0, 120));
        }
        _player.SetBuffer(sizes[0]);
        Settle();
        Thread.Sleep(1000);
        var (usageSmallest, besidesSmallest) = Memory();
        int framesSmallest = _player.Buffer.Frames;
        _player.SetBuffer(before);
        Settle();
        Thread.Sleep(1000);
        var (usageEnd, besidesEnd) = Memory();
        test.Expect(Level(besidesSmallest, besidesBefore) && Level(besidesEnd, besidesBefore),
            $"40 more changes while paused: at {InGb(sizes[0])} ({framesSmallest} frames) the graphics memory is {InMb(usageSmallest)}, back at {InGb(before)} it is {InMb(usageEnd)}; besides the frame textures {InMb(besidesSmallest)} and {InMb(besidesEnd)} ({InMb(besidesBefore)} at the start)");
    }

    static string Hash(PictureData picture) => Convert.ToHexString(SHA256.HashData(picture.Bgrx));

    // ---- small mode ----

    void Small()
    {
        int mid = _index.Count / 2, last = _index.Count - 1;
        test.GoTo(mid);
        Settle();
        var (usageFull, besidesFull) = Memory();
        int framesFull = _player.Buffer.Frames, wanted = BufferPlan.PlaybackFrames(_index.Fps);

        _player.SmallBuffer = true;
        Settle();
        Thread.Sleep(1000);
        var (usageSmall, besidesSmall) = Memory();
        BufferStatus status = _player.Buffer;
        var (lo, hi) = _player.Cache!.Window;
        Line($"Playback-only: {status.Frames} frames = {InMb(status.BytesHeld)} instead of {framesFull} frames = {InMb(framesFull * _perFrame)}; graphics memory {InMb(usageFull)} -> {InMb(usageSmall)}; window [{lo}..{hi}] around frame {mid}");
        test.Expect(status is { Small: true } && status.Frames == Math.Min(wanted, Math.Max(BufferPlan.MinFrames, _index.Count)) && lo == mid - BufferPlan.PlaybackBehind && hi == Math.Min(last, lo + status.Frames - 1),
            $"the buffer holds BufferPlan.PlaybackFrames = {wanted} frames: the neighbours behind, the rest ahead");
        test.Expect(_player.Cache!.TestTextures <= status.Frames + 2 && Level(besidesSmall, besidesFull),
            $"graphics memory went down by {InMb(usageFull - usageSmall)}: {_player.Cache!.TestTextures} frame textures are left; besides them {InMb(besidesFull)} before, {InMb(besidesSmall)} now");

        // Playing with the mode switched on and off underneath it.
        var shown = new List<int>();
        _player.StepDrawn = d => shown.Add(d.Frame);
        int skippedBefore = _player.Skipped;
        test.GoTo(Math.Max(0, mid - 300));
        double seconds = Math.Min(5, (_index.TimeOf(last) - _index.TimeOf(_player.CurrentFrame)) * 0.8);
        _player.Play();
        var clock = Stopwatch.StartNew();
        int toggles = 0;
        while (clock.Elapsed.TotalSeconds < seconds)
        {
            Thread.Sleep(250);
            _player.SmallBuffer = !_player.SmallBuffer;
            toggles++;
        }
        _player.Pause();
        Thread.Sleep(50);
        _player.StepDrawn = null;
        int skipped = _player.Skipped - skippedBefore;
        bool unbroken = shown.Zip(shown.Skip(1), (x, y) => y - x).All(d => d == 1);
        test.Expect(skipped == 0 && unbroken && shown.Count > seconds * _index.Fps * 0.9,
            $"played {seconds:F1} s while the mode was switched {toggles} times: {shown.Count} frames shown, {(unbroken ? "every one in order" : "NOT all in order")}, {skipped} skipped");

        // A jump far away and Play at once, in the small mode.
        _player.SmallBuffer = true;
        Settle();
        skippedBefore = _player.Skipped;
        shown.Clear();
        _player.StepDrawn = d => shown.Add(d.Frame);
        int target = last / 5;
        test.GoTo(target);
        _player.Play();
        Thread.Sleep(2000);
        _player.Pause();
        Thread.Sleep(50);
        _player.StepDrawn = null;
        var played = shown.SkipWhile(f => f != target).ToList();
        test.Expect(_player.Skipped == skippedBefore && played.Zip(played.Skip(1), (x, y) => y - x).All(d => d == 1) && played.Count > 1.6 * _index.Fps,
            $"small mode: jump to frame {target} and play at once for 2 s: {played.Count} frames in order, {_player.Skipped - skippedBefore} skipped");
        test.Expect(StepsWork(), "small mode: single steps back and forward still arrive (they may wait for the decoder)");

        _player.SmallBuffer = false;
        test.GoTo(mid);
        Settle();
        Thread.Sleep(1000);
        var (usageEnd, besidesEnd) = Memory();
        test.Expect(_player.Buffer is { Small: false } && _player.Buffer.Frames == framesFull && Level(besidesEnd, besidesFull),
            $"mode off: {_player.Buffer.Frames} frames again, graphics memory {InMb(usageEnd)}, besides the frame textures {InMb(besidesEnd)}");
    }

    // ---- sweep: where late steps begin ----

    /// The routine's patterns at closely spaced sizes, each to the end, twice: how small can the buffer get?
    void Sweep()
    {
        BufferLimits limits = _player.BufferLimits;
        long[] sizes = [.. Enumerable.Range(2, 23).Select(i => i * Gb / 4).Where(s => s <= Math.Min(4 * Gb, limits.SafeLimit) && s / _perFrame < _index.Count && s / _perFrame >= BufferPlan.MinFrames)];
        if (sizes.Length == 0) { Line("The whole video fits in the smallest size."); return; }
        for (int run = 1; run <= 2; run++)
        {
            BufferTestResult r = _player.RunBufferTest(sizes).Result;
            Line($"Run {run}: {r.Outcome} in {r.TookSeconds:F0} s");
            Print(r);
            test.Expect(r.Outcome == BufferTestOutcome.Completed, $"sweep {run} ran to the end; smallest size from which nothing was late: {InGb(r.SmallestCleanBytes)}");
        }
    }

    // ---- the routine ----

    sealed class Collected : IProgress<BufferTestProgress>
    {
        public readonly List<BufferTestProgress> All = [];
        public void Report(BufferTestProgress value) { lock (All) All.Add(value); }
        public bool Any(Func<List<BufferTestProgress>, bool> what) { lock (All) return what(All); }
    }

    void Print(BufferTestResult r)
    {
        Line("    size     holds            steps  late  slow  worst ms   refill fwd / back    on the card / budget");
        foreach (BufferTestSize s in r.Sizes)
            Line($"  {InGb(s.Bytes),8} {s.Frames,5} fr {s.VideoSeconds,5:F2} s  {s.Steps,5} {s.LateSteps,5}{(s.CutShort ? "+" : " ")}{s.SlowSteps,5} {s.WorstStepMs,9:F1}   {Fps(s.ForwardFps),7} / {Fps(s.BackwardFps),-7}   {InMb(s.UsageBytes),9} / {InMb(s.BudgetBytes)}{(s.Crowded ? "  CROWDED" : "")}");
        Line($"  Suggested {InGb(r.SuggestedBytes)} (smallest size without late steps {InGb(r.SmallestCleanBytes)}, safe limit {InGb(r.SafeLimitBytes)}); late at the largest size: {r.LateAtLargest}; limited by memory: {r.LimitedByMemory}; card crowded: {r.Crowded}; refill {Fps(r.ForwardFps)} forward, {Fps(r.BackwardFps)} backward frames/s");
    }

    void Routine()
    {
        BufferLimits limits = _player.BufferLimits;
        // Not the middle, not the plain view, so that "put back" means something.
        int home = Math.Min(_index.Count - 1, 123);
        test.GoTo(home);
        _player.ZoomAt(2.5, 500, 300);
        _player.Pan(40, -25);
        _player.RotateCw();
        Settle();
        View view = _player.View;
        long sizeBefore = _player.BufferBytes;
        int framesBefore = _player.Buffer.Frames;
        byte[] picture = test.Capture(home, true).Bgrx;

        bool Restored(string what, bool quiet = false)
        {
            bool place = _player.CurrentFrame == home && _player.ShownFrame == home && _player.View == view && !_player.IsPlaying;
            bool size = _player.BufferBytes == sizeBefore && !_player.SmallBuffer;
            Settle();
            bool frames = _player.Buffer.Frames == framesBefore;
            bool same = test.Capture(home, true).Bgrx.AsSpan().SequenceEqual(picture);
            bool ok = place && size && frames && same && _player.StepDrawn == null && !_player.BufferTestRunning;
            if (!quiet || !ok) test.Expect(ok, $"{what}: frame {_player.ShownFrame}, the view, the buffer size {InGb(_player.BufferBytes)} = {_player.Buffer.Frames} frames and the very picture are as before");
            return ok;
        }

        // Twice to the end.
        var results = new List<BufferTestResult>();
        for (int run = 1; run <= 2; run++)
        {
            var progress = new Collected();
            BufferTestResult r = _player.RunBufferTest(progress).Result;
            results.Add(r);
            Line($"Run {run}: {r.Outcome} in {r.TookSeconds:F1} s. {r.Width}x{r.Height} {(r.TenBit ? "10-bit" : "8-bit")}{(r.Hdr ? " HDR" : "")}, {r.Fps:F2} fps, {r.FrameCount} frames, {(r.HardwareDecoding ? "hardware" : "software")} decoding");
            Print(r);
            List<BufferTestProgress> steps;
            lock (progress.All) steps = [.. progress.All];
            Line($"  Progress: {steps.Count} reports, e.g. {string.Join(" | ", steps.Where((_, i) => i % Math.Max(1, steps.Count / 6) == 0).Select(p => $"{p.Fraction:P0} {p.Phase}"))}");
            test.Expect(r.Outcome == BufferTestOutcome.Completed && r.Problem == null && r.Sizes.Count > 0, $"run {run} ran to the end");
            test.Expect(r.SuggestedBytes >= limits.Min && r.SuggestedBytes <= limits.SafeLimit && r.SuggestedBytes % limits.Step == 0
                && (r.LateAtLargest ? r.SmallestCleanBytes == 0 : r.SmallestCleanBytes > 0 && r.SuggestedBytes >= Math.Min(r.SmallestCleanBytes, limits.SafeLimit)),
                $"run {run} suggests a size between the minimum and the safe limit, in whole steps, not below the smallest clean size");
            test.Expect(r.Sizes.Zip(r.Sizes.Skip(1), (x, y) => x.Bytes < y.Bytes && x.Frames <= y.Frames).All(ok => ok) && r.Sizes.All(s => s.Bytes <= limits.SafeLimit && s.Steps > 0),
                $"run {run} tried {r.Sizes.Count} sizes in rising order, none above the safe limit");
            test.Expect(steps.Count > 3 && steps[^1].Fraction == 1 && steps.Zip(steps.Skip(1), (x, y) => y.Fraction >= x.Fraction).All(ok => ok) && steps.All(p => p.Phase.Length > 0),
                $"run {run} reported progress from {steps[0].Fraction:P0} up to 100 %, never backward");
            test.Expect(r.TookSeconds < 60, $"run {run} took {r.TookSeconds:F1} s (limit 60)");
            Restored($"after run {run}");
        }
        long first = results[0].SuggestedBytes, second = results[1].SuggestedBytes;
        if (results.Any(r => r.Crowded))
            Line($"NOT COMPARED: other programs crowded the card (the result says so: Crowded), so {InGb(first)} and {InGb(second)} say more about them than about this PC");
        else
            test.Expect(first > 0 && Math.Max(first, second) <= 2 * Math.Min(first, second), $"both runs agree to within a factor of two: {InGb(first)} and {InGb(second)}");

        // Cancelled at three different moments, with another size set so that "the previous size" is not the default.
        sizeBefore = _player.SetBuffer(Math.Min(2 * Gb, limits.SafeLimit)).AppliedBytes;
        Settle();
        framesBefore = _player.Buffer.Frames;
        // The first sizes of the ladder, each tested to the end: on a card crowded by other programs the test proper
        // may stop after one size, before the moment to cancel has come.
        List<long> ladder = [.. BufferPlan.TestSizes(limits, _perFrame, _index.Count).Take(3)];
        (string Name, Func<List<BufferTestProgress>, bool> Reached, int Later)[] moments =
        [
            ("at the very start", all => true, 150),
            ("in the middle of a sudden turn at 3x", all => all.Any(p => p.Phase.Contains("turn back")), 700),
            ladder.Count > 1 ? ("while the second size is being filled", all => all.Select(p => p.Phase.Split(':')[0]).Distinct().Count() >= 2, 250)
                : ("during the single steps", all => all.Any(p => p.Phase.Contains("single steps")), 300),
        ];
        foreach (var (name, reached, later) in moments)
        {
            using var cancel = new CancellationTokenSource();
            var progress = new Collected();
            var started = Stopwatch.StartNew();
            Task<BufferTestResult> running = _player.RunBufferTest(ladder, progress, cancel.Token);
            while (!running.IsCompleted && !progress.Any(reached)) Thread.Sleep(5);
            Thread.Sleep(later);
            string during;
            lock (progress.All) during = progress.All.Count > 0 ? progress.All[^1].Phase : "nothing reported yet";
            double after = started.Elapsed.TotalSeconds;
            var clock = Stopwatch.StartNew();
            cancel.Cancel();
            BufferTestResult r = running.Result;
            double back = clock.Elapsed.TotalSeconds;
            bool restored = Restored("", quiet: true);
            test.Expect(r.Outcome == BufferTestOutcome.Cancelled && r.SuggestedBytes == 0 && back < 3 && restored,
                $"cancelled {name}, {after:F2} s in (\"{during}\"): ended {back * 1000:F0} ms later as {r.Outcome} with {r.Sizes.Count} sizes measured, {(r.SuggestedBytes == 0 ? "nothing" : InGb(r.SuggestedBytes))} suggested, everything put back");
            if (r.Outcome != BufferTestOutcome.Cancelled) Print(r);
        }
        test.Expect(StepsWork(), "stepping works after the cancelled runs");

        // Started twice; another video opened in the middle; no video at all.
        Task<BufferTestResult> one = _player.RunBufferTest();
        BufferTestResult two = _player.RunBufferTest().Result;
        Thread.Sleep(1500);
        VideoIndex old = _player.Index!;
        _player.Open(test.FilePath);
        BufferTestResult interrupted = one.Result;
        TestHooks.WaitUntil(() => _player.Index is { } now && now != old && _player.ShownFrame >= 0, "the file to open again");
        Settle();
        test.Expect(two.Outcome == BufferTestOutcome.AlreadyRunning, "a second test while one is running is refused (AlreadyRunning)");
        test.Expect(interrupted.Outcome == BufferTestOutcome.Interrupted && _player.BufferBytes == sizeBefore && _player.Buffer.Frames == framesBefore && _player.CurrentFrame == 0,
            $"a video opened during the test ends it ({interrupted.Outcome}); the new video is on its first frame with the buffer size that is set ({_player.Buffer.Frames} frames)");
        _player.Close();
        TestHooks.WaitUntil(() => _player.Index == null, "closing");
        BufferTestResult none = _player.RunBufferTest().Result;
        test.Expect(none.Outcome == BufferTestOutcome.NoVideo && _player.SetBuffer(sizeBefore).AppliedBytes == sizeBefore && _player.Buffer.Frames == 0, "without a video the test says NoVideo; the size can still be set");
        _player.Open(test.FilePath);
        TestHooks.WaitUntil(() => _player.Index != null && _player.ShownFrame >= 0, "the file to open again");
    }

    // ---- helpers ----

    /// Allocated graphics memory, and what of it is not frame textures (decoder's own pictures, window). The second
    /// must stay the same whatever the buffer does: an idle buffer need not be full (frames behind are fetched in
    /// whole keyframe groups), so the first alone does not tell whether anything was left behind.
    (long Usage, long Besides) Memory()
    {
        long usage = Allocated();
        return (usage, usage - _player.Cache!.TestTextures * _perFrame);
    }

    /// Two such readings agree. A frame texture takes about 1 % more than the formula says, which shows in
    /// "besides" when the number of textures differs much: 2 % of the buffer set is allowed for that.
    bool Level(long besides, long other) => Math.Abs(besides - other) < Slack + _player.BufferBytes / 50;

    /// The measure for "is memory given back": allocated memory where Windows tells, else what is on the card now.
    long Allocated()
    {
        Thread.Sleep(600); // the counter may lag a little
        return Committed() is >= 0 and var committed ? committed : _player.QueryGpu().UsageBytes;
    }

    /// Graphics memory this process has allocated, whether Windows keeps it on the card at this moment or not, as
    /// Windows' performance counters give it. (The "usage" of QueryVideoMemoryInfo is only what is on the card right
    /// now: with other programs crowding the card, idle frames are moved out and come back when they are drawn.)
    static long Committed()
    {
        try
        {
            var category = new PerformanceCounterCategory("GPU Process Memory");
            string mine = $"pid_{Environment.ProcessId}_";
            long total = 0;
            foreach (string instance in category.GetInstanceNames().Where(n => n.StartsWith(mine)))
            {
                using var counter = new PerformanceCounter(category.CategoryName, "Total Committed", instance, true);
                total += counter.RawValue;
            }
            return total;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or UnauthorizedAccessException) { return -1; }
    }

    /// The decoder has adopted the size and filled the buffer.
    void Settle()
    {
        Thread.Sleep(30);
        TestHooks.WaitUntil(() => _player.Cache is not { } cache || cache.Idle, "the buffer to fill", 90);
        Thread.Sleep(200); // the render device lets go of dropped textures on its own thread
    }

    void Line(string text = "") => test.Line(text);

    static string InGb(long bytes) => $"{bytes / (double)Gb:0.##} GB";
    static string InMb(long bytes) => $"{bytes / (double)Mb:F0} MB";
    static string Fps(double? speed) => speed is { } s ? s.ToString("F0") : "-";

    static string Card(string title, GpuFacts c) =>
        $"{title}: {c.Name}{(c.SoftwareAdapter ? " (software)" : "")}; own memory {InMb(c.DedicatedBytes)}, shared {InMb(c.SharedBytes)}; " +
        (c.MemoryKnown ? $"Windows allows this program {InMb(c.BudgetBytes)}, it uses {InMb(c.UsageBytes)}; shared: allowed {InMb(c.SharedBudgetBytes)}, used {InMb(c.SharedUsageBytes)}" : "Windows reports no budget for it");

    static string Describe(BufferLimits l) =>
        $"slider {InGb(l.Min)} to {InGb(l.Max)} in steps of {InGb(l.Step)}, safe up to {InGb(l.SafeLimit)}, default {InGb(l.Default)}{(l.OnSharedMemory ? ", on shared memory" : "")}";
}
