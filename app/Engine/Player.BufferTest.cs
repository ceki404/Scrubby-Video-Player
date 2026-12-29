using System.Diagnostics;
using FramePlayer.Core;

namespace FramePlayer.Engine;

/// How the buffer test ended. Interrupted: another video was opened or this one closed while it ran.
public enum BufferTestOutcome { Completed, Cancelled, NoVideo, AlreadyRunning, Interrupted, Failed }

/// Fraction 0..1 and a few words on what is being done.
public readonly record struct BufferTestProgress(double Fraction, string Phase);

/// One buffer size the test tried on the open video.
/// Frames, VideoSeconds: what the size holds of this video. Steps: frame steps drawn. LateSteps: steps whose frame was
/// not in the buffer when its moment came, so the picture had to wait for the decoder. SlowSteps: steps drawn more
/// than 5 ms late for any reason; WorstStepMs: the latest. ForwardFps / BackwardFps: frames a second the decoder put
/// into the buffer while filling without a break, null if it never filled long enough to tell.
/// UsageBytes / BudgetBytes: Windows' figure for what the program had on the card with this size filled, and what
/// Windows allowed it. The usage figure is not to be shown as a measurement: Windows counts a buffered frame twice
/// (once for each of the app's two graphics devices; measured on the RTX 3080: 8.6 GB shown for a 4 GB buffer that
/// takes 4.8 GB), and on a crowded card it leaves out frames it has moved off the card.
/// Crowded: Windows did not keep the buffer on the card (other programs were using it), so this size was measured
/// with frames being fetched back as they were needed, and larger sizes were not tried.
/// CutShort: late steps appeared, so the rest of the patterns was skipped; the count is a lower bound.
public sealed record BufferTestSize(long Bytes, int Frames, double VideoSeconds, int Steps, int LateSteps, int SlowSteps,
    double WorstStepMs, double? ForwardFps, double? BackwardFps, long UsageBytes, long BudgetBytes, bool Crowded, bool CutShort)
{
    /// What Windows would allow the program beyond a buffer of this size.
    public long HeadroomBytes => BudgetBytes - Bytes;
}

/// Everything the buffer test found.
/// SuggestedBytes: the size to offer, 0 unless Outcome is Completed. SmallestCleanBytes: the smallest size tried from
/// which upward no step was late (0 if none); the suggestion is that plus BufferPlan.TestMargin, rounded up.
/// LateAtLargest: even the largest size that could be tried had late steps; the suggestion is then just that size
/// and the honest message is that this video cannot be scrubbed without waits on this PC.
/// LimitedByMemory: the suggestion is smaller than the measurement asks for because the card has no more to give.
/// Crowded: other programs were using the card so much that Windows would not give the test the memory for its
/// next size, or moved buffered frames off the card. The safe limit leaves room for ordinary programs, so this
/// means unusually heavy ones; the result then says more about that moment than about the PC, and the honest advice
/// is to close them and run the test again.
/// Sizes: every size tried, smallest first. ForwardFps / BackwardFps: refill speed over the whole test; a held
/// scrub consumes ScrubRate frames a second, so a refill slower than that cannot keep up for long.
public sealed record BufferTestResult(BufferTestOutcome Outcome, string? Problem,
    long SuggestedBytes, long SmallestCleanBytes, bool LateAtLargest, bool LimitedByMemory, bool Crowded,
    IReadOnlyList<BufferTestSize> Sizes, double? ForwardFps, double? BackwardFps,
    int Width, int Height, double Fps, bool TenBit, bool Hdr, int FrameCount, bool HardwareDecoding,
    long PreviousBytes, long SafeLimitBytes, GpuFacts? Card, double TookSeconds)
{
    /// Frames a second the fastest held scrub (Ctrl + step key) shows.
    public const int ScrubRate = 90;
}

public sealed partial class Player
{
    int _bufferTestRunning;

    public bool BufferTestRunning => Volatile.Read(ref _bufferTestRunning) != 0;

    /// "Run a test": tries several buffer sizes on the open video, up to the safe limit, and suggests one. At each
    /// size it scrubs forward at 3x, turns back suddenly, turns again, holds a plain step key and taps single steps,
    /// and counts the steps that had to wait.
    ///
    /// Returns at once; the task ends with the result and never throws. Progress is reported from the test's own
    /// thread (a Progress&lt;T&gt; made on the interface thread brings it there). Cancel at any time through the token.
    /// When it ends, however it ends, the frame it started on is back on screen, the view is as it was (the test
    /// never touches it) and the buffer has the size that is set. Playback is paused by the test and stays paused.
    /// While it runs the caller must keep the user's keys and buttons away from the player. Opening or closing a
    /// video ends it (Interrupted). Nothing is written or sent anywhere.
    public Task<BufferTestResult> RunBufferTest(IProgress<BufferTestProgress>? progress = null, CancellationToken cancel = default) =>
        RunBufferTest(null, progress, cancel);

    /// For the engine's own checks: with sizes given, exactly those are measured, each to the end, whatever they show.
    internal Task<BufferTestResult> RunBufferTest(IReadOnlyList<long>? sizes, IProgress<BufferTestProgress>? progress = null, CancellationToken cancel = default)
    {
        if (Interlocked.Exchange(ref _bufferTestRunning, 1) != 0)
            return Task.FromResult(BufferTest.Nothing(BufferTestOutcome.AlreadyRunning));
        return Task.Factory.StartNew(() =>
        {
            try { return new BufferTest(this, progress, cancel, sizes).Run(); }
            catch (Exception e) { return BufferTest.Nothing(BufferTestOutcome.Failed) with { Problem = Describe(e) }; }
            finally
            {
                Volatile.Write(ref _bufferTestRunning, 0);
                RestoreBuffer(); // a clip save may have ended while the test was putting things back
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    /// The test changes the open file's buffer directly, never the size that is set: this brings the set size back.
    internal void RestoreBuffer() { lock (_gate) ApplyBuffer(_media); }
}

/// The routine behind Player.RunBufferTest. Runs on its own thread and drives the player like a user would.
sealed class BufferTest(Player player, IProgress<BufferTestProgress>? progress, CancellationToken cancel, IReadOnlyList<long>? fixedSizes = null)
{
    const double SlowMs = 5;
    sealed class FileChanged : Exception;

    VideoIndex _index = null!;
    FrameCache _cache = null!;
    int _count, _steps, _slow;
    double _worst;

    public static BufferTestResult Nothing(BufferTestOutcome outcome) =>
        new(outcome, null, 0, 0, false, false, false, [], null, null, 0, 0, 0, false, false, 0, false, 0, 0, null, 0);

    public BufferTestResult Run()
    {
        var clock = Stopwatch.StartNew();
        if (player.Index is not { } index || player.Cache is not { } cache || player.ShownFrame < 0) return Nothing(BufferTestOutcome.NoVideo);
        (_index, _cache) = (index, cache);
        player.Pause();
        int home = player.CurrentFrame, start = index.Count / 2;
        BufferLimits limits = player.BufferLimits;
        long perFrame = cache.BytesPerFrame;
        IReadOnlyList<long> sizes = fixedSizes ?? BufferPlan.TestSizes(limits, perFrame, index.Count);
        _count = sizes.Count;
        var rows = new List<BufferTestSize>();
        var outcome = BufferTestOutcome.Completed;
        string? problem = null;
        long cap = limits.SafeLimit;
        bool crowded = false;
        var (forward0, backward0) = (cache.Forward.Total, cache.Backward.Total);
        Action<DrawnStep>? hookBefore = player.StepDrawn;
        try
        {
            for (int i = 0; i < sizes.Count; i++)
            {
                Check();
                // Never ask the card for more than Windows says this program may have (other programs lower that):
                // beyond it, frames are moved to ordinary memory and everything slows down, for other programs too.
                GpuFacts card = player.QueryGpu();
                long wanted = BufferPlan.Frames(sizes[i], index.Width, index.Height, index.TenBit, index.Count) * perFrame;
                if (fixedSizes == null && card.MemoryKnown && rows.Count > 0 && wanted > card.BudgetBytes) { (cap, crowded) = (rows[^1].Bytes, true); break; }

                Report(i, 0, $"Testing {sizes[i] / (double)BufferPlan.Gb:0.##} GB");
                BufferTestSize row = TestSize(i, sizes[i], start);
                rows.Add(row);
                if (fixedSizes != null) continue;
                if (row.Crowded) { (cap, crowded) = (rows.Count > 1 ? rows[^2].Bytes : row.Bytes, true); break; }
                if (cache.OutOfMemory) { cap = Math.Min(cap, BufferPlan.Round(row.Frames * perFrame)); break; }
                // Two sizes in a row without a late step: larger ones would only show the same.
                if (rows.Count >= 2 && row.LateSteps == 0 && rows[^2].LateSteps == 0) break;
            }
        }
        catch (OperationCanceledException) { outcome = BufferTestOutcome.Cancelled; }
        catch (FileChanged) { outcome = BufferTestOutcome.Interrupted; }
        catch (Exception e) { (outcome, problem) = (BufferTestOutcome.Failed, e is PlayerException or TimeoutException ? e.Message : e.ToString()); }
        finally
        {
            progress?.Report(new BufferTestProgress(outcome == BufferTestOutcome.Completed ? 0.97 : 1, "Putting things back"));
            player.ReleaseStep(1);
            player.ReleaseStep(-1);
            player.StepDrawn = hookBefore;
            player.RestoreBuffer();
            if (player.Index == index)
            {
                player.Jump(home); // also ends whatever step was still under way
                var waiting = Stopwatch.StartNew();
                while (player.Index == index && player.ShownFrame != home && waiting.Elapsed.TotalSeconds < 20) Thread.Sleep(2);
            }
        }

        // A size Windows had no room for does not count as tried.
        var judged = rows.Where(r => r.Bytes <= cap).Select(r => (r.Bytes, r.LateSteps)).ToList();
        if (judged.Count == 0) judged = [.. rows.Select(r => (r.Bytes, r.LateSteps))];
        BufferSuggestion suggestion = outcome == BufferTestOutcome.Completed
            ? BufferPlan.Suggest(judged, cap, (long)index.Count * perFrame) : new BufferSuggestion(0, 0, false, false);
        long suggested = suggestion.Bytes == 0 ? 0 : Math.Clamp(suggestion.Bytes, limits.Min, limits.Max);
        progress?.Report(new BufferTestProgress(1, outcome == BufferTestOutcome.Completed ? "Done" : outcome == BufferTestOutcome.Cancelled ? "Cancelled" : "Stopped"));
        return new BufferTestResult(outcome, problem, suggested, suggestion.SmallestCleanBytes, suggestion.LateAtLargest, suggestion.LimitedByMemory,
            crowded, rows, Speed(cache.Forward.Total, forward0), Speed(cache.Backward.Total, backward0),
            index.Width, index.Height, index.Fps, index.TenBit, index.IsHdr, index.Count, cache.Hardware,
            player.BufferBytes, limits.SafeLimit, player.QueryGpu(), clock.Elapsed.TotalSeconds);
    }

    BufferTestSize TestSize(int number, long bytes, int start)
    {
        var (forward0, backward0) = (_cache.Forward.Total, _cache.Backward.Total);
        _cache.SetBudget(bytes, false);
        player.Jump(start);
        Wait(() => player.ShownFrame == start && player.CurrentFrame == start, 20);
        Wait(() => _cache.Idle, 60); // filled; a slow decoder may need a while for a large size
        GpuFacts card = player.QueryGpu();
        // Just filled, every frame should be on the card. If far less is there than the buffer holds, Windows has
        // moved frames out to make room for other programs.
        var (lo, hi) = _cache.Window;
        bool crowded = card.MemoryKnown && card.UsageBytes < (hi - lo + 1) * _cache.BytesPerFrame * 3 / 4;

        (_steps, _slow, _worst) = (0, 0, 0);
        int missesBefore = player.Misses;
        bool cutShort = false;
        player.StepDrawn = d =>
        {
            _steps++;
            if (d.Issued > SlowMs) _slow++;
            if (d.Issued > _worst) _worst = d.Issued;
        };
        // The patterns of the self-test, shortened. The sudden turns are the hard part: the buffer is laid out for
        // the old direction, and the frames behind have to last until the decoder has caught up.
        (string Name, Action Run)[] patterns =
        [
            ("scrubbing forward", () => Hold(1, true, 1.0)),
            ("a sudden turn back", () => Hold(-1, true, 2.0)),
            ("a sudden turn forward", () => { Hold(1, true, 0.8); Settle(); }),
            ("holding the step key", () => { Hold(-1, false, 0.5); Settle(); }),
            ("single steps", () => { Taps(-1, 30); Taps(1, 30); Settle(); }),
        ];
        for (int p = 0; p < patterns.Length && !cutShort; p++)
        {
            Report(number, (p + 1.0) / (patterns.Length + 1), $"Testing {bytes / (double)BufferPlan.Gb:0.##} GB: {patterns[p].Name}");
            patterns[p].Run();
            cutShort = fixedSizes == null && player.Misses > missesBefore && p < patterns.Length - 1;
        }
        if (cutShort) Settle();
        player.StepDrawn = null;

        return new BufferTestSize(bytes, _cache.Capacity, _index.Fps > 0 ? _cache.Capacity / _index.Fps : 0, _steps,
            player.Misses - missesBefore, _slow, _worst, Speed(_cache.Forward.Total, forward0), Speed(_cache.Backward.Total, backward0),
            card.UsageBytes, card.BudgetBytes, crowded, cutShort);
    }

    static double? Speed((int Frames, double Seconds) now, (int Frames, double Seconds) before) =>
        now.Frames > before.Frames && now.Seconds > before.Seconds ? (now.Frames - before.Frames) / (now.Seconds - before.Seconds) : null;

    /// A step key held down for a while, Ctrl with it for the 3x scrub. No pause before the next one: a sudden turn.
    void Hold(int direction, bool scrub, double seconds)
    {
        player.HoldStep(direction, scrub, Stopwatch.GetTimestamp());
        try { Sleep(seconds); }
        finally { player.ReleaseStep(direction); }
    }

    void Taps(int direction, int count)
    {
        var pacer = new Pacer(60);
        for (int i = 0; i < count; i++)
        {
            Check();
            pacer.WaitNext();
            player.Step(direction, Stopwatch.GetTimestamp());
        }
    }

    /// A started group of three is finished, and the last step is on screen.
    void Settle()
    {
        Sleep(0.2);
        Wait(() => player.ShownFrame == player.CurrentFrame, 20);
        Thread.Sleep(5); // the last StepDrawn call
    }

    void Sleep(double seconds)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            Check();
            double left = seconds - clock.Elapsed.TotalSeconds;
            if (left <= 0) return;
            Thread.Sleep((int)Math.Clamp(left * 1000, 1, 15));
        }
    }

    void Wait(Func<bool> done, double seconds)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            Check();
            if (clock.Elapsed.TotalSeconds > seconds) throw new TimeoutException("The video did not respond during the test.");
            Thread.Sleep(2);
        }
    }

    void Check()
    {
        cancel.ThrowIfCancellationRequested();
        if (player.Index != _index) throw new FileChanged();
    }

    void Report(int size, double part, string phase) =>
        progress?.Report(new BufferTestProgress(Math.Min(0.95, (size + part) / _count), phase));
}
