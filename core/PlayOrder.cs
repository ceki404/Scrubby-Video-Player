namespace FramePlayer.Core;

public enum PlaySourceKind { Folder, Liked, Playlist }

/// <summary>The list a video is played from: the one it was opened from. The default is the folder list.</summary>
/// <param name="PlaylistId">Set only for a playlist.</param>
public readonly record struct PlaySource(PlaySourceKind Kind, string? PlaylistId = null)
{
    public static PlaySource Folder => new(PlaySourceKind.Folder);
    public static PlaySource Liked => new(PlaySourceKind.Liked);
    public static PlaySource Playlist(string playlistId) => new(PlaySourceKind.Playlist, playlistId);
}

/// <summary>The Repeat button's three states.</summary>
public enum RepeatMode
{
    /// <summary>At the end the video stops on its last frame. Icon greyed.</summary>
    Off,
    /// <summary>The video starts again. Loop icon with a small 1.</summary>
    One,
    /// <summary>The next video of the list plays; after the last one, the first. Plain loop icon.</summary>
    All,
}

public static class RepeatModes
{
    /// <summary>A click on the Repeat button: Off → One → All → Off.</summary>
    public static RepeatMode Next(this RepeatMode mode) => mode switch
    {
        RepeatMode.Off => RepeatMode.One,
        RepeatMode.One => RepeatMode.All,
        _ => RepeatMode.Off,
    };
}

public enum EndAction
{
    /// <summary>Stay on the last frame, paused.</summary>
    Stop,
    /// <summary>Go to the first frame and keep playing.</summary>
    Restart,
    /// <summary>Open Next and play it.</summary>
    OpenNext,
}

/// <summary>What to do when playback reaches the end of the video. Next is set only for OpenNext.</summary>
public readonly record struct VideoEnd(EndAction Action, string? Next = null);

/// <summary>Previous, next and "what now?" within the list a video is played from. Lists are full paths in shown order.</summary>
public static class PlayOrder
{
    /// <summary>The paths of a liked or playlist list that can be played: missing files are skipped.</summary>
    public static IReadOnlyList<string> Paths(IEnumerable<TrackedVideo> videos) =>
        [.. videos.Where(v => v.IsAvailable).Select(v => v.Path)];

    /// <summary>The video before the current one, or null (button disabled). RepeatMode.All wraps to the last one.</summary>
    public static string? Previous(IReadOnlyList<string> list, string? current, RepeatMode repeat) => Step(list, current, repeat, -1);

    /// <summary>The video after the current one, or null (button disabled). RepeatMode.All wraps to the first one.</summary>
    public static string? Next(IReadOnlyList<string> list, string? current, RepeatMode repeat) => Step(list, current, repeat, +1);

    /// <summary>What happens when the current video has played to its end.</summary>
    public static VideoEnd AtEnd(IReadOnlyList<string> list, string? current, RepeatMode repeat) => repeat switch
    {
        RepeatMode.Off => new(EndAction.Stop),
        // A list with nothing else to play repeats this video.
        RepeatMode.All when Next(list, current, repeat) is { } next => new(EndAction.OpenNext, next),
        _ => new(EndAction.Restart),
    };

    /// <summary>Null also when the current video is not in the list (any more), or is the only one in it.</summary>
    private static string? Step(IReadOnlyList<string> list, string? current, RepeatMode repeat, int by)
    {
        int index = -1;
        for (int i = 0; i < list.Count && index < 0; i++)
            if (string.Equals(list[i], current, StringComparison.OrdinalIgnoreCase)) index = i;
        if (index < 0 || list.Count < 2) return null;
        int to = index + by;
        if (repeat == RepeatMode.All) to = (to + list.Count) % list.Count;
        return to >= 0 && to < list.Count ? list[to] : null;
    }
}
