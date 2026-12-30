using System.Text.Json.Nodes;
using static FramePlayer.Core.Tests.T;

namespace FramePlayer.Core.Tests;

/// <summary>Real files on this drive (NTFS needed).</summary>
internal static class NoteTests
{
    public static void Run()
    {
        int number = 0;
        void With(string name, Action<NoteStore, string, string> body) => Test("notes: " + name, () =>
        {
            string dir = NewFolder($"notes{++number}"), data = Path.Combine(dir, "data");
            using var store = new NoteStore(data);
            body(store, dir, data);
        });
        void Check(NoteStore s) => s.RecheckAsync().GetAwaiter().GetResult();
        string Show(NoteStore s) => string.Join(" | ", s.ByPath().OrderBy(p => p.Key).Select(p => $"{Path.GetFileName(p.Key)}: {p.Value}"));

        With("add, change, remove, look up", (s, dir, _) =>
        {
            string a = NewFile(dir, "a.mov"), b = NewFile(dir, "b.mov");
            int events = 0;
            s.Changed += (_, _) => events++;
            Equal((true, true, true, false), (s.Set(a, "first"), s.Set(a.ToUpperInvariant(), " second "), s.Set(b, "other"), s.Set(b, "other ")));
            Equal(("second", null), (s.NoteOf(a.ToUpperInvariant()), s.NoteOf(NewFile(dir, "c.mov"))));
            Equal("a.mov: second | b.mov: other", Show(s));
            True(s.ByPath().ContainsKey(a.ToUpperInvariant()), "capital letters do not matter");
            Equal((true, false, true, false), (s.Remove(a), s.Remove(a), s.Set(b, "  "), s.Set(Path.Combine(dir, "nothing.mov"), "x")));
            Equal(("", 5), (Show(s), events));
        });
        With("one line of at most 80 characters", (s, dir, _) =>
        {
            string a = NewFile(dir, "a.mov");
            s.Set(a, "  çekim \r\n\t日本\n");
            Equal("çekim 日本", s.NoteOf(a));
            s.Set(a, new string('x', 200));
            Equal(80, s.NoteOf(a)!.Length);
            s.Set(a, new string('x', 79) + "😀");
            Equal(new string('x', 79), s.NoteOf(a), "an emoji is not cut in half");
        });
        With("follows a renamed or moved file; a missing file keeps its note", (s, dir, _) =>
        {
            string a = NewFile(dir, "a.mov"), b = Path.Combine(dir, "sub", "b.mov"), away = Path.Combine(dir, "$Recycle.Bin", "x.mov");
            Directory.CreateDirectory(Path.GetDirectoryName(b)!);
            Directory.CreateDirectory(Path.GetDirectoryName(away)!);
            s.Set(a, "note");
            File.Move(a, b);
            Equal("note", s.NoteOf(b), "known under the new name before any check");
            Check(s);
            Equal(b, s.ByPath().Keys.Single());
            File.Move(b, away);
            Check(s);
            Equal((0, "note"), (s.ByPath().Count, s.NoteOf(b)));
            True(s.Set(b, "changed while missing"), "can be changed");
            NewFile(Path.GetDirectoryName(b)!, "b.mov", "a different video");
            Equal(null, s.NoteOf(b), "a different file there has no note");
            File.Move(away, b, true);
            Check(s);
            Equal("b.mov: changed while missing", Show(s));
        });
        With("survives a restart; corrupt or partly damaged file", (s, dir, data) =>
        {
            string file = Path.Combine(data, "notes.json"), a = NewFile(dir, "a.mov"), b = NewFile(dir, "b.mov");
            s.Set(a, "one"); s.Set(b, "two");
            s.Dispose();
            using (var again = new NoteStore(data)) Equal("a.mov: one | b.mov: two", Show(again));
            True(!File.Exists(file + ".bad"), "nothing wrong with the file");

            var partly = JsonNode.Parse(File.ReadAllText(file))!;
            partly["notes"]![0]!["note"] = 5;
            File.WriteAllText(file, partly.ToJsonString());
            using (var again = new NoteStore(data)) Equal("b.mov: two", Show(again));
            True(File.Exists(file + ".bad"), "kept aside when partly damaged");

            File.WriteAllText(file, "{ \"notes\": [");
            using (var again = new NoteStore(data)) Equal("", Show(again));
            Equal("{ \"notes\": [", File.ReadAllText(file + ".bad"));
        });
        Test("location line: the full folder path", () =>
        {
            string At(string path) => new TrackedVideo { Id = "1", Path = path }.FolderPath;
            Equal((@"D:\Holiday\Day 1", @"E:\", @"\\server\share\clips"), (At(@"D:\Holiday\Day 1\a.mov"), At(@"E:\a.mov"), At(@"\\server\share\clips\a.mov")));
        });
    }
}
