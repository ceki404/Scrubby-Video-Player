namespace FramePlayer.Ui;

/// <summary>One subtitle track of the open video, as the "…" menu lists it.</summary>
/// <param name="Name">As DESIGN.md 5.2 words it: "English", "English · Commentary", "Track 2", "English · SRT file".</param>
/// <param name="IsSupported">False for picture subtitles (Blu-ray, DVD): shown greyed, cannot be chosen.</param>
public sealed record SubtitleChoice(string Name, bool IsSupported = true);

/// <summary>
/// What the "…" menu needs to know about the open video's subtitles, and what it may change. The subtitles live in
/// the engine, which the kit does not know; the main window puts this in between. Everything is called on the
/// interface thread, and the setters return at once.
/// </summary>
public interface ISubtitleSource
{
    /// <summary>The tracks of the open video, in the order to list them. Empty: the video has no subtitles.</summary>
    IReadOnlyList<SubtitleChoice> Tracks { get; }
    /// <summary>The place in Tracks of the track that is shown while subtitles are on; -1 = none.</summary>
    int SelectedTrack { get; }
    /// <summary>Subtitles are shown.</summary>
    bool IsOn { get; }
    /// <summary>Later (+) or earlier (−) than the file says, in milliseconds.</summary>
    int DelayMs { get; }

    /// <summary>Anything above has changed, by the menu, a key or another video. Raised on the interface thread.</summary>
    event EventHandler? Changed;

    void SetOn(bool on);
    void SelectTrack(int index);
    void SetDelay(int ms);
}
