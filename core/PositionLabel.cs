using System.Text.RegularExpressions;

namespace FramePlayer.Core;

/// <summary>Result of reading the jump box: either a frame number or a message for the error bubble.</summary>
public readonly record struct JumpResult(int? Frame, string? Error)
{
    public bool IsValid => Frame.HasValue;
}

/// <summary>Position labels such as m02s14f037 (h01m02s14f037 from one hour up).</summary>
public static partial class PositionLabel
{
    /// <summary>Shown when no video is open.</summary>
    public const string Empty = "m––s––f–––";

    public const string UnreadableMessage = "Type a position like m02s14f037";
    public const string SecondsMessage = "Seconds go from 00 to 59";
    public const string MinutesMessage = "Minutes go from 00 to 59";

    // Unit letters are spelled in both cases on purpose: case-insensitive matching would also accept look-alike letters.
    [GeneratedRegex(@"\A(?:[hH]([0-9]+))?(?:[mM]([0-9]+))?(?:[sS]([0-9]+))?(?:[fF]([0-9]+))?\z")]
    private static partial Regex Pattern();

    public static string Format(IFrameTimeline timeline, int frame) => Format(timeline.Locate(frame));

    public static string Format(FrameSecond position)
    {
        int hours = position.Second / 3600;
        string label = $"m{position.Second / 60 % 60:00}s{position.Second % 60:00}f{position.Ordinal:000}";
        return hours > 0 ? $"h{hours:00}{label}" : label;
    }

    /// <summary>The total next to the read-out: the label of the last frame.</summary>
    public static string Total(IFrameTimeline timeline) =>
        timeline.FrameCount == 0 ? Empty : Format(timeline, timeline.FrameCount - 1);

    /// <summary>A frame's time as m:ss.mmm; with hours (h:mm:ss.mmm) when the video, not the position, is an hour or longer.</summary>
    public static string Time(IFrameTimeline timeline, int frame)
    {
        long time = timeline.MillisecondsAt(frame), seconds = time / 1000, minutes = seconds / 60;
        string rest = $"{seconds % 60:00}.{time % 1000:000}";
        return timeline.MillisecondsAt(timeline.FrameCount - 1) >= 3_600_000 ? $"{minutes / 60}:{minutes % 60:00}:{rest}" : $"{minutes}:{rest}";
    }

    /// <summary>What the label at the timeline handle shows: as the user chose, but only the time while the frame stamp is switched off.</summary>
    /// <param name="stampShown">BarParts.ShowsFrameStamp.</param>
    public static string ForTimeline(IFrameTimeline timeline, int frame, TimelineLabel choice, bool stampShown) =>
        !stampShown || choice == TimelineLabel.Time ? Time(timeline, frame)
        : choice == TimelineLabel.Both ? $"{Format(timeline, frame)} · {Time(timeline, frame)}"
        : Format(timeline, frame);

    /// <summary>Reads what was typed in the jump box. Never clamps or rounds.</summary>
    public static JumpResult Parse(string? text, IFrameTimeline timeline)
    {
        string compact = string.Concat((text ?? "").Where(c => !char.IsWhiteSpace(c)));
        var match = Pattern().Match(compact);
        if (compact.Length == 0 || !match.Success || timeline.FrameCount == 0) return Fail(UnreadableMessage);

        long hours = Number(match.Groups[1]), minutes = Number(match.Groups[2]);
        long seconds = Number(match.Groups[3]), ordinal = Number(match.Groups[4]);

        if (match.Groups[1].Success && minutes > 59) return Fail(MinutesMessage);
        if (seconds > 59) return Fail(SecondsMessage);

        long second = hours * 3600 + minutes * 60 + seconds;
        if (second > timeline.Locate(timeline.FrameCount - 1).Second)
            return Fail($"The video ends at {Total(timeline)}");

        if (timeline.FrameAt((int)second, (int)ordinal) is int frame) return new JumpResult(frame, null);

        int count = FramesInSecond(timeline, (int)second);
        return Fail(count == 0
            ? $"Second {seconds} has no frames"
            : $"Second {seconds} has frames 000 to {count - 1:000}");
    }

    private static JumpResult Fail(string message) => new(null, message);

    /// <summary>Absurdly long numbers are capped; the cap is still far outside any video.</summary>
    private static long Number(Group group) =>
        !group.Success ? 0 : long.TryParse(group.ValueSpan, out long value) ? Math.Min(value, int.MaxValue) : int.MaxValue;

    private static int FramesInSecond(IFrameTimeline timeline, int second)
    {
        if (timeline.FrameAt(second, 0) is not int first) return 0;
        int low = first, high = timeline.FrameCount - 1; // last frame that is still in this second
        while (low < high)
        {
            int mid = low + (high - low + 1) / 2;
            if (timeline.Locate(mid).Second == second) low = mid; else high = mid - 1;
        }
        return low - first + 1;
    }
}
