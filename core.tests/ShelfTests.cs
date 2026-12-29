using System.Text.Json.Nodes;
using static FramePlayer.Core.Tests.T;

namespace FramePlayer.Core.Tests;

/// <summary>Real files on this drive (NTFS needed).</summary>
internal static class ShelfTests
{
    public static void Run()
    {
        int number = 0;
        void With(string name, Action<LikedShelf, string, string> body) => Test("shelf: " + name, () =>
        {
            string dir = NewFolder($"shelf{++number}"), data = Path.Combine(dir, "data");
            using var shelf = new LikedShelf(data);
            body(shelf, dir, data);
        });
        void Check(LikedShelf s) => s.RecheckAsync().GetAwaiter().GetResult();
        void Is(LikedShelf s, string path, bool available)
        {
            Check(s);
            Equal((1, path, available), (s.Items.Count, s.Items[0].Path, s.Items[0].IsAvailable));
        }

        With("this drive gives 128-bit file IDs", (s, dir, _) =>
        {
            s.Like(NewFile(dir, "a.mov"));
            Equal(false, s.Items[0].Identity!.Value.Is64Bit);
        });
        With("like, unlike, toggle, newest first", (s, dir, _) =>
        {
            string a = NewFile(dir, "a.mov"), b = NewFile(dir, "b.mov");
            int events = 0;
            s.Changed += (_, _) => events++;
            Equal(true, s.Toggle(a, TimeSpan.FromSeconds(42)));
            Equal(true, s.Like(b));
            Equal(false, s.Like(b.ToUpperInvariant()), "second like");
            Same(["b.mov", "a.mov"], s.Items.Select(i => i.Name));
            Equal((TimeSpan.FromSeconds(42), Path.GetFileName(dir)), (s.Items[1].Duration, s.Items[1].FolderName));
            Equal((true, false), (s.IsLiked(a), s.IsLiked(NewFile(dir, "c.mov"))));
            Equal(false, s.Toggle(a));
            Equal(false, s.IsLiked(a));
            Equal(false, s.Like(Path.Combine(dir, "nothing.mov")), "no such file");
            s.SetDuration(b, TimeSpan.FromSeconds(7));
            Equal(TimeSpan.FromSeconds(7), s.Items[0].Duration);
            Equal(4, events, "events");
        });
        With("video files are neither locked nor touched", (s, dir, _) =>
        {
            string a = NewFile(dir, "a.mov");
            var old = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            File.SetCreationTimeUtc(a, old); File.SetLastWriteTimeUtc(a, old); File.SetLastAccessTimeUtc(a, old);
            using (new FileStream(a, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                True(s.Like(a), "works while another program holds the file");
                Is(s, a, true);
            }
            File.SetLastAccessTimeUtc(a, old);
            Check(s);
            s.IsLiked(a);
            var info = new FileInfo(a);
            Equal((old, old, old), (info.CreationTimeUtc, info.LastWriteTimeUtc, info.LastAccessTimeUtc));
            using var exclusive = new FileStream(a, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        });
        With("follows a renamed file", (s, dir, _) =>
        {
            string a = NewFile(dir, "a.mov"), b = Path.Combine(dir, "çekim 日本.mov");
            s.Like(a);
            File.Move(a, b);
            Equal(true, s.IsLiked(b), "known under the new name before any check");
            Is(s, b, true);
            File.Move(b, Path.Combine(dir, "ÇEKIM 日本.MOV"));
            Is(s, Path.Combine(dir, "ÇEKIM 日本.MOV"), true);
        });
        With("follows a file moved to another folder, and a renamed folder", (s, dir, _) =>
        {
            string a = NewFile(dir, "a.mov"), sub = Path.Combine(dir, "sub");
            Directory.CreateDirectory(sub);
            s.Like(a);
            File.Move(a, Path.Combine(sub, "a.mov"));
            Is(s, Path.Combine(sub, "a.mov"), true);
            Directory.Move(sub, sub + "2");
            Is(s, Path.Combine(sub + "2", "a.mov"), true);
        });
        With("follows the original when another file took its name", (s, dir, _) =>
        {
            string a = NewFile(dir, "a.mov"), b = Path.Combine(dir, "b.mov");
            s.Like(a);
            File.Move(a, b);
            NewFile(dir, "a.mov", "other");
            Is(s, b, true);
            Equal(false, s.IsLiked(a));
        });
        With("deleted is missing; a different file there stays missing; the restored one is available", (s, dir, _) =>
        {
            string a = NewFile(dir, "a.mov", "original"), copy = Path.Combine(dir, "backup.bin");
            File.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddDays(-3));
            File.Copy(a, copy);
            s.Like(a);
            File.Delete(a);
            Is(s, a, false);
            NewFile(dir, "a.mov", "a different video");
            Is(s, a, false);
            Equal(false, s.IsLiked(a), "the different file is not liked");
            NewFile(dir, "a.mov", "0riginal"); // same size, another time
            Is(s, a, false);
            File.Copy(copy, a, true);
            Equal(true, s.IsLiked(a));
            Is(s, a, true);
            File.Move(a, Path.Combine(dir, "new.mov")); // its new ID was learned
            Is(s, Path.Combine(dir, "new.mov"), true);
        });
        With("a file in a Recycle Bin is missing, and returns", (s, dir, _) =>
        {
            string a = NewFile(dir, "a.mov"), bin = Path.Combine(dir, "$Recycle.Bin");
            Directory.CreateDirectory(bin);
            s.Like(a);
            File.Move(a, Path.Combine(bin, "$RABC.mov"));
            Is(s, a, false);
            File.Move(Path.Combine(bin, "$RABC.mov"), a);
            Is(s, a, true);
        });
        With("edited in place stays available", (s, dir, _) =>
        {
            string a = NewFile(dir, "a.mov");
            s.Like(a);
            File.AppendAllText(a, "more");
            Is(s, a, true);
            Equal(5L, s.Items[0].Size);
        });
        With("remove and undo, one level", (s, dir, _) =>
        {
            foreach (string n in new[] { "a", "b", "c" }) s.Like(NewFile(dir, n + ".mov"));
            s.Remove(s.Items[1].Id);
            Same(["c.mov", "a.mov"], s.Items.Select(i => i.Name));
            Equal((true, true), (s.CanUndoRemove, s.UndoRemove()));
            Same(["c.mov", "b.mov", "a.mov"], s.Items.Select(i => i.Name));
            Equal((false, false), (s.CanUndoRemove, s.UndoRemove()));
            Equal(false, s.Remove("nonsense"));
            s.Unlike(Path.Combine(dir, "b.mov"));
            s.Like(Path.Combine(dir, "b.mov"));
            s.UndoRemove();
            Same(["c.mov", "b.mov", "a.mov"], s.Items.Select(i => i.Name)); // old place, not listed twice
        });
        With("locate repairs in place", (s, dir, _) =>
        {
            string a = NewFile(dir, "a.mov"), other = NewFile(dir, "found.mov", "longer");
            s.Like(a, TimeSpan.FromSeconds(9));
            s.Like(NewFile(dir, "b.mov"));
            File.Delete(a);
            Check(s);
            string id = s.Items[1].Id;
            Equal(LocateResult.Failed, s.Locate(id, a));
            Equal(LocateResult.Failed, s.Locate("nonsense", other));
            Equal(LocateResult.Repaired, s.Locate(id, other));
            Equal((id, other, true), (s.Items[1].Id, s.Items[1].Path, s.Items[1].IsAvailable));
            Equal(null, s.Items[1].Duration, "other file, other duration");
        });
        With("locate a file that is already on the shelf merges", (s, dir, _) =>
        {
            string a = NewFile(dir, "a.mov"), b = NewFile(dir, "b.mov"), c = NewFile(dir, "c.mov");
            s.Like(a, TimeSpan.FromSeconds(5));
            s.Like(b);
            s.Like(c);
            File.Delete(b);
            Check(s);
            Equal(LocateResult.Merged, s.Locate(s.Items[1].Id, a));
            Same(["c.mov", "a.mov"], s.Items.Select(i => i.Name));
            Equal((true, TimeSpan.FromSeconds(5)), (s.Items[1].IsAvailable, s.Items[1].Duration));
        });
        With("survives a restart, and finds a file moved meanwhile", (s, dir, data) =>
        {
            string a = NewFile(dir, "a.mov"), b = NewFile(dir, "b.mov");
            s.Like(a, TimeSpan.FromSeconds(1.5));
            s.Like(b);
            s.Dispose();
            using (var again = new LikedShelf(data)) Same(s.Items, again.Items);
            File.Move(a, Path.Combine(dir, "moved.mov"));
            using var third = new LikedShelf(data);
            Check(third);
            Same(["b.mov", "moved.mov"], third.Items.Select(i => i.Name));
        });
        With("saved by itself within a moment", (s, dir, data) =>
        {
            s.Like(NewFile(dir, "a.mov"));
            WaitFor(() => File.Exists(Path.Combine(data, "liked.json")), "file");
        });
        With("corrupt or partly damaged file", (s, dir, data) =>
        {
            string file = Path.Combine(data, "liked.json");
            s.Like(NewFile(dir, "a.mov"));
            s.Like(NewFile(dir, "b.mov"));
            s.Dispose();
            string good = File.ReadAllText(file);

            var partly = JsonNode.Parse(good)!;
            partly["liked"]![0] = 5;
            partly["liked"]![1]!["size"] = "big";
            File.WriteAllText(file, partly.ToJsonString());
            using (var shelf = new LikedShelf(data)) Same(["a.mov"], shelf.Items.Select(i => i.Name));
            True(File.Exists(file + ".bad"), "kept aside when partly damaged");

            File.WriteAllText(file, good[..(good.Length / 2)]);
            using (var shelf = new LikedShelf(data))
            {
                Equal(0, shelf.Items.Count);
                shelf.Like(Path.Combine(dir, "a.mov"));
            }
            Equal(good[..(good.Length / 2)], File.ReadAllText(file + ".bad"));
            using (var shelf = new LikedShelf(data)) Equal(1, shelf.Items.Count);
        });
        With("without an ID the path decides; an absent drive is missing", (s, dir, data) =>
        {
            char free = "QXYZWVU".First(c => !DriveInfo.GetDrives().Any(d => d.Name[0] == c));
            string a = NewFile(dir, "a.mov");
            s.Dispose();
            Directory.CreateDirectory(data);
            File.WriteAllText(Path.Combine(data, "liked.json"), new JsonObject
            {
                ["liked"] = new JsonArray(
                    new JsonObject { ["id"] = "1", ["path"] = a },
                    new JsonObject { ["id"] = "2", ["path"] = $@"{free}:\clips\x.mov", ["volume"] = "00000000deadbeef", ["fileId"] = "12", ["available"] = true }),
            }.ToJsonString());
            using var shelf = new LikedShelf(data);
            Check(shelf);
            Same([true, false], shelf.Items.Select(i => i.IsAvailable));
            File.Delete(a);
            Check(shelf);
            Same([false, false], shelf.Items.Select(i => i.IsAvailable));
        });
        With("checks from many threads while liking lose nothing", (s, dir, _) =>
        {
            var files = Enumerable.Range(0, 60).Select(i => NewFile(dir, $"{i}.mov")).ToList();
            Parallel.ForEach(files, f =>
            {
                s.Like(f);
                s.RecheckAsync();
                File.Move(f, f + "2.mov");
                s.RecheckAsync();
            });
            Check(s);
            Equal((60, 60), (s.Items.Count(i => i.IsAvailable), s.Items.Select(i => i.Path).Distinct().Count()));
            True(s.Items.All(i => i.Path.EndsWith("2.mov")), "all followed");
        });
        With("checking 300 entries is quick and does not hold up the caller", (s, dir, _) =>
        {
            for (int i = 0; i < 300; i++) s.Like(NewFile(dir, $"{i}.mov"));
            for (int i = 0; i < 100; i++) File.Delete(Path.Combine(dir, $"{i}.mov"));
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var task = s.RecheckAsync();
            long call = clock.ElapsedMilliseconds;
            task.GetAwaiter().GetResult();
            Console.WriteLine($"      (call {call} ms, whole check {clock.ElapsedMilliseconds} ms)");
            True(call < 50, "returns at once");
            Equal(200, s.Items.Count(i => i.IsAvailable));
        });
    }
}
