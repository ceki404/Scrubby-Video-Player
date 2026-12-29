namespace FramePlayer.Core;

public enum PlayerAction
{
    PlayPause, NextFrame, PreviousFrame, JumpToPosition, Mute, VolumeUp, VolumeDown,
    Rotate, ResetPan, ResetZoom, Fullscreen, ShowControlsInFullscreen, SideMenu,
    Open, SaveFrame, Like, Settings,
    // new in 1.0.0
    SkipBack, SkipForward, PreviousVideo, NextVideo, Repeat,
    ResetPanAndZoom, ResetAll,
    Subtitles, SubtitlesEarlier, SubtitlesLater,
    LoopRange, LoopStart, LoopEnd, SaveClip,
}

/// <summary>One line of the Keyboard shortcuts section. DefaultKey is null for an action that starts without a key.</summary>
public sealed record PlayerActionInfo(PlayerAction Action, string Group, string Name, KeyCombo? DefaultKey)
{
    /// <summary>The name inside a sentence: without the "…" of names that open a window.</summary>
    public string NameInText => Name.TrimEnd('…');
}

/// <summary>All actions in the order of the Keyboard shortcuts section. The fixed 3× scrub line belongs after Next frame.</summary>
public static class PlayerActions
{
    /// <summary>The line that is not bound by hand: always Ctrl + the two step keys.</summary>
    public const string FastScrubName = "3× scrub";

    /// <summary>The groups in the order they are listed (DESIGN.md 6.10).</summary>
    public static IReadOnlyList<string> Groups { get; } = ["Playback", "Frames", "Sound and subtitles", "View", "Saving and clips", "App"];

    public static IReadOnlyList<PlayerActionInfo> All { get; } =
    [
        new(PlayerAction.PlayPause, "Playback", "Play or pause", new(Vk.Space)),
        new(PlayerAction.SkipBack, "Playback", "Skip back", new(Vk.Left)),
        new(PlayerAction.SkipForward, "Playback", "Skip forward", new(Vk.Right)),
        new(PlayerAction.PreviousVideo, "Playback", "Previous video", new(Vk.PageUp)),
        new(PlayerAction.NextVideo, "Playback", "Next video", new(Vk.PageDown)),
        new(PlayerAction.Repeat, "Playback", "Repeat", null),

        new(PlayerAction.PreviousFrame, "Frames", "Previous frame", new('A')),
        new(PlayerAction.NextFrame, "Frames", "Next frame", new('D')),
        new(PlayerAction.JumpToPosition, "Frames", "Jump to position", new('J')),

        new(PlayerAction.VolumeUp, "Sound and subtitles", "Volume up", new(Vk.Up)),
        new(PlayerAction.VolumeDown, "Sound and subtitles", "Volume down", new(Vk.Down)),
        new(PlayerAction.Mute, "Sound and subtitles", "Mute", new('M')),
        new(PlayerAction.Subtitles, "Sound and subtitles", "Subtitles on or off", new('C')),
        new(PlayerAction.SubtitlesEarlier, "Sound and subtitles", "Subtitles earlier", new('O')),
        new(PlayerAction.SubtitlesLater, "Sound and subtitles", "Subtitles later", new('P')),

        new(PlayerAction.ResetPanAndZoom, "View", "Reset pan and zoom", new('W')),
        new(PlayerAction.ResetPan, "View", "Reset pan", new('Q')),
        new(PlayerAction.ResetZoom, "View", "Reset zoom", new('E')),
        new(PlayerAction.Rotate, "View", "Rotate", new('R')),
        new(PlayerAction.ResetAll, "View", "Reset whole view", new(Vk.Backslash)),
        new(PlayerAction.Fullscreen, "View", "Fullscreen", new(Vk.Enter)),
        new(PlayerAction.ShowControlsInFullscreen, "View", "Controls in fullscreen", new('H')),
        new(PlayerAction.SideMenu, "View", "Side menu", new('B')),

        new(PlayerAction.SaveFrame, "Saving and clips", "Save frame", new('S')),
        new(PlayerAction.Like, "Saving and clips", "Like", new('L')),
        new(PlayerAction.LoopStart, "Saving and clips", "Loop range start", new(Vk.LeftBracket)),
        new(PlayerAction.LoopEnd, "Saving and clips", "Loop range end", new(Vk.RightBracket)),
        new(PlayerAction.LoopRange, "Saving and clips", "Loop range on or off", null),
        new(PlayerAction.SaveClip, "Saving and clips", "Save clip", new('S', KeyModifiers.Ctrl)),

        new(PlayerAction.Open, "App", "Open video", new('O', KeyModifiers.Ctrl)),
        new(PlayerAction.Settings, "App", "Settings", new(Vk.Comma, KeyModifiers.Ctrl)),
    ];

    private static readonly Dictionary<PlayerAction, PlayerActionInfo> ByAction = All.ToDictionary(a => a.Action);

    public static PlayerActionInfo Info(PlayerAction action) => ByAction[action];
}
