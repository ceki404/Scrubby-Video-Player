using static FramePlayer.Core.Tests.T;
using S = FramePlayer.Core.SettingsSection;

namespace FramePlayer.Core.Tests;

internal static class IndexTests
{
    public static void Run()
    {
        string Show(IReadOnlyList<SettingsMatches> found) => string.Join(" | ", found.Select(m => $"{SettingsIndex.Title(m.Section)}: {string.Join(", ", m.Lines.Select(l => l.Title))}"));

        Test("settings index: six sections in order, every line is listed once", () =>
        {
            Same(["Playback", "Appearance", "Performance", "Saving", "Keyboard shortcuts", "About"], Enum.GetValues<S>().Select(SettingsIndex.Title));
            Same(SettingsIndex.All.Select(l => l.Section).Order(), SettingsIndex.All.Select(l => l.Section));
            Same(Enum.GetValues<SettingId>(), SettingsIndex.All.Select(l => l.Id).Distinct().Order());
            Equal(SettingsIndex.All.Count, SettingsIndex.All.Select(l => (l.Section, l.Block, l.Title)).Distinct().Count());
            True(SettingsIndex.All.All(l => l.Title.Length > 0 && l.Block.Length > 0), "every line has a title and a block");
            Equal(SettingsIndex.All.Count, Enum.GetValues<S>().Sum(s => SettingsIndex.In(s).Count));
        });
        Test("settings index: the lines of DESIGN.md 6.2 with their extra words", () =>
        {
            string Lines(S section) => string.Join("; ", SettingsIndex.In(section).Select(l => $"{l.Title} ({l.Keywords})"));
            Equal("Skip back (seconds jump rewind); Skip forward (seconds jump); Control bar setup (buttons controls bar layout); Show subtitles when a video has them (captions srt); "
                + "Smart reset (view zoom pan back undo); View in HDR (brightness colours monitor)", Lines(S.Playback));
            Equal("Theme (dark light colours look); Accent colour (color highlight); Text size (font bigger smaller scale); "
                + "Control bar size (icons buttons bigger smaller scale); Read-outs follow the control bar size (time frame stamp text); "
                + "Control bar setup (buttons controls bar layout); Timeline label (frame stamp time position drag); "
                + "Frame scrubbing (step frames buffer scrub); Frame stamp (position read-out jump); Pan and zoom (mouse wheel drag); "
                + "Clip options (loop range save clip); Number of tags (flags labels); Tag names and colours (flags labels)", Lines(S.Appearance));
            Equal("Graphics card (gpu nvidia amd intel memory); Buffer size (frame buffer memory gb); Run a test (benchmark speed measure); "
                + "Estimates for common NVIDIA cards (chart rtx gtx)", Lines(S.Performance));
            Equal("Save frames as (hdr standard png picture format); Standard colour depth (8-bit 16-bit png); Standard pictures folder (save location path); "
                + "HDR pictures folder (save location path); Clips folder (save location path video mp4); "
                + "Workspaces (profile work personal separate liked playlists)", Lines(S.Saving));
            Equal("About Scrubby (version ceki404 github ai made)", Lines(S.About));
            Same([BarPart.FrameScrubbing, BarPart.FrameStamp, BarPart.PanAndZoom, BarPart.ClipOptions], SettingsIndex.All.Where(l => l.BarPart != null).Select(l => l.BarPart!.Value));
            True(SettingsIndex.All.Where(l => l.BarPart != null).All(l => l.Section == S.Appearance && l.Block == "Control bar setup"), "the four switches stand on the page");
        });
        Test("settings index: Keyboard shortcuts has a line per action in list order, the 3× scrub after Next frame, the mouse last", () =>
        {
            var lines = SettingsIndex.In(S.KeyboardShortcuts);
            Same(PlayerActions.All.Select(a => (a.Action, a.Group, a.Name)), lines.Where(l => l.Id == SettingId.Shortcut).Select(l => (l.Action!.Value, l.Block, l.Title)));
            True(lines.Where(l => l.Id != SettingId.Shortcut).All(l => l.Action is null), "only shortcut lines name an action");
            int scrub = lines.ToList().FindIndex(l => l.Id == SettingId.FastScrub);
            Equal((PlayerAction.NextFrame, "3× scrub", "Frames"), (lines[scrub - 1].Action!.Value, lines[scrub].Title, lines[scrub].Block));
            Equal(SettingId.Mouse, lines[^1].Id);
            Same([.. PlayerActions.Groups, "Mouse"], lines.Select(l => l.Block).Distinct());
            Equal(PlayerAction.Mute, SettingsIndex.Line(SettingId.Shortcut, PlayerAction.Mute).Action);
        });
        Test("settings search: nothing typed, nothing found", () =>
        {
            Equal(0, SettingsIndex.Search("").Count);
            Equal(0, SettingsIndex.Search(null).Count);
            Equal(0, SettingsIndex.Search("  ,. ").Count);
            Equal(0, SettingsIndex.Search("xylophone").Count);
            Equal(0, SettingsIndex.Search("hdr xylophone").Count);
        });
        Test("settings search: words in titles, any capitals, grouped by section in order", () =>
        {
            Equal("Playback: View in HDR | Saving: Save frames as, HDR pictures folder", Show(SettingsIndex.Search("hdr")));
            Equal(Show(SettingsIndex.Search("hdr")), Show(SettingsIndex.Search("  HdR ")));
            Equal("Appearance: Theme", Show(SettingsIndex.Search("Theme")));
            Equal("Playback: Skip back, Skip forward | Keyboard shortcuts: Skip back, Skip forward", Show(SettingsIndex.Search("skip")));
            Equal("Appearance: Read-outs follow the control bar size, Timeline label, Frame stamp", Show(SettingsIndex.Search("stamp")));
            Equal("Appearance: Text size, Control bar size, Read-outs follow the control bar size | Performance: Buffer size", Show(SettingsIndex.Search("size")));
        });
        Test("settings search: anywhere in a word", () =>
        {
            Equal("Appearance: Frame scrubbing | Keyboard shortcuts: 3× scrub | About: About Scrubby", Show(SettingsIndex.Search("crub")));
            Equal("Appearance: Accent colour", Show(SettingsIndex.Search("ccen")));
            Equal("Playback: Show subtitles when a video has them | Keyboard shortcuts: Subtitles on or off, Subtitles earlier, Subtitles later", Show(SettingsIndex.Search("btit")));
            Equal("Appearance: Read-outs follow the control bar size, Frame stamp", Show(SettingsIndex.Search("read-out")));
        });
        Test("settings search: every word typed must fit", () =>
        {
            Equal("Saving: Standard pictures folder, HDR pictures folder, Clips folder", Show(SettingsIndex.Search("folder")));
            Equal("Saving: Clips folder", Show(SettingsIndex.Search("folder clips")));
            Equal("Saving: Clips folder", Show(SettingsIndex.Search("cli FOLD")));
            Equal("Playback: Smart reset | Keyboard shortcuts: Reset pan and zoom, Reset pan", Show(SettingsIndex.Search("reset pan")));
            Equal("Saving: Standard colour depth", Show(SettingsIndex.Search("16-bit")));
        });
        Test("settings search: by extra words, but not by block or section name", () =>
        {
            Equal("Performance: Graphics card", Show(SettingsIndex.Search("gpu")));
            Equal("Appearance: Accent colour", Show(SettingsIndex.Search("color")));
            Equal("Appearance: Number of tags, Tag names and colours", Show(SettingsIndex.Search("flags")));
            Equal("Playback: Control bar setup | Appearance: Control bar size, Read-outs follow the control bar size, Control bar setup", Show(SettingsIndex.Search("control bar")));
            Equal("Saving: Workspaces", Show(SettingsIndex.Search("profile")));
            Equal("About: About Scrubby", Show(SettingsIndex.Search("github")));
            Equal(0, SettingsIndex.Search("saving").Count);
            Equal(0, SettingsIndex.Search("skipping").Count);
        });
        Test("settings search: a shortcut is also found by the name of its current key", () =>
        {
            Equal(PlayerActions.All.Count + 1, SettingsIndex.Search("shortcut").Single().Lines.Count);
            var keys = PlayerActions.All.ToDictionary(a => a.Action, a => a.DefaultKey);
            Equal("Keyboard shortcuts: Previous video, Next video", Show(SettingsIndex.Search("page", a => keys[a])));
            Equal("Saving: Workspaces | Keyboard shortcuts: Play or pause", Show(SettingsIndex.Search("space", a => keys[a])));
            Equal("Saving: Workspaces", Show(SettingsIndex.Search("space")));
            keys[PlayerAction.Mute] = new KeyCombo(0x20);
            keys[PlayerAction.PlayPause] = null;
            Equal("Saving: Workspaces | Keyboard shortcuts: Mute", Show(SettingsIndex.Search("space", a => keys[a])));
            Equal("Keyboard shortcuts: 3× scrub, Save clip, Open video, Settings", Show(SettingsIndex.Search("ctrl", a => keys[a])));
        });
    }
}
