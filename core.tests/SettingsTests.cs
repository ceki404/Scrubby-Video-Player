using System.Text.Json.Nodes;
using static FramePlayer.Core.Tests.T;

namespace FramePlayer.Core.Tests;

internal static class SettingsTests
{
    private static readonly DefaultFolders Folders = new(@"C:\somewhere\Scrubby", @"C:\somewhere\Scrubby\HDR", @"C:\videos\Scrubby");

    public static void Run()
    {
        string data = Path.Combine(Tmp, "settings"), file = Path.Combine(data, "settings.json");
        SettingsStore Open() => new(data, Folders);
        void Put(string text)
        {
            Directory.CreateDirectory(data);
            foreach (string old in Directory.GetFiles(data)) File.Delete(old);
            File.WriteAllText(file, text);
        }
        void IsDefault(AppSettings s)
        {
            Equal((10, 10, false, false, true, RepeatMode.Off),
                (s.SkipBackSeconds, s.SkipForwardSeconds, s.SubtitlesByDefault, s.SmartReset, s.ViewInHdr, s.Repeat));
            Equal((AppTheme.Dark, Accent.Sandstone, new BarParts(true, false, true, true), TagSet.Default), (s.Theme, s.Accent, s.Bar, s.Tags));
            Equal((100, 100d, true, TimelineLabel.FrameStamp), (s.TextSize, s.BarSize, s.ReadoutsFollowBar, s.TimelineLabel));
            Equal((false, "default"), (s.WorkspacesOn, s.LastWorkspace));
            Equal(null, s.BufferGb);
            Equal((SaveMode.Standard, StandardDepth.Bits8), (s.SaveMode, s.StandardDepth));
            Equal((Folders.Pictures, Folders.Hdr, Folders.Clips), (s.PicturesFolder, s.HdrFolder, s.ClipsFolder));
            Equal(null, s.Window);
            Equal((false, 300d, true, 0.5, 1d, false, false),
                (s.WindowMaximised, s.SideMenuWidth, s.SideMenuShown, s.SplitRatio, s.Volume, s.Muted, s.FullscreenControls));
            Equal((SettingsSection.Playback, SideMenuTab.Liked), (s.LastSettingsSection, s.SideMenuTab));
            Equal(0, s.OpenPlaylists.Count);
            True(PlayerActions.All.All(a => s.Keys[a.Action] == a.DefaultKey), "default keys");
        }

        Test("settings: defaults without a file, and nothing is written for just looking", () =>
        {
            using (var store = Open()) IsDefault(store.Current);
            True(!File.Exists(file), "no file yet");
        });
        Test("settings: the lists the settings window offers", () =>
        {
            Same([3, 5, 10, 15, 30, 45, 60], AppSettings.SkipChoices);
            Same([85, 100, 115, 130, 150], AppSettings.TextSizes);
            Same(["Playback", "Appearance", "Performance", "Saving", "KeyboardShortcuts", "About"], Enum.GetNames<SettingsSection>());
            var tokens = JsonNode.Parse(File.ReadAllText(Path.Combine(Root, "..", "design-system", "tokens.json")))!.ToJsonString();
            Equal(16, Enum.GetValues<Accent>().Length);
            foreach (string accent in Enum.GetNames<Accent>())
                True(tokens.Contains($"\"name\":\"accent-{accent.ToLowerInvariant()}\""), $"{accent} is in tokens.json");
            foreach (string colour in Enum.GetNames<TagColour>()) True(Enum.TryParse<Accent>(colour, out _), $"{colour} is an accent");
        });
        Test("settings: everything survives a restart", () =>
        {
            AppSettings saved;
            using (var store = Open())
            {
                store.Update(s => s with
                {
                    SkipBackSeconds = 3, SkipForwardSeconds = 60, SubtitlesByDefault = true, SmartReset = true, ViewInHdr = false,
                    Repeat = RepeatMode.All, Theme = AppTheme.Light, Accent = Accent.Sagebrush, Bar = new(false, true, false, false),
                    Tags = TagSet.Default.WithCount(7).WithName(2, "Çekim 日本").WithColour(0, TagColour.Olive), BufferGb = 2.5,
                    TextSize = 130, BarSize = 117.25, ReadoutsFollowBar = false, TimelineLabel = TimelineLabel.Both, WorkspacesOn = true, LastWorkspace = "w1",
                    SaveMode = SaveMode.Both, StandardDepth = StandardDepth.Bits16,
                    PicturesFolder = @"D:\çekim\frames", HdrFolder = @"D:\hdr", ClipsFolder = @"E:\clips",
                    Window = new(-1200.5, 20, 1280, 800), WindowMaximised = true, SideMenuWidth = 312, SideMenuShown = false,
                    SplitRatio = 0.37, SideMenuTab = SideMenuTab.Playlists, OpenPlaylists = ["b7", "a1"], Volume = 0.65, Muted = true, FullscreenControls = true,
                    LastSettingsSection = SettingsSection.KeyboardShortcuts, SettingsWindow = new(5, 6),
                });
                var keys = new KeyBindings(store);
                var draft = keys.StartDraft();
                draft.Set(PlayerAction.Rotate, new('T', KeyModifiers.Shift | KeyModifiers.Alt));
                draft.Set(PlayerAction.Repeat, new('Y'));
                draft.Clear(PlayerAction.Mute);
                True(keys.Save(draft), "keys saved");
                saved = store.Current;
            }
            using (var store = Open())
            {
                Same(saved.Keys.OrderBy(k => k.Key), store.Current.Keys.OrderBy(k => k.Key));
                Same(["b7", "a1"], store.Current.OpenPlaylists);
                Equal(saved with { Keys = store.Current.Keys, OpenPlaylists = store.Current.OpenPlaylists }, store.Current);
                Equal((new KeyCombo('T', KeyModifiers.Shift | KeyModifiers.Alt), new KeyCombo('Y'), null),
                    (store.Current.Keys[PlayerAction.Rotate], store.Current.Keys[PlayerAction.Repeat], store.Current.Keys[PlayerAction.Mute]));
                Equal(("Çekim 日本", TagColour.Olive, 7), (store.Current.Tags[2]!.Name, store.Current.Tags[0]!.Colour, store.Current.Tags.Count));
            }
            True(!File.Exists(file + ".tmp") && !File.Exists(file + ".bad"), "no leftovers");
        });
        Test("settings: folders left at their default are not stored, so they follow the PC", () =>
        {
            Put("{}");
            using (var store = Open()) store.Update(s => s with { ClipsFolder = @"E:\clips", Muted = true });
            var written = JsonNode.Parse(File.ReadAllText(file))!;
            Equal((null, null, @"E:\clips"), ((string?)written["picturesFolder"], (string?)written["hdrFolder"], (string?)written["clipsFolder"]));
            using var elsewhere = new SettingsStore(data, new DefaultFolders(@"P:\pics", @"P:\pics\HDR", @"P:\vids"));
            Equal((@"P:\pics", @"P:\pics\HDR", @"E:\clips"),
                (elsewhere.Current.PicturesFolder, elsewhere.Current.HdrFolder, elsewhere.Current.ClipsFolder));
        });
        Test("settings: change event only for real changes", () =>
        {
            Put("{}");
            using var store = Open();
            int events = 0;
            store.Changed += (_, _) => events++;
            store.Update(s => s with { Volume = 0.5 });
            store.Update(s => s with { Volume = 0.5 });
            store.Update(s => s with { Tags = TagSet.Default.WithCount(4), Bar = BarParts.Default, SkipBackSeconds = 10 });
            Equal(1, events);
            store.Update(s => s with { Tags = s.Tags.WithName(0, "Best") });
            Equal(2, events);
        });
        Test("settings: written by itself soon, and at once on Flush", () =>
        {
            Put("{}");
            using var store = Open();
            store.Update(s => s with { Muted = true });
            WaitFor(() => File.ReadAllText(file).Contains("\"muted\": true"), "delayed write");
            store.Update(s => s with { Volume = 0.25 });
            True(store.Flush(), "flush succeeds");
            True(File.ReadAllText(file).Contains("0.25"), "flushed");
        });
        Test("settings: corrupt files give defaults and are kept as .bad", () =>
        {
            foreach (string text in new[] { "", "{ \"volume\": 0.", "[]", "null", "hello", "\0\0\0\0", "{\"a\":1,\"a\":2}" })
            {
                Put(text);
                using (var store = Open()) IsDefault(store.Current);
                Equal(text, File.ReadAllText(file + ".bad"));
            }
        });
        Test("settings: killed while writing (stray temp file, truncated main file)", () =>
        {
            Put("{\"muted\": true}");
            File.WriteAllText(file + ".tmp", "{\"muted\": fal");
            using (var store = Open())
            {
                Equal(true, store.Current.Muted, "main file still counts");
                store.Update(s => s with { Volume = 0.3 });
            }
            True(!File.Exists(file + ".tmp"), "stray temp replaced");

            File.WriteAllText(file, File.ReadAllText(file)[..40]);
            File.WriteAllText(file + ".tmp", "{");
            using (var store = Open())
            {
                IsDefault(store.Current);
                store.Update(s => s with { Volume = 0.4 });
            }
            using (var store = Open()) Equal(0.4, store.Current.Volume);
            True(File.Exists(file + ".bad"), "kept aside");
        });
        Test("settings: a file written by 0.9.0 loads; its keys are dropped, its save format becomes mode and depth", () =>
        {
            string Old(string format, string folder) => $$"""
                {
                  "saveFolder": {{folder}},
                  "saveFormat": "{{format}}",
                  "window": { "left": 100, "top": 50, "width": 1280, "height": 800 },
                  "windowMaximised": true,
                  "sideMenuWidth": 300,
                  "sideMenuShown": false,
                  "splitRatio": 0.4,
                  "volume": 0.8,
                  "muted": true,
                  "fullscreenControls": true,
                  "lastSettingsPane": "Keys",
                  "settingsWindow": { "left": 7, "top": 8 },
                  "keys": {
                    "PlayPause": { "vk": 32, "modifiers": "None" },
                    "NextFrame": { "vk": 39, "modifiers": "None" },
                    "PreviousFrame": { "vk": 37, "modifiers": "None" },
                    "VolumeUp": { "vk": 38, "modifiers": "Ctrl" },
                    "Rotate": { "vk": 84, "modifiers": "None" },
                    "ResetZoom": { "vk": 90, "modifiers": "None" },
                    "Fullscreen": { "vk": 70, "modifiers": "None" },
                    "Mute": null
                  }
                }
                """;
            foreach (var (format, mode, depth) in new[]
                     {
                         ("Sdr8", SaveMode.Standard, StandardDepth.Bits8), ("Sdr16", SaveMode.Standard, StandardDepth.Bits16),
                         ("HdrPng", SaveMode.Hdr, StandardDepth.Bits8),
                     })
            {
                Put(Old(format, "null"));
                using var store = Open();
                var s = store.Current;
                Equal((mode, depth), (s.SaveMode, s.StandardDepth), format);
                Equal((new WindowBounds(100, 50, 1280, 800), true, 300d, false, 0.4, 0.8, true, true, new WindowPoint(7, 8)),
                    (s.Window, s.WindowMaximised, s.SideMenuWidth, s.SideMenuShown, s.SplitRatio, s.Volume, s.Muted, s.FullscreenControls, s.SettingsWindow));
                Equal((Folders.Pictures, Folders.Hdr, Folders.Clips), (s.PicturesFolder, s.HdrFolder, s.ClipsFolder));
                True(PlayerActions.All.All(a => s.Keys[a.Action] == a.DefaultKey), "the new default keys, not the old ones");
                IsDefault(s with
                {
                    SaveMode = SaveMode.Standard, StandardDepth = StandardDepth.Bits8, Window = null, WindowMaximised = false, SideMenuWidth = 300,
                    SideMenuShown = true, SplitRatio = 0.5, Volume = 1, Muted = false, FullscreenControls = false, SettingsWindow = null,
                });
                True(!File.Exists(file + ".bad"), "nothing wrong with the file");
            }

            Put(Old("Sdr16", "\"D:\\\\my frames\""));
            using (var store = Open())
            {
                Equal(@"D:\my frames", store.Current.PicturesFolder, "the chosen folder stays the folder for standard pictures");
                store.Update(s => s with { Volume = 0.5 });
            }
            var written = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
            Same([false, false, false, false], new[] { "saveFolder", "saveFormat", "lastSettingsPane", "keys" }.Select(written.ContainsKey));
            Equal((@"D:\my frames", "Standard", 16, 2), ((string?)written["picturesFolder"], (string?)written["saveMode"], (int)written["standardDepth"]!, (int)written["version"]!));
            using (var store = Open())
                Equal((@"D:\my frames", SaveMode.Standard, StandardDepth.Bits16), (store.Current.PicturesFolder, store.Current.SaveMode, store.Current.StandardDepth));
        });
        Test("settings: unknown fields and actions survive; bad values cost only themselves", () =>
        {
            Put("""
                {"future": {"x": [1, 2]}, "volume": "loud", "saveMode": "Jxl", "standardDepth": 12, "sideMenuWidth": 5000, "muted": true,
                 "window": {"left": 3}, "lastSettingsSection": 7, "skipBackSeconds": 7, "skipForwardSeconds": 45, "theme": "Blue",
                 "accent": "sky", "repeat": 5, "sideMenuTab": "Recent", "bufferGb": -1, "smartReset": "yes", "viewInHdr": false,
                 "bar": {"frameStamp": true, "panAndZoom": 0, "clipOptions": false}, "picturesFolder": "", "clipsFolder": 5,
                 "textSize": 110, "barSize": 500, "readoutsFollowBar": 1, "timelineLabel": "Clock", "workspacesOn": "on", "lastWorkspace": 3,
                 "shortcuts": {"Teleport": {"vk": 84}, "Rotate": {"vk": 84}, "Like": "L", "Mute": null}}
                """);
            using (var store = Open())
            {
                var s = store.Current;
                Equal((1d, SaveMode.Standard, StandardDepth.Bits8, 480d, true), (s.Volume, s.SaveMode, s.StandardDepth, s.SideMenuWidth, s.Muted));
                Equal((null, SettingsSection.Playback, 10, 45), (s.Window, s.LastSettingsSection, s.SkipBackSeconds, s.SkipForwardSeconds));
                Equal((AppTheme.Dark, Accent.Sandstone, RepeatMode.Off, SideMenuTab.Liked), (s.Theme, s.Accent, s.Repeat, s.SideMenuTab));
                Equal((null, false, false), (s.BufferGb, s.SmartReset, s.ViewInHdr));
                Equal((100, 160d, true, TimelineLabel.FrameStamp), (s.TextSize, s.BarSize, s.ReadoutsFollowBar, s.TimelineLabel));
                Equal((false, "default"), (s.WorkspacesOn, s.LastWorkspace));
                Equal(new BarParts(true, true, true, false), s.Bar);
                Equal((Folders.Pictures, Folders.Clips), (s.PicturesFolder, s.ClipsFolder));
                Equal(new KeyCombo('T'), s.Keys[PlayerAction.Rotate]);
                Equal(new KeyCombo('L'), s.Keys[PlayerAction.Like]);
                Equal(null, s.Keys[PlayerAction.Mute]);
                store.Update(x => x with { Volume = 0.5 });
            }
            var written = JsonNode.Parse(File.ReadAllText(file))!;
            Equal("[1,2]", written["future"]!["x"]!.ToJsonString());
            Equal(84, (int)written["shortcuts"]!["Teleport"]!["vk"]!);
        });
        Test("settings: tags that are damaged in the file are repaired", () =>
        {
            Put("""
                {"tags": {"count": 12, "list": [{"name": "  Best  ", "colour": "Rose"}, {"name": "", "colour": "Rose"}, 5,
                                                 {"name": 3, "colour": "Pink"}, {"colour": "Sandstone"}]}}
                """);
            using var store = Open();
            var tags = store.Current.Tags;
            Equal(TagSet.DefaultCount, tags.Count);
            Same(["Best/Rose", "Tag 2/Mint", "Tag 3/Sky", "Tag 4/Lavender"], tags.Active.Select(t => $"{t.Name}/{t.Colour}"));
            Same(["Tag 5/Sandstone", "Tag 6/Terracotta", "Tag 7/Honey", "Tag 8/Olive"], tags.WithCount(8).Active.Skip(4).Select(t => $"{t.Name}/{t.Colour}"));
        });
        Test("settings: stored keys that break the rules are repaired", () =>
        {
            Put("""
                {"shortcuts": {"NextFrame": {"vk": 38}, "Rotate": {"vk": 27}, "SaveFrame": {"vk": 76},
                               "PreviousFrame": {"vk": 37, "modifiers": "Ctrl"}, "Mute": {"vk": 38, "modifiers": "Ctrl"},
                               "Repeat": {"vk": 89}, "LoopRange": {"vk": 89}}}
                """);
            using var store = Open();
            var k = store.Current.Keys;
            Equal(new KeyCombo(0x26), k[PlayerAction.NextFrame]);
            Equal(null, k[PlayerAction.VolumeUp], "its default ↑ is taken by the stored step key");
            Equal(new KeyCombo('R'), k[PlayerAction.Rotate], "Esc not allowed");
            Equal(new KeyCombo('L'), k[PlayerAction.SaveFrame], "stored key wins");
            Equal(null, k[PlayerAction.Like], "over a default");
            Equal(new KeyCombo('A'), k[PlayerAction.PreviousFrame], "Ctrl not allowed in a step key");
            Equal(new KeyCombo('M'), k[PlayerAction.Mute], "Ctrl+↑ is the 3× scrub now");
            Equal((new KeyCombo('Y'), null), (k[PlayerAction.Repeat], k[PlayerAction.LoopRange]), "the second of two stored on one key has no default to fall back to");
            Equal(0, new KeyDraft(k).Clashes().Count);
        });
        Test("settings: out-of-range and non-numbers are corrected", () =>
        {
            Put("{}");
            using var store = Open();
            store.Update(s => s with
            {
                Volume = double.NaN, SplitRatio = 3, SideMenuWidth = 1, Window = new(0, 0, double.PositiveInfinity, 5),
                SkipBackSeconds = 4, SkipForwardSeconds = -10, BufferGb = double.NaN, Accent = (Accent)99, Theme = (AppTheme)2,
                SaveMode = (SaveMode)(-1), StandardDepth = (StandardDepth)10, Repeat = (RepeatMode)3, HdrFolder = "",
                LastSettingsSection = (SettingsSection)6, SideMenuTab = (SideMenuTab)9, Tags = null!,
                TextSize = 0, BarSize = 12, TimelineLabel = (TimelineLabel)9, LastWorkspace = null!,
            });
            var s = store.Current;
            Equal((1d, 1d, 240d), (s.Volume, s.SplitRatio, s.SideMenuWidth));
            Equal(null, s.Window);
            Equal((10, 10, null, Accent.Sandstone, AppTheme.Dark), (s.SkipBackSeconds, s.SkipForwardSeconds, s.BufferGb, s.Accent, s.Theme));
            Equal((SaveMode.Standard, StandardDepth.Bits8, RepeatMode.Off, Folders.Hdr), (s.SaveMode, s.StandardDepth, s.Repeat, s.HdrFolder));
            Equal((SettingsSection.Playback, SideMenuTab.Liked, TagSet.Default), (s.LastSettingsSection, s.SideMenuTab, s.Tags));
            Equal((100, 80d, TimelineLabel.FrameStamp, "default"), (s.TextSize, s.BarSize, s.TimelineLabel, s.LastWorkspace));
            store.Update(x => x with { BarSize = double.NaN });
            Equal(100d, store.Current.BarSize);
            store.Update(x => x with { BufferGb = 0 });
            Equal(null, store.Current.BufferGb);
            store.Update(x => x with { BufferGb = 0.5 });
            Equal(0.5, store.Current.BufferGb);
            True(store.Flush(), "can be written");
        });
        Test("settings: keys with a clash can never be stored", () =>
        {
            Put("{}");
            using var store = Open();
            var clashing = new Dictionary<PlayerAction, KeyCombo?>(store.Current.Keys) { [PlayerAction.Rotate] = new KeyCombo('S') };
            store.Update(s => s with { Keys = clashing });
            Equal(0, new KeyDraft(store.Current.Keys).Clashes().Count);
            // Of two actions stored on one key, the one listed first keeps it (Rotate stands above Save frame since DESIGN.md 6.10).
            Equal((new KeyCombo('S'), null), (store.Current.Keys[PlayerAction.Rotate], store.Current.Keys[PlayerAction.SaveFrame]));
        });
        Test("settings: a blocked file does not throw; the write is reported and succeeds later", () =>
        {
            Put("{}");
            using var store = Open();
            using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                store.Update(s => s with { Muted = true });
                Equal(false, store.Flush());
                True(store.LastSaveError != null, "error reported");
            }
            Equal(true, store.Flush());
            Equal(null, store.LastSaveError);
        });
    }
}
