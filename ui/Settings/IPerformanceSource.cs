namespace FramePlayer.Ui;

/// <summary>The buffer slider: all sizes in GB. Default is never past SafeLimit.</summary>
/// <param name="SafeLimit">Up to here a buffer is safe for this card; at or above Max there is no unsafe zone.</param>
public sealed record PerformanceRange(double Min, double Max, double Step, double SafeLimit, double Default);

/// <summary>What a buffer of one size holds: of 4K at 60 fps, of 1080p, and of the open video (null when none is open).</summary>
public sealed record PerformanceHolds(int Frames4K, double Seconds4K, int Frames1080p, int? VideoFrames = null, double? VideoSeconds = null);

/// <summary>One row of the chart "Estimates for common NVIDIA cards", in the order they are listed.</summary>
/// <param name="Cards">Example cards with this much memory, e.g. "RTX 3070, RTX 4060".</param>
/// <param name="IsThisPc">The row of this PC's card: marked, and it shows the card's name in place of the examples.</param>
public sealed record PerformanceChartRow(double MemoryGb, string Cards, double SuggestedGb, double SafeGb, bool IsThisPc = false);

/// <summary>The outcome of "Run test".</summary>
/// <param name="SuggestedGb">The size to use. When no size was clean it is the best one tried, and LateSteps is above 0.</param>
/// <param name="Failure">Why the test could not finish (one sentence); then the other values mean nothing.</param>
public sealed record PerformanceTestResult(double SuggestedGb, int LateSteps, int TotalSteps, double RefillFramesPerSecond, double FreeGb, string? Failure = null);

/// <summary>
/// What Settings → Performance needs from the engine (DESIGN.md 6.8, SPEC V13). Everything is asked for on the
/// interface thread and must answer at once; only RunTest takes time.
/// </summary>
public interface IPerformanceSource
{
    /// <summary>The card that decodes and draws; null while it is not known.</summary>
    string? CardName { get; }

    /// <summary>The card's own memory in GB; null when it has none (it shares the PC's memory).</summary>
    double? CardMemoryGb { get; }

    /// <summary>The slider's ends, step, safe limit and default.</summary>
    PerformanceRange Range { get; }

    /// <summary>A video is open: the test can run, and Holds knows the video's figures.</summary>
    bool HasVideo { get; }

    /// <summary>What a buffer of this size holds. Asked for on every move of the slider.</summary>
    PerformanceHolds Holds(double gb);

    /// <summary>The rows of the chart, this PC's row among them.</summary>
    IReadOnlyList<PerformanceChartRow> Chart { get; }

    /// <summary>
    /// Steps and scrubs through the open video at several buffer sizes. Progress: the share done (0 to 1) and what is
    /// being tried, e.g. "Testing a 2 GB buffer"; it may be reported from any thread. Cancelling, or another video
    /// opening, ends the task as cancelled; any other failure comes back in the result's Failure.
    /// </summary>
    Task<PerformanceTestResult> RunTest(IProgress<(double Share, string Label)> progress, CancellationToken cancel);

    /// <summary>The user chose this size (the settings store has it already): the engine changes its buffer now.</summary>
    void Apply(double gb);

    /// <summary>Any of the above changed: another card, a video opened or closed. May be raised on any thread.</summary>
    event EventHandler? Changed;
}

/// <summary>A PC about which nothing is known: what the window shows when it gets no source.</summary>
internal sealed class NoPerformance : IPerformanceSource
{
    public string? CardName => null;
    public double? CardMemoryGb => null;
    public PerformanceRange Range => new(0.5, 4, 0.25, 2, 1);
    public bool HasVideo => false;
    public PerformanceHolds Holds(double gb) => new((int)(gb * 43), gb * 43 / 60, (int)(gb * 345));
    public IReadOnlyList<PerformanceChartRow> Chart => [];
    public Task<PerformanceTestResult> RunTest(IProgress<(double Share, string Label)> progress, CancellationToken cancel) =>
        Task.FromResult(new PerformanceTestResult(0, 0, 0, 0, 0, "No video is open."));
    public void Apply(double gb) { }
    public event EventHandler? Changed { add { } remove { } }
}
