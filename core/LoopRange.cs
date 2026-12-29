namespace FramePlayer.Core;

/// <summary>
/// The loop range of the open video (DESIGN.md 4.4): a start and an end frame, both inside the range, and whether it
/// is switched on. A range is at least two frames (one only in a video of a single frame). Unchanging; every change
/// gives a new one, so the playback thread can read it freely. Start with None for each opened video.
/// </summary>
public sealed record LoopRange
{
    /// <summary>The shortest range, in frames.</summary>
    public const int MinLength = 2;

    private LoopRange(int frameCount, int start, int end, bool isOn, bool isSet) =>
        (FrameCount, Start, End, IsOn, IsSet) = (frameCount, start, end, isOn, isSet);

    /// <summary>No range yet: off, and the first switch-on decides where it lies.</summary>
    public static LoopRange None(int frameCount) => new(Math.Max(frameCount, 1), 0, Math.Max(frameCount, 1) - 1, false, false);

    public int FrameCount { get; }
    public int Start { get; }
    public int End { get; }
    /// <summary>Playback loops, the band is drawn, Save clip is enabled.</summary>
    public bool IsOn { get; }
    /// <summary>False until the range was switched on or set for the first time on this video.</summary>
    public bool IsSet { get; }

    /// <summary>Number of frames in the range.</summary>
    public int Length => End - Start + 1;

    /// <summary>
    /// The Loop range button. The first switch-on makes the range from the current frame to the last frame (from the
    /// frame before it when the video stands on its last frame); later ones bring the old range back.
    /// </summary>
    public LoopRange Toggle(int currentFrame) =>
        IsOn ? new(FrameCount, Start, End, false, true)
        : IsSet ? new(FrameCount, Start, End, true, true)
        : new(FrameCount, Math.Clamp(currentFrame, 0, LastStart), Last, true, true);

    /// <summary>
    /// The Loop range start key: the range starts at this frame and is switched on. Set at or after the end, the end
    /// moves to the last frame. On the last frame itself the start is the frame before it.
    /// </summary>
    public LoopRange SetStart(int frame)
    {
        frame = Math.Clamp(frame, 0, LastStart);
        return new(FrameCount, frame, IsSet && frame < End ? End : Last, true, true);
    }

    /// <summary>
    /// The Loop range end key: the range ends at this frame and is switched on. Set at or before the start, the start
    /// moves to frame 0. On frame 0 itself the end is frame 1.
    /// </summary>
    public LoopRange SetEnd(int frame)
    {
        frame = Math.Clamp(frame, FirstEnd, Last);
        return new(FrameCount, IsSet && frame > Start ? Start : 0, frame, true, true);
    }

    /// <summary>The start handle dragged to a place on the timeline (in frames, may lie between two): snaps to the nearest frame and stops one frame before the end handle.</summary>
    public LoopRange DragStart(double position) => new(FrameCount, Math.Clamp(Snap(position), 0, Math.Max(End - 1, 0)), End, IsOn, IsSet);

    /// <summary>The end handle dragged: snaps to the nearest frame and stops one frame after the start handle.</summary>
    public LoopRange DragEnd(double position) => new(FrameCount, Start, Math.Clamp(Snap(position), Math.Min(Start + 1, Last), Last), IsOn, IsSet);

    /// <summary>Whether the frame lies in the range, on or off.</summary>
    public bool Contains(int frame) => frame >= Start && frame <= End;

    /// <summary>
    /// The frame playback shows after this one: the start frame after the end frame while the range is on, otherwise
    /// the next frame. A result equal to FrameCount means the video is over. Stepping never asks: it is not limited.
    /// </summary>
    public int After(int frame) => IsOn && frame == End ? Start : frame + 1;

    private int Last => FrameCount - 1;
    /// <summary>The latest frame a range can start at, and the earliest it can end at.</summary>
    private int LastStart => Math.Max(Last - (MinLength - 1), 0);
    private int FirstEnd => Math.Min(MinLength - 1, Last);

    private int Snap(double position) =>
        double.IsNaN(position) ? 0 : (int)Math.Clamp(Math.Round(position, MidpointRounding.AwayFromZero), 0, Last);
}
