using System.Text.Json.Nodes;
using static FramePlayer.Core.Tests.T;
using C = FramePlayer.Core.TagColour;

namespace FramePlayer.Core.Tests;

/// <summary>Tag definitions (pure) and the marks on videos (real files on this drive, NTFS needed).</summary>
internal static class TagTests
{
    public static void Run()
    {
        string Show(TagSet tags) => string.Join(" ", tags.Active.Select(t => $"{t.Index}:{t.Name}/{t.Colour}"));

        Test("tags: four by default, named Tag 1 to Tag 4, in the order of the colour list", () =>
        {
            Same(["Sandstone", "Mint", "Sky", "Lavender", "Rose", "Terracotta", "Honey", "Olive"], Enum.GetNames<C>());
            Equal("0:Tag 1/Sandstone 1:Tag 2/Mint 2:Tag 3/Sky 3:Tag 4/Lavender", Show(TagSet.Default));
            Equal((4, 8, 4), (TagSet.Default.Count, TagSet.MaxCount, TagSet.DefaultCount));
            Equal((new TagDefinition(3, "Tag 4", C.Lavender), null, null), (TagSet.Default[3], TagSet.Default[4], TagSet.Default[-1]));
        });
        Test("tags: the number goes from 0 to 8; hidden tags come back as they were", () =>
        {
            var tags = TagSet.Default.WithName(3, "Slow motion").WithColour(3, C.Olive);
            Equal((0, 8, 0, 8), (tags.WithCount(0).Count, tags.WithCount(8).Count, tags.WithCount(-3).Count, tags.WithCount(99).Count));
            Equal("", Show(tags.WithCount(0)));
            var fewer = tags.WithCount(2);
            Equal("0:Tag 1/Sandstone 1:Tag 2/Mint", Show(fewer));
            Equal(null, fewer[3]);
            Equal(tags, fewer.WithCount(4));
            Equal("0:Tag 1/Sandstone 1:Tag 2/Mint 2:Tag 3/Sky 3:Slow motion/Olive", Show(fewer.WithCount(4)));
            True(ReferenceEquals(tags, tags.WithCount(4)), "same number, same set");
        });
        Test("tags: names are trimmed; an empty one gives the default name", () =>
        {
            var tags = TagSet.Default.WithName(0, "  Best  ").WithName(1, "çĞ 日本");
            Equal(("Best", "çĞ 日本"), (tags[0]!.Name, tags[1]!.Name));
            Equal("Tag 1", tags.WithName(0, "   ")[0]!.Name);
            Equal("Tag 2", tags.WithName(1, null)[1]!.Name);
            Equal(30, tags.WithName(0, new string('x', 100))[0]!.Name.Length);
            True(ReferenceEquals(tags, tags.WithName(0, "Best")) && ReferenceEquals(tags, tags.WithName(5, "hidden")) && ReferenceEquals(tags, tags.WithName(-1, "x")), "no change");
        });
        Test("tags: a colour belongs to one tag only", () =>
        {
            var tags = TagSet.Default;
            Same([C.Mint, C.Rose, C.Terracotta, C.Honey, C.Olive], tags.FreeColours(1));
            Same([C.Sandstone, C.Rose, C.Terracotta, C.Honey, C.Olive], tags.FreeColours(0));
            True(ReferenceEquals(tags, tags.WithColour(1, C.Sky)), "Sky is taken by Tag 3: nothing changes");
            True(ReferenceEquals(tags, tags.WithColour(1, C.Mint)) && ReferenceEquals(tags, tags.WithColour(6, C.Rose)), "own colour, hidden tag: nothing changes");

            tags = tags.WithColour(1, C.Rose);
            Equal("0:Tag 1/Sandstone 1:Tag 2/Rose 2:Tag 3/Sky 3:Tag 4/Lavender", Show(tags));
            Same([C.Mint, C.Rose, C.Terracotta, C.Honey, C.Olive], tags.FreeColours(1));
            Same([C.Mint, C.Sky, C.Terracotta, C.Honey, C.Olive], tags.FreeColours(2));
            // The hidden tag that had Rose got Mint, so raising the number never shows a colour twice.
            Equal("4:Tag 5/Mint 5:Tag 6/Terracotta 6:Tag 7/Honey 7:Tag 8/Olive", string.Join(" ", tags.WithCount(8).Active.Skip(4).Select(t => $"{t.Index}:{t.Name}/{t.Colour}")));
            Same([C.Rose], tags.WithCount(8).FreeColours(1));

            var all = tags.WithCount(8);
            foreach (C colour in Enum.GetValues<C>())
                for (int i = 0; i < 8; i++) all = all.WithColour(i, colour);
            Equal(8, all.Active.Select(t => t.Colour).Distinct().Count());
            Same(Enum.GetValues<C>(), TagSet.Default.WithCount(0).FreeColours(0));
        });
        Test("tags: sets with the same content are equal", () =>
        {
            var a = TagSet.Default.WithName(1, "x").WithCount(6);
            var b = TagSet.Default.WithCount(6).WithName(1, "x");
            Equal((true, true, false, false), (a.Equals(b), a.GetHashCode() == b.GetHashCode(), a.Equals(b.WithCount(5)), a.Equals(b.WithColour(0, C.Olive))));
        });

        int number = 0;
        void With(string name, Action<TagStore, string, string> body) => Test("tag marks: " + name, () =>
        {
            string dir = NewFolder($"tags{++number}"), data = Path.Combine(dir, "data");
            using var store = new TagStore(data) { Count = 4 };
            body(store, dir, data);
        });
        void Check(TagStore s) => s.RecheckAsync().GetAwaiter().GetResult();
        string Marks(TagStore s) => string.Join(" | ", s.ByPath().OrderBy(p => p.Key).Select(p => $"{Path.GetFileName(p.Key)}: {string.Join(",", p.Value)}"));

        With("a video can have several tags", (s, dir, _) =>
        {
            string a = NewFile(dir, "a.mov"), b = NewFile(dir, "b.mov");
            int events = 0;
            s.Changed += (_, _) => events++;
            Equal((true, true, true, false), (s.Set(a, 2, true), s.Set(a, 0, true), s.Set(b, 3, true), s.Set(a, 2, true)));
            Same([0, 2], s.TagsOf(a));
            Same([0, 2], s.TagsOf(a.ToUpperInvariant()));
            Equal((true, false, true), (s.Has(a, 2), s.Has(a, 1), s.Has(b, 3)));
            Same([], s.TagsOf(NewFile(dir, "c.mov")));
            Equal("a.mov: 0,2 | b.mov: 3", Marks(s));
            True(s.ByPath().ContainsKey(a.ToUpperInvariant()), "capital letters do not matter");
            Equal((false, true, false), (s.Toggle(a, 2), s.Toggle(a, 1), s.Toggle(b, 3)));
            Equal("a.mov: 0,1", Marks(s));
            Equal(6, events);
        });
        With("nothing changes for a tag that is not in use, a file that is not there, or a mark that is not set", (s, dir, _) =>
        {
            string a = NewFile(dir, "a.mov");
            Equal((false, false, false, false, false), (s.Set(a, 4, true), s.Set(a, -1, true), s.Set(a, 8, true), s.Set(a, 1, false), s.Set(Path.Combine(dir, "nothing.mov"), 1, true)));
            Equal(false, s.Toggle(a, 7));
            Equal("", Marks(s));
        });
        With("lowering the number hides marks; raising it brings them back", (s, dir, data) =>
        {
            string a = NewFile(dir, "a.mov"), b = NewFile(dir, "b.mov");
            s.Count = 8;
            s.Set(a, 1, true); s.Set(a, 6, true); s.Set(b, 7, true);
            Equal("a.mov: 1,6 | b.mov: 7", Marks(s));
            s.Count = 4;
            Equal("a.mov: 1", Marks(s));
            Same([1], s.TagsOf(a));
            Same([], s.TagsOf(b));
            Equal((false, false), (s.Has(a, 6), s.Set(a, 6, false)));
            s.Set(a, 1, false); // its last visible mark; the hidden one stays
            Equal("", Marks(s));
            s.Dispose();
            using var again = new TagStore(data);
            Equal(8, again.Count);
            Equal("a.mov: 6 | b.mov: 7", Marks(again));
            again.Count = 0;
            Equal("", Marks(again));
            again.Count = 99;
            Equal(8, again.Count);
        });
        With("marks follow a renamed or moved file; a missing file shows no flags and gets them back", (s, dir, _) =>
        {
            string a = NewFile(dir, "a.mov", "original"), moved = Path.Combine(dir, "sub", "çekim.mov");
            File.SetLastWriteTimeUtc(a, DateTime.UtcNow.AddDays(-3));
            File.Copy(a, Path.Combine(dir, "backup.bin"));
            Directory.CreateDirectory(Path.Combine(dir, "sub"));
            s.Set(a, 0, true); s.Set(a, 3, true);
            File.Move(a, moved);
            Same([0, 3], s.TagsOf(moved)); // known under the new name before any check
            Equal("a.mov: 0,3", Marks(s), "the list of paths is as old as the last check");
            Check(s);
            Equal("çekim.mov: 0,3", Marks(s));
            Same([], s.TagsOf(NewFile(dir, "a.mov", "another video")));
            File.Delete(moved);
            Check(s);
            Equal("", Marks(s));
            File.Copy(Path.Combine(dir, "backup.bin"), moved);
            Check(s);
            Equal("çekim.mov: 0,3", Marks(s));
            Same([0, 3], s.TagsOf(moved));
        });
        With("video files are neither locked nor touched", (s, dir, _) =>
        {
            string a = NewFile(dir, "a.mov");
            var old = new DateTime(2020, 1, 2, 3, 4, 5, DateTimeKind.Utc);
            File.SetCreationTimeUtc(a, old); File.SetLastWriteTimeUtc(a, old); File.SetLastAccessTimeUtc(a, old);
            using (new FileStream(a, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                True(s.Set(a, 1, true), "works while another program holds the file");
                Check(s);
                Same([1], s.TagsOf(a));
            }
            File.SetLastAccessTimeUtc(a, old);
            Check(s);
            s.TagsOf(a);
            var info = new FileInfo(a);
            Equal((old, old, old), (info.CreationTimeUtc, info.LastWriteTimeUtc, info.LastAccessTimeUtc));
        });
        With("a video whose marks are all taken away is forgotten; the file is written by itself", (s, dir, data) =>
        {
            string a = NewFile(dir, "a.mov"), file = Path.Combine(data, "tags.json");
            s.Set(a, 1, true);
            WaitFor(() => File.Exists(file), "file");
            s.Set(a, 1, false);
            True(s.Flush(), "written");
            Equal(0, JsonNode.Parse(File.ReadAllText(file))!["tagged"]!.AsArray().Count);
        });
        With("survives a restart; two entries that end at one file become one", (s, dir, data) =>
        {
            string a = NewFile(dir, "a.mov"), b = NewFile(dir, "b.mov"), file = Path.Combine(data, "tags.json");
            s.Set(a, 0, true); s.Set(a, 2, true); s.Set(b, 1, true);
            s.Dispose();
            using (var again = new TagStore(data) { Count = 4 }) Equal("a.mov: 0,2 | b.mov: 1", Marks(again));

            // A second entry for the same file, as can happen when a restored copy is tagged before the next check.
            var json = JsonNode.Parse(File.ReadAllText(file))!;
            var twin = json["tagged"]![0]!.DeepClone();
            twin["id"] = "twin";
            twin["tags"] = new JsonArray(3);
            json["tagged"]!.AsArray().Add(twin);
            File.WriteAllText(file, json.ToJsonString());
            using var merged = new TagStore(data) { Count = 4 };
            Check(merged);
            Equal("a.mov: 0,2,3 | b.mov: 1", Marks(merged));
            True(!File.Exists(file + ".bad"), "nothing wrong with the file");
        });
        With("corrupt or partly damaged file", (s, dir, data) =>
        {
            string file = Path.Combine(data, "tags.json");
            s.Set(NewFile(dir, "a.mov"), 0, true);
            s.Set(NewFile(dir, "b.mov"), 1, true);
            s.Set(NewFile(dir, "c.mov"), 2, true);
            s.Dispose();
            string good = File.ReadAllText(file);

            var partly = JsonNode.Parse(good)!;
            partly["tagged"]![0] = 5;
            partly["tagged"]![1]!["tags"] = new JsonArray(9, "x");
            File.WriteAllText(file, partly.ToJsonString());
            using (var store = new TagStore(data)) Equal("c.mov: 2", Marks(store));
            True(File.Exists(file + ".bad"), "kept aside when partly damaged");

            File.WriteAllText(file, "{ \"tagged\": [");
            using (var store = new TagStore(data)) Equal("", Marks(store));
            Equal("{ \"tagged\": [", File.ReadAllText(file + ".bad"));
        });
        With("filling the flags of a long list touches no file and is quick", (s, dir, _) =>
        {
            for (int i = 0; i < 300; i++) s.Set(NewFile(dir, $"{i}.mov"), i % 4, true);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var byPath = s.ByPath();
            int found = Enumerable.Range(0, 300).Count(i => byPath.TryGetValue(Path.Combine(dir, $"{i}.mov"), out var tags) && tags[0] == i % 4);
            Console.WriteLine($"      (300 rows in {clock.Elapsed.TotalMilliseconds:0.0} ms)");
            Equal(300, found);
            True(clock.ElapsedMilliseconds < 50, "quick");
        });
    }
}
