namespace FramePlayer.Core;

/// <summary>A frame's place in time: whole second since the first frame, and its number within that second.</summary>
public readonly record struct FrameSecond(int Second, int Ordinal);

/// <summary>What the labels need to know about a video. Frames are numbered from 0 in display order.</summary>
public interface IFrameTimeline
{
    int FrameCount { get; }

    /// <summary>Whole second (counted from the first frame's timestamp) and ordinal of a frame.</summary>
    FrameSecond Locate(int frame);

    /// <summary>The frame at (second, ordinal), or null when there is no such frame.</summary>
    int? FrameAt(int second, int ordinal);

    /// <summary>Whole milliseconds since the first frame's timestamp, rounded down; always within the second of Locate.</summary>
    long MillisecondsAt(int frame);
}

/// <summary>Timeline built from a list of timestamps. All arithmetic is exact (integers only).</summary>
public sealed class FrameTimeline : IFrameTimeline
{
    private readonly long[] _milliseconds;

    /// <param name="timestamps">One per frame, ascending, in units of timeBaseNumerator/timeBaseDenominator seconds.</param>
    public FrameTimeline(IReadOnlyList<long> timestamps, long timeBaseNumerator, long timeBaseDenominator)
    {
        if (timeBaseNumerator <= 0 || timeBaseDenominator <= 0)
            throw new ArgumentOutOfRangeException(nameof(timeBaseNumerator), "The time base must be positive.");
        _milliseconds = new long[timestamps.Count];
        for (int i = 0; i < _milliseconds.Length; i++)
        {
            if (i > 0 && timestamps[i] < timestamps[i - 1])
                throw new ArgumentException("Timestamps must be ascending.", nameof(timestamps));
            _milliseconds[i] = (long)((Int128)(timestamps[i] - timestamps[0]) * timeBaseNumerator * 1000 / timeBaseDenominator);
        }
    }

    /// <summary>Constant frame rate given as a fraction, e.g. 60/1 or 2399/20 (119.95).</summary>
    public static FrameTimeline ConstantRate(int frameCount, int rateNumerator, int rateDenominator)
    {
        var timestamps = new long[frameCount];
        for (int i = 0; i < frameCount; i++) timestamps[i] = i;
        return new FrameTimeline(timestamps, rateDenominator, rateNumerator);
    }

    public int FrameCount => _milliseconds.Length;

    public FrameSecond Locate(int frame)
    {
        int second = SecondOf(frame);
        return new FrameSecond(second, frame - FirstFrameFrom(second));
    }

    public int? FrameAt(int second, int ordinal)
    {
        if (second < 0 || ordinal < 0) return null;
        long frame = (long)FirstFrameFrom(second) + ordinal;
        return frame < _milliseconds.Length && SecondOf((int)frame) == second ? (int)frame : null;
    }

    public long MillisecondsAt(int frame) => _milliseconds[frame];

    private int SecondOf(int frame) => (int)(_milliseconds[frame] / 1000);

    /// <summary>First frame whose second is not before the given one.</summary>
    private int FirstFrameFrom(int second)
    {
        int low = 0, high = _milliseconds.Length;
        while (low < high)
        {
            int mid = (low + high) / 2;
            if (SecondOf(mid) < second) low = mid + 1; else high = mid;
        }
        return low;
    }
}
