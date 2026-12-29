namespace FramePlayer.Core;

/// <summary>What a buffer size holds for one kind of video.</summary>
public readonly record struct BufferHolds(int Frames, double Seconds);

/// <summary>The slider for one graphics card, in bytes: its range and step, where the safe zone ends and where it starts out.
/// Min &lt;= Default &lt;= SafeLimit &lt;= Max, all multiples of Step. OnSharedMemory: the card has no memory of its own worth
/// the name (integrated graphics), so the frames live in the PC's ordinary memory.</summary>
public sealed record BufferLimits(long Min, long Max, long Step, long SafeLimit, long Default, bool OnSharedMemory);

/// <summary>One bar of the estimates chart. SuggestedBytes is the size the app starts with on that card.</summary>
public sealed record CardEstimate(string Name, long MemoryBytes, long SuggestedBytes, long SafeLimitBytes,
    BufferHolds Holds4K, BufferHolds Holds1080p, bool IsUsersCard);

/// <summary>What the test concluded. SmallestCleanBytes: the smallest tested size from which upward no step was late, 0 if
/// there is none. LateAtLargest: even the largest size tried had late steps, so Bytes is merely that size.
/// LimitedByMemory: the card's memory, not the measurement, decided Bytes.</summary>
public sealed record BufferSuggestion(long Bytes, long SmallestCleanBytes, bool LateAtLargest, bool LimitedByMemory);

/// <summary>The arithmetic of the frame buffer: what a size holds, and what size suits a graphics card. No screen, no card
/// needed: the engine and the settings page both ask here, so they can never disagree.</summary>
public static class BufferPlan
{
    public const long Mb = 1L << 20, Gb = 1L << 30;

    /// <summary>Slider step; every limit is a multiple of it.</summary>
    public const long Step = 256 * Mb;

    /// <summary>The engine never keeps fewer frames than this, however small the size.</summary>
    public const int MinFrames = 16;

    // ---- what a size holds ----

    /// <summary>Graphics memory of one buffered frame. The engine keeps every frame as one NV12 texture (8-bit video) or
    /// P010 texture (10-bit): a full-size brightness plane and a colour plane of half the width and height with two
    /// values per sample, one byte per value for 8-bit and two for 10-bit. Odd sizes are rounded up to even.
    /// 4K 10-bit: 23.7 MB, so 4 GB hold 172 frames, as measured in 0.9.0.</summary>
    public static long BytesPerFrame(int width, int height, bool tenBit) =>
        (long)((width + 1) & ~1) * ((height + 1) & ~1) * 3 / 2 * (tenBit ? 2 : 1);

    /// <summary>Frames the engine keeps at this size: never fewer than MinFrames, never more than the video has.</summary>
    public static int Frames(long bytes, int width, int height, bool tenBit, int framesInVideo = int.MaxValue) =>
        (int)Math.Clamp(bytes / BytesPerFrame(width, height, tenBit), MinFrames, Math.Max(MinFrames, framesInVideo));

    public static BufferHolds Holds(long bytes, int width, int height, bool tenBit, double fps, int framesInVideo = int.MaxValue)
    {
        int frames = Frames(bytes, width, height, tenBit, framesInVideo);
        return new BufferHolds(frames, fps > 0 ? frames / fps : 0);
    }

    /// <summary>The two examples next to the slider. 4K means an iPhone 4K HDR clip (10-bit) and 1080p an ordinary 8-bit
    /// clip, both at 60 fps: 4 GB hold 172 frames (2.9 s) of the first and 1,380 frames (23 s) of the second.</summary>
    public static BufferHolds Reference4K(long bytes) => Holds(bytes, 3840, 2160, true, 60);
    public static BufferHolds Reference1080p(long bytes) => Holds(bytes, 1920, 1080, false, 60);

    // ---- frame scrubbing off: the buffer playback alone needs ----

    /// <summary>Frames the engine keeps when frame scrubbing is switched off. While playing, the decoder only has to stay
    /// ahead of the picture, so all that is needed is a cushion of frames ahead for the moments the decoder is held up
    /// (a slow disk read, another program using the card): PlaybackAheadSeconds of video, at least PlaybackAheadMin
    /// frames. Plus the frame on screen and the PlaybackBehind frames next to it that the engine never gives up
    /// (a frame being saved may be one of them).</summary>
    public static int PlaybackFrames(double fps) =>
        Math.Max(MinFrames, Math.Max(PlaybackAheadMin, (int)Math.Ceiling(fps * PlaybackAheadSeconds)) + 1 + PlaybackBehind);

    public static long PlaybackBytes(int width, int height, bool tenBit, double fps) =>
        PlaybackFrames(fps) * BytesPerFrame(width, height, tenBit);

    public const double PlaybackAheadSeconds = 0.25;
    public const int PlaybackAheadMin = 12, PlaybackBehind = 3;

    // ---- what suits a card ----

    /// <summary>A card with less memory of its own than this is integrated graphics in all but name.</summary>
    public const long SmallestRealCard = 1 * Gb;

    /// <summary>Kept free on a card with its own memory: ReserveFixed + ReserveShare of the card.</summary>
    public const long ReserveFixed = 3 * Gb / 2;
    public const double ReserveShare = 0.10;

    /// <summary>The default: this much on a card of DefaultFromCard or more, in proportion below that.</summary>
    public const long DefaultBytes = 4 * Gb, DefaultFromCard = 8 * Gb;

    /// <summary>
    /// The slider for a card with this much memory of its own (dedicated) and this much of the PC's memory on loan (shared).
    ///
    /// A card with its own memory. Not all of it is ours:
    ///   - about 0.7 GB is used by the player besides the buffer when a 4K HEVC clip is open: the decoder's own pictures
    ///     (it keeps about 20 of them), the window's back buffers, the picture being saved;
    ///   - about 0.8 GB to 1.1 GB is in use by Windows and ordinary programs on a desktop with a browser, a chat program
    ///     and so on open (measured on the build PC: 1.1 GB with the player closed);
    ///   - Windows itself only lets one program have about nine tenths of the card.
    /// So the safe zone ends at the card's memory minus 1.5 GB minus a tenth of the card; on small cards, where that
    /// would leave nothing, at a quarter of the card. The slider goes on to nine tenths of the card: beyond the safe
    /// zone frames can end up in ordinary memory, which is slow but harmless.
    /// The default is 4 GB from 8 GB upward and half the card below that, never above the safe zone.
    ///
    /// Integrated graphics (no or tiny memory of its own). Every frame is taken out of the PC's ordinary memory, which
    /// Windows lends at up to half of what the PC has. Taking it squeezes every other program, so the shares are
    /// cautious: safe zone to a quarter of the loan (an eighth of the PC's memory), default half of that, slider to
    /// half the loan.
    ///
    /// Nothing known about the card: the smallest useful sizes.
    /// </summary>
    public static BufferLimits Limits(long dedicatedBytes, long sharedBytes)
    {
        dedicatedBytes = Math.Max(0, dedicatedBytes);
        sharedBytes = Math.Max(0, sharedBytes);
        bool shared = dedicatedBytes < SmallestRealCard;
        long safe, max, start;
        if (!shared)
        {
            safe = Math.Max(dedicatedBytes - ReserveFixed - (long)(dedicatedBytes * ReserveShare), dedicatedBytes / 4);
            max = dedicatedBytes * 9 / 10;
            // Cards report a little less than is printed on the box; rounding to the step below makes up for it.
            start = Math.Min(DefaultBytes, (long)((double)dedicatedBytes / DefaultFromCard * DefaultBytes));
        }
        else if (sharedBytes > 0) (safe, max, start) = (sharedBytes / 4, sharedBytes / 2, sharedBytes / 8);
        else (safe, max, start) = (2 * Step, 16 * Step, 2 * Step);

        safe = Math.Max(Step, Round(safe));
        max = Math.Max(safe, Round(max));
        start = Math.Clamp(Round(start), Step, Math.Min(safe, DefaultBytes));
        return new BufferLimits(Step, max, Step, safe, start, shared);
    }

    /// <summary>Kept free for saving a clip. Its decoder and encoder take 0.74 GB for a 4K 10-bit clip (measured on the
    /// RTX 3080); the rest is margin for larger videos and other programs.</summary>
    public const long ClipRoom = 3 * Gb / 2;

    /// <summary>The largest buffer to keep while a clip is being saved.</summary>
    public static long WhileSavingClip(BufferLimits limits) => Math.Max(limits.Min, limits.SafeLimit - ClipRoom);

    /// <summary>A card's memory as it is printed on the box, in GB: Windows reports a 10 GB card as 9.82. Whole GB
    /// if the figure is within 4 % of one, else one decimal.</summary>
    public static double NominalGb(long bytes)
    {
        double gb = (double)bytes / Gb, whole = Math.Round(gb);
        return whole >= 1 && Math.Abs(gb - whole) <= whole * 0.04 ? whole : Math.Round(gb, 1);
    }

    /// <summary>To the nearest step.</summary>
    public static long Round(long bytes) => (bytes + Step / 2) / Step * Step;

    static long RoundUp(long bytes) => (bytes + Step - 1) / Step * Step;

    // ---- the estimates chart ----

    static readonly (string Name, int Gb)[] s_cards =
    [
        ("GTX 1650", 4), ("GTX 1060", 6), ("RTX 2060", 6), ("RTX 3050", 8), ("RTX 3070", 8), ("RTX 4060", 8),
        ("RTX 3080", 10), ("RTX 3060", 12), ("RTX 4070", 12), ("RTX 4080", 16), ("RTX 4090", 24),
    ];

    /// <summary>Common NVIDIA cards, smallest memory first, with the size the app would start with on each. Estimates
    /// from the card's memory alone, not measurements.</summary>
    public static IReadOnlyList<CardEstimate> Chart { get; } = [.. s_cards.Select(c => Estimate(c.Name, c.Gb * Gb, 0, false))];

    static CardEstimate Estimate(string name, long dedicated, long shared, bool users)
    {
        BufferLimits limits = Limits(dedicated, shared);
        return new CardEstimate(name, dedicated, limits.Default, limits.SafeLimit,
            Reference4K(limits.Default), Reference1080p(limits.Default), users);
    }

    /// <summary>The chart with the user's own card marked. If it is one of the listed cards (same model, same memory to
    /// within three quarters of a GB) that bar is marked and carries the card's real numbers; otherwise a bar is added
    /// in its place by memory. Cards without a name still get a bar.</summary>
    public static IReadOnlyList<CardEstimate> ChartWith(string? cardName, long dedicatedBytes, long sharedBytes)
    {
        string name = string.IsNullOrWhiteSpace(cardName) ? "This PC's graphics" : cardName.Trim();
        CardEstimate own = Estimate(name, Math.Max(0, dedicatedBytes), sharedBytes, true);
        var rows = Chart.ToList();
        int same = rows.FindIndex(r => name.EndsWith(r.Name, StringComparison.OrdinalIgnoreCase)
            && Math.Abs(r.MemoryBytes - own.MemoryBytes) <= 3 * Gb / 4);
        if (same >= 0) rows[same] = own with { Name = rows[same].Name };
        else rows.Insert(rows.TakeWhile(r => r.MemoryBytes <= own.MemoryBytes).Count(), own);
        return rows;
    }

    // ---- the test ----

    static readonly double[] s_ladder = [0.25, 0.5, 1, 2, 3, 4, 6, 8, 12, 16, 24, 32, 48];

    /// <summary>The margin put on top of the smallest size that showed no late steps. The test is a few seconds at one
    /// place of one video: where a sudden turn falls between two keyframes decides how many frames it needs, by up
    /// to about half; other programs and longer scrubs want room as well.</summary>
    public const double TestMargin = 1.5;

    /// <summary>The sizes the test tries, smallest first: a fixed ladder up to the safe limit, and the safe limit itself.
    /// Sizes too small to hold more than the engine's minimum are left out, and nothing is tried beyond the first
    /// size that holds the whole video.</summary>
    public static IReadOnlyList<long> TestSizes(BufferLimits limits, long bytesPerFrame, int framesInVideo)
    {
        long least = MinFrames * bytesPerFrame, whole = (long)framesInVideo * bytesPerFrame;
        var sizes = s_ladder.Select(gb => (long)(gb * Gb)).Where(s => s < limits.SafeLimit).Append(limits.SafeLimit).ToList();
        int first = sizes.FindIndex(s => s > least);
        if (first > 0) sizes.RemoveRange(0, first);
        else if (first < 0) sizes.RemoveRange(0, sizes.Count - 1); // even the safe limit holds only the minimum
        int enough = sizes.FindIndex(s => s >= whole);
        if (enough >= 0) sizes.RemoveRange(enough + 1, sizes.Count - enough - 1);
        return sizes;
    }

    /// <summary>
    /// The size to suggest from what the test measured. tested: sizes in rising order with their late steps.
    /// capBytes: the largest size allowed (the safe limit, or less if Windows would not give more).
    /// wholeVideoBytes: the size that holds the whole video; more than that is never useful.
    /// The suggestion is the smallest size from which upward nothing was late, times TestMargin, rounded up to the
    /// step, and never above the cap. If the largest size tried still had late steps, that size is returned and
    /// flagged: a larger buffer was not possible, and the decoder cannot refill fast enough for this video.
    /// </summary>
    public static BufferSuggestion Suggest(IReadOnlyList<(long Bytes, int LateSteps)> tested, long capBytes, long wholeVideoBytes = long.MaxValue)
    {
        if (tested.Count == 0) return new BufferSuggestion(0, 0, false, false);
        int clean = tested.Count;
        while (clean > 0 && tested[clean - 1].LateSteps == 0) clean--;
        if (clean == tested.Count) return new BufferSuggestion(tested[^1].Bytes, 0, true, true);

        long smallest = tested[clean].Bytes;
        long wanted = RoundUp((long)(Math.Min(smallest, wholeVideoBytes) * TestMargin));
        if (wholeVideoBytes < wanted) wanted = Math.Max(Step, RoundUp(wholeVideoBytes));
        long suggested = Math.Min(wanted, capBytes);
        return new BufferSuggestion(suggested, smallest, false, suggested < wanted);
    }
}
