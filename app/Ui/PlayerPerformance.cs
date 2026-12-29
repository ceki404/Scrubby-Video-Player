using FramePlayer.Core;
using FramePlayer.Engine;

namespace FramePlayer.Ui;

/// What Settings → Performance shows and does, from the player (SPEC V13). Sizes are the buffer's sizes; Windows'
/// own figure for the memory in use is never shown: it counts a buffered frame twice.
sealed class PlayerPerformance : IPerformanceSource
{
    /// DESIGN.md 6.8: the chart's rows.
    static readonly (int Gb, string Cards)[] s_chart =
    [
        (4, "GTX 1650"), (6, "GTX 1660, RTX 2060"), (8, "RTX 3070, RTX 4060"), (10, "RTX 3080"),
        (12, "RTX 3060, RTX 4070"), (16, "RTX 4080, RTX 5080"), (24, "RTX 3090, RTX 4090"), (32, "RTX 5090"),
    ];

    readonly Player _player;
    readonly Action<bool> _keepInputAway;
    readonly CancellationTokenSource _closing = new();
    GpuFacts? _card;
    Task _work = Task.CompletedTask; // the engine's test; never fails
    Task _lastRun = Task.CompletedTask;
    int _runs;            // the one that runs, and those that wait for it to put things back
    string? _playOn;      // the video that was playing when the first of them began: it plays on after the last

    /// <param name="keepInputAway">True while the test runs: it drives the player, the user must not.</param>
    public PlayerPerformance(Player player, Action<bool> keepInputAway)
    {
        (_player, _keepInputAway) = (player, keepInputAway);
        player.BufferChanged += TellChanged;
    }

    GpuFacts Card => _card ??= _player.QueryGpu();

    public string? CardName => string.IsNullOrWhiteSpace(Card.Name) ? null : Card.Name;
    public double? CardMemoryGb => _player.BufferLimits.OnSharedMemory ? null : BufferPlan.NominalGb(Card.DedicatedBytes);
    public bool HasVideo => _player.Index != null;
    public event EventHandler? Changed;

    /// A video was opened or closed.
    public void TellChanged() => Changed?.Invoke(this, EventArgs.Empty);

    public PerformanceRange Range
    {
        get
        {
            BufferLimits limits = _player.BufferLimits;
            return new(Gb(limits.Min), Gb(limits.Max), Gb(limits.Step), Gb(limits.SafeLimit), Gb(limits.Default));
        }
    }

    public PerformanceHolds Holds(double gb)
    {
        long bytes = (long)(gb * BufferPlan.Gb);
        BufferHolds big = BufferPlan.Reference4K(bytes), small = BufferPlan.Reference1080p(bytes);
        if (_player.Index is not { } video) return new(big.Frames, big.Seconds, small.Frames);
        BufferHolds own = BufferPlan.Holds(bytes, video.Width, video.Height, video.TenBit, video.Fps, video.Count);
        return new(big.Frames, big.Seconds, small.Frames, own.Frames, own.Seconds);
    }

    /// The eight sizes with the engine's own rule for each; this PC's card marks the row of its size and shows its
    /// real figures there. A card of another size, or without memory of its own, gets a row of its own.
    public IReadOnlyList<PerformanceChartRow> Chart
    {
        get
        {
            var rows = s_chart.Select(c => (Limits: BufferPlan.Limits(c.Gb * BufferPlan.Gb, 0), Row: (double)c.Gb, c.Cards))
                .Select(c => new PerformanceChartRow(c.Row, c.Cards, Gb(c.Limits.Default), Gb(c.Limits.SafeLimit))).ToList();
            BufferLimits limits = _player.BufferLimits;
            double memory = limits.OnSharedMemory ? 0 : BufferPlan.NominalGb(Card.DedicatedBytes);
            var own = new PerformanceChartRow(memory, CardName ?? "", Gb(limits.Default), Gb(limits.SafeLimit), true);
            int same = rows.FindIndex(r => r.MemoryGb == memory);
            if (same >= 0) rows[same] = own; else rows.Insert(rows.TakeWhile(r => r.MemoryGb <= memory).Count(), own);
            return rows;
        }
    }

    public void Apply(double gb) => _player.SetBuffer((long)(gb * BufferPlan.Gb));

    public async Task<PerformanceTestResult> RunTest(IProgress<(double Share, string Label)> progress, CancellationToken cancel)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancel, _closing.Token);
        Task before = _lastRun; // cancelled, but it may still be putting things back
        var over = new TaskCompletionSource();
        _lastRun = over.Task;
        if (_runs++ == 0)
        {
            _playOn = _player.IsPlaying ? _player.Index?.Path : null;
            _keepInputAway(true);
        }
        BufferTestResult result;
        try
        {
            await before;
            _closing.Token.ThrowIfCancellationRequested(); // the player is gone
            Task<BufferTestResult> work = _player.RunBufferTest(new Words(progress), stop.Token);
            _work = work;
            result = await work;
            if (result.Outcome == BufferTestOutcome.Interrupted) _playOn = null;
        }
        finally
        {
            if (--_runs == 0)
            {
                // The test pauses the video and leaves it on the frame it started on: playing goes on from there.
                if (!_closing.IsCancellationRequested && _playOn is { } video && _player.Index?.Path == video) _player.Play();
                _keepInputAway(false);
            }
            over.SetResult();
        }
        switch (result.Outcome)
        {
            case BufferTestOutcome.Cancelled or BufferTestOutcome.Interrupted: throw new OperationCanceledException();
            case BufferTestOutcome.NoVideo: return Failed("No video is open.");
            case BufferTestOutcome.AlreadyRunning: return Failed("A test is running already.");
            case BufferTestOutcome.Failed: return Failed(result.Problem ?? "Something went wrong.");
        }
        // What it measured then says more about that moment than about this PC.
        if (result.Crowded) return Failed("Other programs are using most of the graphics memory. Close them and run the test again.");
        BufferTestSize? size = result.Sizes.LastOrDefault(s => s.Bytes == result.SmallestCleanBytes) ?? result.Sizes.LastOrDefault();
        double refill = new[] { result.ForwardFps, result.BackwardFps }.Min() ?? 0; // the slower direction
        long allowed = result.Card?.BudgetBytes ?? size?.BudgetBytes ?? 0; // what Windows lets this program have of the card
        return new(Gb(result.SuggestedBytes), size?.LateSteps ?? 0, size?.Steps ?? 0, refill, Gb(Math.Max(0, allowed - result.SuggestedBytes)));
    }

    /// The window closes: a running test is given up, and has let go of the player when this returns.
    public void StopTest()
    {
        _closing.Cancel();
        _work.Wait();
    }

    static PerformanceTestResult Failed(string why) => new(0, 0, 0, 0, 0, why);
    static double Gb(long bytes) => (double)bytes / BufferPlan.Gb;

    /// The engine's "Testing 2 GB: turning back" as the settings page words it: "Testing a 2 GB buffer".
    sealed class Words(IProgress<(double Share, string Label)> to) : IProgress<BufferTestProgress>
    {
        public void Report(BufferTestProgress value) => to.Report((value.Fraction,
            value.Phase.StartsWith("Testing ", StringComparison.Ordinal) ? $"Testing a {value.Phase[8..].Split(':')[0]} buffer" : value.Phase));
    }
}
