using System.Text.Json.Nodes;
using static FramePlayer.Core.Tests.T;

namespace FramePlayer.Core.Tests;

/// <summary>Real files on this drive (NTFS needed).</summary>
internal static class PlaylistTests
{
    public static void Run()
    {
        int number = 0;
        void With(string name, Action<PlaylistStore, string, string> body) => Test("playlists: " + name, () =>
        {
            string dir = NewFolder($"playlists{++number}"), data = Path.Combine(dir, "data");
            using var store = new PlaylistStore(data);
            body(store, dir, data);
        });
        void Check(PlaylistStore s) => s.RecheckAsync().GetAwaiter().GetResult();
        string Show(PlaylistStore s) => string.Join(" | ", s.Items.Select(p => $"{p.Name}: {string.Join(",", p.Videos.Select(v => v.Name + (v.IsAvailable ? "" : "?")))}"));

        With("create, rename; names are trimmed and never empty", (s, _, _) =>
        {
            int events = 0;
            s.Changed += (_, _) => events++;
            var a = s.Create("  Best  ")!;
            var b = s.Create("Later")!;
            Equal(("Best", 0, "Later"), (a.Name, a.Videos.Count, b.Name));
            Equal((null, null), (s.Create(""), s.Create("   ")));
            Same(["Best", "Later"], s.Items.Select(p => p.Name));
            Equal((true, false, false, false), (s.Rename(a.Id, " Top "), s.Rename(a.Id, "Top"), s.Rename(a.Id, " "), s.Rename("nonsense", "x")));
            Equal(("Top", a.Id), (s.Find(a.Id)!.Name, s.Items[0].Id));
            Equal(null, s.Find("nonsense"));
            True(s.Create("Top") is { } twin && twin.Id != a.Id, "the same name twice is two playlists");
            Equal(80, s.Create(new string('x', 200))!.Name.Length);
            Equal(5, events);
        });
        With("add and remove videos; order is the order added", (s, dir, _) =>
        {
            string a = NewFile(dir, "a.mov"), b = NewFile(dir, "b.mov"), c = NewFile(dir, "c.mov");
            var list = s.Create("Best")!;
            Equal((true, true, true), (s.Add(list.Id, c, TimeSpan.FromSeconds(4)), s.Add(list.Id, a), s.Add(list.Id, b)));
            Equal((false, false, false), (s.Add(list.Id, a.ToUpperInvariant()), s.Add(list.Id, Path.Combine(dir, "nothing.mov")), s.Add("nonsense", a)));
            Equal("Best: c.mov,a.mov,b.mov", Show(s));
            Equal((TimeSpan.FromSeconds(4), null), (s.Items[0].Videos[0].Duration, s.Items[0].Videos[1].Duration));
            Equal((true, false, false), (s.Remove(list.Id, a), s.Remove(list.Id, a), s.Remove("nonsense", b)));
            Equal("Best: c.mov,b.mov", Show(s));
            Equal((true, false), (s.RemoveVideo(list.Id, s.Items[0].Videos[0].Id), s.RemoveVideo(list.Id, "nonsense")));
            Equal("Best: b.mov", Show(s));
            s.SetDuration(b, TimeSpan.FromSeconds(9));
            Equal(TimeSpan.FromSeconds(9), s.Items[0].Videos[0].Duration);
        });
        With("the tick list: which playlists a video is in", (s, dir, _) =>
        {
            string a = NewFile(dir, "a.mov"), b = NewFile(dir, "b.mov");
            var one = s.Create("One")!; var two = s.Create("Two")!; var three = s.Create("Three")!;
            s.Add(one.Id, a); s.Add(three.Id, a); s.Add(two.Id, b);
            Same([one.Id, three.Id], s.Containing(a));
            Same([two.Id], s.Containing(b));
            Same([], s.Containing(NewFile(dir, "c.mov")));
            File.Move(a, Path.Combine(dir, "renamed.mov"));
            Same([one.Id, three.Id], s.Containing(Path.Combine(dir, "renamed.mov")));
            s.Remove(one.Id, Path.Combine(dir, "renamed.mov"));
            Same([three.Id], s.Containing(Path.Combine(dir, "renamed.mov")));
        });
        With("new playlist with the open video in it, as one change", (s, dir, _) =>
        {
            int events = 0;
            s.Changed += (_, _) => events++;
            string a = NewFile(dir, "a.mov");
            var made = s.CreateAndAdd(" Holiday ", a, TimeSpan.FromSeconds(2))!;
            Equal(("Holiday", 1, a, TimeSpan.FromSeconds(2), 1), (made.Name, made.Videos.Count, made.Videos[0].Path, made.Videos[0].Duration!.Value, events));
            Same([made.Id], s.Containing(a));
            Equal((null, 1), (s.CreateAndAdd(" ", a), events));
            Equal(0, s.CreateAndAdd("Empty", Path.Combine(dir, "nothing.mov"))!.Videos.Count);
        });
        With("delete and undo restore the playlist exactly: ID, name, videos, place", (s, dir, _) =>
        {
            var one = s.Create("One")!; var two = s.Create("Two")!; var three = s.Create("Three")!;
            s.Add(two.Id, NewFile(dir, "a.mov")); s.Add(two.Id, NewFile(dir, "b.mov"));
            var before = s.Find(two.Id)!;
            Equal((false, false), (s.CanUndoDelete, s.UndoDelete()));
            Equal((true, false), (s.Delete(two.Id), s.Delete(two.Id)));
            Equal(("One:  | Three: ", true, null), (Show(s), s.CanUndoDelete, s.Find(two.Id)));
            Same([], s.Containing(Path.Combine(dir, "a.mov")));
            Equal(true, s.UndoDelete());
            Equal("One:  | Two: a.mov,b.mov | Three: ", Show(s));
            var after = s.Find(two.Id)!;
            Equal((before.Id, before.Name), (after.Id, after.Name));
            Same(before.Videos, after.Videos);
            Equal((false, false), (s.CanUndoDelete, s.UndoDelete()));

            s.Delete(three.Id);
            s.Delete(one.Id);
            Equal(true, s.UndoDelete()); // one level: the playlist deleted last
            Equal("One:  | Two: a.mov,b.mov", Show(s));
        });
        With("a video is followed when renamed or moved, missing when deleted, and comes back", (s, dir, _) =>
        {
            string a = NewFile(dir, "a.mov", "original"), b = NewFile(dir, "b.mov"), sub = Path.Combine(dir, "sub");
            File.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddDays(-3));
            File.Copy(a, Path.Combine(dir, "backup.bin"));
            Directory.CreateDirectory(sub);
            var one = s.Create("One")!; var two = s.Create("Two")!;
            s.Add(one.Id, a); s.Add(one.Id, b); s.Add(two.Id, a);
            File.Move(a, Path.Combine(sub, "çekim.mov"));
            Check(s);
            Equal("One: çekim.mov,b.mov | Two: çekim.mov", Show(s));
            Equal(Path.Combine(sub, "çekim.mov"), s.Items[1].Videos[0].Path);
            File.Delete(Path.Combine(sub, "çekim.mov"));
            Check(s);
            Equal("One: çekim.mov?,b.mov | Two: çekim.mov?", Show(s));
            NewFile(sub, "çekim.mov", "a different video");
            Check(s);
            Equal("One: çekim.mov?,b.mov | Two: çekim.mov?", Show(s));
            File.Copy(Path.Combine(dir, "backup.bin"), Path.Combine(sub, "çekim.mov"), true);
            Check(s);
            Equal("One: çekim.mov,b.mov | Two: çekim.mov", Show(s));
            File.Delete(Path.Combine(sub, "çekim.mov"));
            Check(s);
            Equal(true, s.RemoveVideo(two.Id, s.Items[1].Videos[0].Id), "a missing video can be removed");
            Equal("One: çekim.mov?,b.mov | Two: ", Show(s));
        });
        With("video files are neither locked nor touched", (s, dir, _) =>
        {
            string a = NewFile(dir, "a.mov");
            var old = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            File.SetCreationTimeUtc(a, old); File.SetLastWriteTimeUtc(a, old); File.SetLastAccessTimeUtc(a, old);
            var list = s.Create("One")!;
            using (new FileStream(a, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                True(s.Add(list.Id, a), "works while another program holds the file");
                Check(s);
                Same([list.Id], s.Containing(a));
            }
            File.SetLastAccessTimeUtc(a, old);
            Check(s);
            s.Containing(a);
            var info = new FileInfo(a);
            Equal((old, old, old), (info.CreationTimeUtc, info.LastWriteTimeUtc, info.LastAccessTimeUtc));
        });
        With("survives a restart, and finds a file moved meanwhile", (s, dir, data) =>
        {
            string a = NewFile(dir, "a.mov"), b = NewFile(dir, "b.mov");
            var one = s.Create("One")!;
            s.Add(one.Id, a, TimeSpan.FromSeconds(1.5));
            s.Add(one.Id, b);
            s.CreateAndAdd("Two çĞ 日本", b);
            s.Create("Empty");
            s.Dispose();
            using (var again = new PlaylistStore(data))
            {
                Equal(Show(s), Show(again));
                Same(s.Items.Select(p => p.Id), again.Items.Select(p => p.Id));
                Same(s.Items.SelectMany(p => p.Videos), again.Items.SelectMany(p => p.Videos));
            }
            File.Move(a, Path.Combine(dir, "moved.mov"));
            using var third = new PlaylistStore(data);
            Check(third);
            Equal("One: moved.mov,b.mov | Two çĞ 日本: b.mov | Empty: ", Show(third));
            True(!File.Exists(Path.Combine(data, "playlists.json.tmp")) && !File.Exists(Path.Combine(data, "playlists.json.bad")), "no leftovers");
        });
        With("saved by itself within a moment", (s, _, data) =>
        {
            s.Create("One");
            WaitFor(() => File.Exists(Path.Combine(data, "playlists.json")), "file");
        });
        With("corrupt or partly damaged file", (s, dir, data) =>
        {
            string file = Path.Combine(data, "playlists.json");
            var one = s.Create("One")!;
            s.Add(one.Id, NewFile(dir, "a.mov"));
            s.Add(one.Id, NewFile(dir, "b.mov"));
            s.Create("Two");
            s.Dispose();
            string good = File.ReadAllText(file);

            var partly = JsonNode.Parse(good)!;
            partly["playlists"]![0]!["videos"]![0] = 5;
            partly["playlists"]![1]!["name"] = "";
            File.WriteAllText(file, partly.ToJsonString());
            using (var store = new PlaylistStore(data)) Equal("One: b.mov", Show(store));
            True(File.Exists(file + ".bad"), "kept aside when partly damaged");

            File.WriteAllText(file, good[..(good.Length / 2)]);
            using (var store = new PlaylistStore(data))
            {
                Equal(0, store.Items.Count);
                store.Create("New");
            }
            Equal(good[..(good.Length / 2)], File.ReadAllText(file + ".bad"));
            using (var store = new PlaylistStore(data)) Equal("New: ", Show(store));
        });
        With("many changes and checks at once lose nothing", (s, dir, _) =>
        {
            var list = s.Create("All")!;
            var files = Enumerable.Range(0, 40).Select(i => NewFile(dir, $"{i}.mov")).ToList();
            Parallel.ForEach(files, f =>
            {
                s.Add(list.Id, f);
                s.RecheckAsync();
                File.Move(f, f + "2.mov");
                s.RecheckAsync();
            });
            Check(s);
            var videos = s.Items[0].Videos;
            Equal((40, 40), (videos.Count(v => v.IsAvailable), videos.Select(v => v.Path).Distinct().Count()));
            True(videos.All(v => v.Path.EndsWith("2.mov")), "all followed");
        });
    }
}
