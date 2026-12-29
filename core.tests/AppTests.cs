using System.Text.Json.Nodes;
using static FramePlayer.Core.Tests.T;

namespace FramePlayer.Core.Tests;

/// <summary>App identity and the one-time move from 0.9.0's data folder. Only temp folders are written.</summary>
internal static class AppTests
{
    public static void Run()
    {
        int number = 0;
        void With(string name, Action<string, string, string> body) => Test("app: " + name, () =>
        {
            string dir = NewFolder($"app{++number}");
            body(dir, Path.Combine(dir, "FramePlayer"), Path.Combine(dir, "Scrubby"));
        });
        // Everything about a folder that must not change: names, contents, times.
        string Fingerprint(string folder) => string.Join("\n", Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Order()
            .Select(f => $"{f}|{Convert.ToHexString(File.ReadAllBytes(f))}|{File.GetLastWriteTimeUtc(f).Ticks}|{File.GetCreationTimeUtc(f).Ticks}"));
        const string oldSettings = """
            {"saveFolder": "D:\\frames", "saveFormat": "HdrPng", "volume": 0.3, "muted": true, "sideMenuWidth": 333,
             "window": {"left": 10, "top": 20, "width": 900, "height": 600}, "windowMaximised": true,
             "keys": {"Rotate": {"vk": 84, "modifiers": "None"}}}
            """;

        Test("app: name, version and folders", () =>
        {
            Equal(("Scrubby", "1.0.0", "ceki404", "https://github.com/ceki404"), (AppInfo.Name, AppInfo.Version, AppInfo.Author, AppInfo.GitHubUrl));
            string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string pictures = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), videos = Environment.GetFolderPath(Environment.SpecialFolder.MyVideos);
            Equal((Path.Combine(roaming, "Scrubby"), Path.Combine(roaming, "FramePlayer")), (AppFolders.Data, AppFolders.OldData));
            Equal(new DefaultFolders(Path.Combine(pictures, "Scrubby"), Path.Combine(pictures, "Scrubby", "HDR"), Path.Combine(videos, "Scrubby")), AppFolders.Defaults);
        });
        With("first start after 0.9.0: likes and window position come over, keys and the rest do not", (dir, old, now) =>
        {
            string video = NewFile(dir, "a.mov");
            using (var shelf = new LikedShelf(old)) shelf.Like(video, TimeSpan.FromSeconds(3));
            File.WriteAllText(Path.Combine(old, "settings.json"), oldSettings);
            NewFile(old, "something else.txt");
            string before = Fingerprint(old);

            Equal(true, DataMigration.FromOldVersion(old, now));
            Equal(before, Fingerprint(old), "the old folder is exactly as it was");
            Same(["liked.json", "settings.json"], Directory.GetFiles(now).Select(Path.GetFileName).Order());
            Equal(File.ReadAllText(Path.Combine(old, "liked.json")), File.ReadAllText(Path.Combine(now, "liked.json")));
            Same(["window", "windowMaximised"], JsonNode.Parse(File.ReadAllText(Path.Combine(now, "settings.json")))!.AsObject().Select(p => p.Key));

            using (var shelf = new LikedShelf(now))
                Equal((1, video, TimeSpan.FromSeconds(3)), (shelf.Items.Count, shelf.Items[0].Path, shelf.Items[0].Duration!.Value));
            using var settings = new SettingsStore(now, new DefaultFolders(@"C:\p", @"C:\p\HDR", @"C:\v"));
            var s = settings.Current;
            Equal((new WindowBounds(10, 20, 900, 600), true), (s.Window, s.WindowMaximised));
            Equal((1d, false, 300d, @"C:\p", SaveMode.Standard), (s.Volume, s.Muted, s.SideMenuWidth, s.PicturesFolder, s.SaveMode));
            Equal(new KeyCombo('R'), s.Keys[PlayerAction.Rotate], "the new default key");
            Equal(before, Fingerprint(old), "still untouched after the new stores were used");
        });
        With("only once: an existing new folder is left alone", (dir, old, now) =>
        {
            using (var shelf = new LikedShelf(old)) shelf.Like(NewFile(dir, "a.mov"));
            Equal(true, DataMigration.FromOldVersion(old, now));
            File.Delete(Path.Combine(now, "liked.json"));
            Equal(false, DataMigration.FromOldVersion(old, now));
            Equal(0, Directory.GetFiles(now).Length);
        });
        With("no old folder: nothing happens, the new one is not made", (dir, old, now) =>
        {
            Equal(false, DataMigration.FromOldVersion(old, now));
            True(!Directory.Exists(now) && !Directory.Exists(old), "nothing created");
        });
        With("an unreadable old settings file costs only the window position, and is not touched", (dir, old, now) =>
        {
            using (var shelf = new LikedShelf(old)) shelf.Like(NewFile(dir, "a.mov"));
            foreach (string text in new[] { "{ \"window\": {\"left\"", "[1, 2]", "" })
            {
                File.WriteAllText(Path.Combine(old, "settings.json"), text);
                string before = Fingerprint(old);
                if (Directory.Exists(now)) Directory.Delete(now, true);
                Equal(true, DataMigration.FromOldVersion(old, now));
                Same(["liked.json"], Directory.GetFiles(now).Select(Path.GetFileName));
                Equal(before, Fingerprint(old), "no .bad copy, nothing changed");
            }
        });
        With("old settings without a window, or an empty old folder", (dir, old, now) =>
        {
            Directory.CreateDirectory(old);
            File.WriteAllText(Path.Combine(old, "settings.json"), "\uFEFF{\"volume\": 0.2}");
            Equal(true, DataMigration.FromOldVersion(old, now));
            Equal(0, Directory.GetFiles(now).Length);

            File.Delete(Path.Combine(old, "settings.json"));
            Directory.Delete(now);
            Equal(true, DataMigration.FromOldVersion(old, now));
            True(Directory.Exists(now) && Directory.GetFiles(now).Length == 0, "the empty new folder marks the move as done");
        });
    }
}
