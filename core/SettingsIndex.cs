namespace FramePlayer.Core;

/// <summary>Names every line the search field of the settings window can find (DESIGN.md 6.2).</summary>
public enum SettingId
{
    // Playback
    SkipBack, SkipForward, BarSetupLink, SubtitlesByDefault, SmartReset, ViewInHdr,
    // Appearance; the four switches stand on the Control bar setup page
    Theme, Accent, TextSize, BarSize, ReadoutsFollowBar, BarSetup, TimelineLabel, FrameScrubbing, FrameStamp, PanAndZoom, ClipOptions, TagCount, TagList,
    // Performance
    GraphicsCard, BufferSize, BufferTest, BufferChart,
    // Saving
    SaveMode, StandardDepth, PicturesFolder, HdrFolder, ClipsFolder, Workspaces,
    // Keyboard shortcuts: one Shortcut line per action (see SettingLine.Action)
    Shortcut, FastScrub, Mouse,
    // About
    About,
}

/// <summary>One line of the settings window that the search finds.</summary>
/// <param name="Block">Title of the block (or page) the line stands in.</param>
/// <param name="Title">What the search result shows.</param>
/// <param name="Keywords">Extra words the search finds the line by; never shown.</param>
/// <param name="Action">For a Shortcut line: the action it sets the key of.</param>
public sealed record SettingLine(SettingId Id, SettingsSection Section, string Block, string Title, string Keywords = "", PlayerAction? Action = null)
{
    /// <summary>For the four switches of Control bar setup: which one. Opening such a line opens that page.</summary>
    public BarPart? BarPart => Id switch
    {
        SettingId.FrameScrubbing => Core.BarPart.FrameScrubbing,
        SettingId.FrameStamp => Core.BarPart.FrameStamp,
        SettingId.PanAndZoom => Core.BarPart.PanAndZoom,
        SettingId.ClipOptions => Core.BarPart.ClipOptions,
        _ => null,
    };
}

/// <summary>The lines of one section that a search found, in the order of the section.</summary>
public sealed record SettingsMatches(SettingsSection Section, IReadOnlyList<SettingLine> Lines);

/// <summary>The search index of the settings window: the table of DESIGN.md 6.2 as data.</summary>
public static class SettingsIndex
{
    public const string BarSetupTitle = "Control bar setup";

    private const SettingsSection Playback = SettingsSection.Playback, Appearance = SettingsSection.Appearance,
        Performance = SettingsSection.Performance, Saving = SettingsSection.Saving,
        Shortcuts = SettingsSection.KeyboardShortcuts, About = SettingsSection.About;

    /// <summary>The section's name in the list on the left.</summary>
    public static string Title(SettingsSection section) => section switch
    {
        SettingsSection.KeyboardShortcuts => "Keyboard shortcuts",
        _ => section.ToString(),
    };

    /// <summary>All lines: sections in the order of the list, lines in the order they stand in their section.</summary>
    public static IReadOnlyList<SettingLine> All { get; } =
    [
        new(SettingId.SkipBack, Playback, "Skipping", "Skip back", "seconds jump rewind"),
        new(SettingId.SkipForward, Playback, "Skipping", "Skip forward", "seconds jump"),
        new(SettingId.BarSetupLink, Playback, "Skipping", BarSetupTitle, "buttons controls bar layout"),
        new(SettingId.SubtitlesByDefault, Playback, "Subtitles", "Show subtitles when a video has them", "captions srt"),
        new(SettingId.SmartReset, Playback, "Resetting the view", "Smart reset", "view zoom pan back undo"),
        new(SettingId.ViewInHdr, Playback, "HDR", "View in HDR", "brightness colours monitor"),

        new(SettingId.Theme, Appearance, "Theme", "Theme", "dark light colours look"),
        new(SettingId.Accent, Appearance, "Theme", "Accent colour", "color highlight"),
        new(SettingId.TextSize, Appearance, "Sizes", "Text size", "font bigger smaller scale"),
        new(SettingId.BarSize, Appearance, "Sizes", "Control bar size", "icons buttons bigger smaller scale"),
        new(SettingId.ReadoutsFollowBar, Appearance, "Sizes", "Read-outs follow the control bar size", "time frame stamp text"),
        new(SettingId.BarSetup, Appearance, "Controls bar", BarSetupTitle, "buttons controls bar layout"),
        new(SettingId.TimelineLabel, Appearance, "Controls bar", "Timeline label", "frame stamp time position drag"),
        new(SettingId.FrameScrubbing, Appearance, BarSetupTitle, "Frame scrubbing", "step frames buffer scrub"),
        new(SettingId.FrameStamp, Appearance, BarSetupTitle, "Frame stamp", "position read-out jump"),
        new(SettingId.PanAndZoom, Appearance, BarSetupTitle, "Pan and zoom", "mouse wheel drag"),
        new(SettingId.ClipOptions, Appearance, BarSetupTitle, "Clip options", "loop range save clip"),
        new(SettingId.TagCount, Appearance, "Tags", "Number of tags", "flags labels"),
        new(SettingId.TagList, Appearance, "Tags", "Tag names and colours", "flags labels"),

        new(SettingId.GraphicsCard, Performance, "Graphics card", "Graphics card", "gpu nvidia amd intel memory"),
        new(SettingId.BufferSize, Performance, "Frame buffer", "Buffer size", "frame buffer memory gb"),
        new(SettingId.BufferTest, Performance, "Test", "Run a test", "benchmark speed measure"),
        new(SettingId.BufferChart, Performance, "Estimates for common NVIDIA cards", "Estimates for common NVIDIA cards", "chart rtx gtx"),

        new(SettingId.SaveMode, Saving, "Pictures", "Save frames as", "hdr standard png picture format"),
        new(SettingId.StandardDepth, Saving, "Pictures", "Standard colour depth", "8-bit 16-bit png"),
        new(SettingId.PicturesFolder, Saving, "Standard pictures", "Standard pictures folder", "save location path"),
        new(SettingId.HdrFolder, Saving, "HDR pictures", "HDR pictures folder", "save location path"),
        new(SettingId.ClipsFolder, Saving, "Clips", "Clips folder", "save location path video mp4"),
        new(SettingId.Workspaces, Saving, "Workspaces", "Workspaces", "profile work personal separate liked playlists"),

        .. ShortcutLines(),
        new(SettingId.Mouse, Shortcuts, "Mouse", "Mouse", "wheel zoom pan button"),

        new(SettingId.About, About, "About", "About " + AppInfo.Name, "version ceki404 github ai made"),
    ];

    /// <summary>The lines of one section, in order.</summary>
    public static IReadOnlyList<SettingLine> In(SettingsSection section) => [.. All.Where(l => l.Section == section)];

    /// <summary>The first line with this id; for Shortcut, the line of the action.</summary>
    public static SettingLine Line(SettingId id, PlayerAction? action = null) => All.First(l => l.Id == id && (action is null || l.Action == action));

    /// <summary>
    /// What the search field shows: the lines in which every word typed is found, anywhere in a word of the title or
    /// of the extra words. Capital letters do not matter. Grouped by section in the order of the list; empty when
    /// nothing was typed or nothing fits.
    /// </summary>
    /// <param name="keyOf">The current key of an action: a shortcut line is also found by the name of its key.</param>
    public static IReadOnlyList<SettingsMatches> Search(string? text, Func<PlayerAction, KeyCombo?>? keyOf = null)
    {
        var wanted = Words(text ?? "");
        if (wanted.Count == 0) return [];
        return [.. All
            .Where(line => wanted.All(w => WordsOf(line, keyOf).Any(word => word.Contains(w, StringComparison.OrdinalIgnoreCase))))
            .GroupBy(line => line.Section)
            .OrderBy(g => g.Key)
            .Select(g => new SettingsMatches(g.Key, [.. g]))];
    }

    private static readonly Dictionary<SettingLine, List<string>> Haystack = All.ToDictionary(l => l, l => Words($"{l.Title} {l.Keywords}"));

    private static IEnumerable<string> WordsOf(SettingLine line, Func<PlayerAction, KeyCombo?>? keyOf) =>
        line.Action is { } action && keyOf?.Invoke(action) is { } key ? Haystack[line].Concat(Words(string.Join(" ", KeyNames.Caps(key)))) : Haystack[line];

    /// <summary>One line per action in the order of the list, the fixed 3× scrub line after Next frame.</summary>
    private static IEnumerable<SettingLine> ShortcutLines()
    {
        foreach (var info in PlayerActions.All)
        {
            yield return new(SettingId.Shortcut, Shortcuts, info.Group, info.Name, "key shortcut", info.Action);
            if (info.Action == PlayerAction.NextFrame)
                yield return new(SettingId.FastScrub, Shortcuts, info.Group, PlayerActions.FastScrubName, "key shortcut ctrl");
        }
    }

    /// <summary>Letters and digits make words; everything else separates them.</summary>
    private static List<string> Words(string text)
    {
        var words = new List<string>();
        int start = -1;
        for (int i = 0; i <= text.Length; i++)
        {
            bool inWord = i < text.Length && char.IsLetterOrDigit(text[i]);
            if (inWord && start < 0) start = i;
            if (!inWord && start >= 0)
            {
                words.Add(text[start..i]);
                start = -1;
            }
        }
        return words;
    }
}
