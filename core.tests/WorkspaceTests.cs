using System.Text.Json.Nodes;
using static FramePlayer.Core.Tests.T;

namespace FramePlayer.Core.Tests;

internal static class WorkspaceTests
{
    public static void Run()
    {
        var defaults = new DefaultFolders(@"C:\p", @"C:\p\HDR", @"C:\v");
        int number = 0;
        void With(string name, Action<WorkspaceStore, SettingsStore, string, string> body) => Test("workspaces: " + name, () =>
        {
            string dir = NewFolder($"workspaces{++number}"), data = Path.Combine(dir, "data");
            using var settings = new SettingsStore(data, defaults);
            using var store = new WorkspaceStore(data, settings);
            body(store, settings, dir, data);
        });
        string Show(WorkspaceStore s) => string.Join(" | ", s.Items.Select(w => $"{w.Name}/{w.Icon}/{w.Colour}"));

        With("off by default: only the default one, on the lists and folders of 1.0.0, and nothing is written", (s, settings, _, data) =>
        {
            Equal(false, settings.Current.WorkspacesOn);
            Equal("Default//", Show(s));
            Equal((true, Workspace.DefaultId, data), (s.Active.IsDefault, s.Active.Id, s.ListsFolder(s.Active.Id)));
            Equal(new SaveFolders(@"C:\p", @"C:\p\HDR", @"C:\v"), s.ActiveFolders);
            Equal((false, 1), (s.Delete(Workspace.DefaultId), s.Items.Count));
            True(s.Flush() && !Directory.Exists(data), "nothing written for just looking");
        });
        With("create, change, find; bad values are corrected", (s, _, _, data) =>
        {
            int events = 0;
            s.Changed += (_, _) => events++;
            var work = s.Create("  Work ")!;
            Equal((null, null), (s.Create(" "), s.Find("nonsense")));
            Equal((true, false), (s.Update(work.Id, w => w with { Icon = WorkspaceIcon.Work, Colour = Accent.Teal }), s.Update(work.Id, w => w with { Colour = Accent.Teal })));
            Equal(true, s.Update(Workspace.DefaultId, w => w with { Name = "Personal", Icon = WorkspaceIcon.Home, PicturesFolder = @"D:\x" }));
            Equal(null, s.Items[0].PicturesFolder, "the default workspace's folders are the settings");
            Equal("Personal/Home/ | Work/Work/Teal", Show(s));
            Equal((false, false), (s.Update("nonsense", w => w with { Name = "x" }), s.Update(work.Id, w => w with { Name = "  ", Id = "other" })));
            Equal(true, s.Update(work.Id, w => w with { Icon = (WorkspaceIcon)99, Colour = (Accent)99, Name = new string('x', 99) }));
            Equal((WorkspaceStore.MaxNameLength, null, null), (s.Find(work.Id)!.Name.Length, s.Find(work.Id)!.Icon, s.Find(work.Id)!.Colour));
            Equal(4, events);
            Equal(Path.Combine(data, "workspaces", work.Id), s.ListsFolder(work.Id));
            Equal(data, s.ListsFolder("nonsense"));
        });
        With("a folder that is not set is the default workspace's; workspaces off: always the default workspace's", (s, settings, _, _) =>
        {
            var work = s.Create("Work")!;
            s.Update(work.Id, w => w with { ClipsFolder = @"E:\work clips", HdrFolder = "" });
            settings.Update(x => x with { PicturesFolder = @"D:\mine" });
            Equal(new SaveFolders(@"D:\mine", @"C:\p\HDR", @"E:\work clips"), s.FoldersOf(work.Id));
            Equal(true, s.Choose(work.Id));
            Equal((true, @"C:\v"), (s.Active.IsDefault, s.ActiveFolders.Clips), "still off");
            settings.Update(x => x with { WorkspacesOn = true });
            Equal((work.Id, @"E:\work clips"), (s.Active.Id, s.ActiveFolders.Clips));
            settings.Update(x => x with { WorkspacesOn = false });
            Equal((true, @"C:\v"), (s.Active.IsDefault, s.ActiveFolders.Clips));
        });
        With("the event for another active workspace", (s, settings, _, _) =>
        {
            var seen = new List<string>();
            s.ActiveChanged += (_, _) => seen.Add(s.Active.Name);
            var work = s.Create("Work")!;
            s.Choose(work.Id);
            settings.Update(x => x with { Muted = true });
            Equal(0, seen.Count);
            settings.Update(x => x with { WorkspacesOn = true });
            s.Choose(work.Id);
            Equal(false, s.Choose("nonsense"));
            s.Update(work.Id, w => w with { Colour = Accent.Rose });
            s.Choose(Workspace.DefaultId);
            s.Choose(work.Id);
            settings.Update(x => x with { WorkspacesOn = false });
            Same(["Work", "Default", "Work", "Default"], seen);
        });
        With("everything survives a restart, also which one was used last", (s, settings, _, data) =>
        {
            var work = s.Create("Çekim 日本")!;
            s.Update(work.Id, w => w with { Icon = WorkspaceIcon.Camera, Colour = Accent.Honey, PicturesFolder = @"D:\a", HdrFolder = @"D:\b", ClipsFolder = @"D:\c" });
            s.Update(Workspace.DefaultId, w => w with { Name = "Home", Colour = Accent.Mint });
            settings.Update(x => x with { WorkspacesOn = true });
            s.Choose(work.Id);
            s.Dispose();
            settings.Dispose();
            using var settings2 = new SettingsStore(data, defaults);
            using var again = new WorkspaceStore(data, settings2);
            Same(s.Items, again.Items);
            Equal(work.Id, again.Active.Id);
        });
        With("each has its own likes, playlists and notes; the default one keeps the files of 1.0.0", (s, _, dir, data) =>
        {
            string a = NewFile(dir, "a.mov"), b = NewFile(dir, "b.mov");
            using (var old = new LikedShelf(data)) old.Like(a); // as 1.0.0 wrote it
            string work = s.ListsFolder(s.Create("Work")!.Id);
            using (var shelf = new LikedShelf(work)) { Equal(0, shelf.Items.Count); shelf.Like(b); }
            using (var lists = new PlaylistStore(work)) lists.CreateAndAdd("Cuts", b);
            using (var notes = new NoteStore(work)) notes.Set(a, "for work");
            using var mine = new LikedShelf(s.ListsFolder(Workspace.DefaultId));
            using var myLists = new PlaylistStore(s.ListsFolder(Workspace.DefaultId));
            using var myNotes = new NoteStore(s.ListsFolder(Workspace.DefaultId));
            Same(["a.mov"], mine.Items.Select(i => i.Name));
            Equal((0, null), (myLists.Items.Count, myNotes.NoteOf(a)));
        });
        With("deleting the active one: the default takes over, then its own files go and nothing else", (s, settings, dir, data) =>
        {
            string video = NewFile(dir, "a.mov");
            var work = s.Create("Work")!; var other = s.Create("Other")!;
            string folder = s.ListsFolder(work.Id), stranger = Path.Combine(folder, "mine.txt");
            using (var mine = new LikedShelf(data)) mine.Like(video);
            using (var shelf = new LikedShelf(s.ListsFolder(other.Id))) shelf.Like(video);
            settings.Update(x => x with { WorkspacesOn = true });
            s.Choose(work.Id);
            var open = new LikedShelf(folder);
            var lists = new PlaylistStore(folder);
            var notes = new NoteStore(folder);
            lists.Create("Cuts"); notes.Set(video, "note");
            lists.Flush(); notes.Flush();
            NewFile(folder, "liked.json.bad"); File.WriteAllText(stranger, "keep");
            // As the app does it: unsaved changes are written while closing, just before the files go.
            s.ActiveChanged += (_, _) => { open.Like(video); open.Dispose(); lists.Dispose(); notes.Dispose(); };
            Equal(true, s.Delete(work.Id));
            Equal((true, Workspace.DefaultId, "Default// | Other//"), (s.Active.IsDefault, settings.Current.LastWorkspace, Show(s)));
            Same([stranger], Directory.GetFileSystemEntries(folder));
            True(File.Exists(video) && File.Exists(Path.Combine(data, "liked.json")) && File.Exists(Path.Combine(s.ListsFolder(other.Id), "liked.json")), "the rest is there");
            string second = s.ListsFolder(other.Id);
            Equal((true, false), (s.Delete(other.Id), s.Delete(other.Id)));
            True(!Directory.Exists(second), "an empty folder goes too");
        });
        With("corrupt or partly damaged file", (s, settings, dir, data) =>
        {
            string file = Path.Combine(data, "workspaces.json");
            var work = s.Create("Work")!;
            s.Dispose();
            string good = File.ReadAllText(file);

            var partly = JsonNode.Parse(good)!;
            var list = partly["workspaces"]!.AsArray();
            list[1]!["icon"] = "Rocket"; list[1]!["colour"] = 5; list[1]!["clipsFolder"] = 7;
            list.Add(5);
            list.Add(new JsonObject { ["id"] = @"..\..", ["name"] = "Out" });
            list.Add(new JsonObject { ["id"] = Guid.NewGuid().ToString("N") });
            list.Add(list[1]!.DeepClone());
            File.WriteAllText(file, partly.ToJsonString());
            using (var again = new WorkspaceStore(data, settings))
            {
                Equal("Default// | Work//", Show(again));
                Equal((work.Id, null), (again.Items[1].Id, again.Items[1].ClipsFolder));
            }
            True(File.Exists(file + ".bad"), "kept aside when partly damaged");

            File.WriteAllText(file, good[..(good.Length / 2)]);
            settings.Update(x => x with { WorkspacesOn = true, LastWorkspace = work.Id });
            using (var again = new WorkspaceStore(data, settings)) Equal((1, true), (again.Items.Count, again.Active.IsDefault));
            Equal(good[..(good.Length / 2)], File.ReadAllText(file + ".bad"));
        });
    }
}
