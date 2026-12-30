using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FramePlayer.Core;

namespace FramePlayer.Ui.Gallery;

/// <summary>Folder lines and notes in Liked and Playlists, and another workspace's lists (version 1.1.0).</summary>
internal static partial class Checks
{
    private static async Task NoteChecks()
    {
        await Part("Side menu: text shortened at the start", () => Do(StartEllipsis));
        await Part("Side menu: notes", Notes);
        await Part("Side menu: another workspace's lists", OtherLists);
    }

    private static void StartEllipsis()
    {
        const string folder = @"D:\Recordings\2026\Practice\Evening";
        var text = new EllipsisText { Text = folder, AtStart = true, Style = Theme.Style("note") };
        var window = Drive.Host(new Grid { Children = { text } }, 140, 40);
        Drive.Pump();
        Check("the end stays, the start is cut", text.IsShortened && text.Shown.StartsWith('…') && folder.EndsWith(text.Shown[1..]) && text.Shown.Length > 5, text.Shown);
        window.Width = 600;
        Drive.Pump();
        Same("with room the whole text", text.Shown, folder);
        window.Close();
    }

    private static async Task Notes()
    {
        using var rig = new SideRig("notes");
        using var notes = new NoteStore(Path.Combine(rig.Folder, "..", "notes-data"));
        var menu = rig.Menu;
        string a = Dummy.Make(rig.Folder, "a.mov"), b = Dummy.Make(rig.Folder, "b.mov");
        string serve = rig.Playlists.Create("Serve")!.Id;
        foreach (string path in new[] { a, b }) rig.Playlists.Add(serve, path);
        rig.Shelf.Like(b);
        rig.Shelf.Like(a);
        menu.OpenPlaylists = [serve];
        menu.SetLists(rig.Shelf, rig.Playlists, notes);
        menu.Tab = SideMenuTab.Playlists;
        rig.Window.Activate();
        Drive.PostKey(rig.Window, 0x10); // any key: the keyboard was the last thing used
        await Task.Delay(100);
        RowModel Tree(string name) => menu.TreeRows.First(r => r.Name == name);
        RowModel Liked(string name) => menu.LikedRows.First(r => r.Name == name);
        VideoRow Shown(string name) => menu.PlaylistsList.DressedRowOf(Tree(name))!;

        Check("without a note: the full path of the folder, in both lists", new[] { Tree("a.mov"), Liked("a.mov") }.All(r => r.SecondLine == rig.Folder && !r.HasNote), Tree("a.mov").SecondLine);
        Same("a video has two lines", Shown("a.mov").ActualHeight, Metrics.VideoRow);
        SameList("menu without a note", Items(menu.TreeMenu(Tree("a.mov"))!), "Open", "Add note…", "Show in File Explorer", "Remove from playlist");
        SameList("the same in Liked", Items(menu.LikedMenu(Liked("a.mov"))), "Open", "Unlike", "Add note…", "Show in File Explorer");

        // Typing one.
        menu.BeginNote(menu.PlaylistsList, Tree("a.mov"));
        rig.Window.UpdateLayout();
        var field = menu.NoteField!;
        Check("a field below the two lines, with the keyboard", field.Box.IsKeyboardFocused && field.Box.MaxLength == 80 && Shown("a.mov").ActualHeight == Metrics.VideoRow + 28 + 8, Shown("a.mov").ActualHeight);
        Check("the field lies inside its row", field.TranslatePoint(new Point(0, field.ActualHeight), Shown("a.mov")).Y <= Shown("a.mov").ActualHeight);
        field.Text = "never kept";
        Drive.Key(field.Box, Key.Escape);
        Check("Esc gives up", menu.NoteField is null && !Tree("a.mov").HasNote && Shown("a.mov").ActualHeight == Metrics.VideoRow);
        menu.BeginNote(menu.PlaylistsList, Tree("a.mov"));
        menu.NoteField!.Text = "Second set, slow motion";
        Drive.Key(menu.NoteField.Box, Key.Enter);
        Check("Enter keeps it: it stands in place of the folder, in both lists", new[] { Tree("a.mov"), Liked("a.mov") }.All(r => r.SecondLine == "Second set, slow motion" && r.HasNote));
        Same("the note is spoken with the name", Tree("a.mov").SpokenName, "a.mov, Second set, slow motion");
        SameList("menu with a note", Items(menu.TreeMenu(Tree("a.mov"))!), "Open", "Edit note…", "Remove note", "Show in File Explorer", "Remove from playlist");

        // The folder under the pointer, or with the ring.
        var row = Shown("a.mov");
        menu.PlaylistsList.FocusRow(Tree("b.mov"));
        rig.Window.UpdateLayout();
        Check("at rest: no third line", !row.IsGrown && row.ActualHeight == Metrics.VideoRow, row.ActualHeight);
        menu.PlaylistsList.FocusRow(Tree("a.mov"));
        rig.Window.UpdateLayout();
        Check("with the ring: the row is a line taller and shows the folder", row.IsGrown && row.ActualHeight == Drive.OnPixels(Metrics.VideoRow + 18, row) && row.Part<EllipsisText>("Where") is { IsVisible: true } where && where.Text == rig.Folder, row.ActualHeight);
        Near("the row below makes room", Shown("b.mov").TranslatePoint(new Point(0, 0), row).Y, row.ActualHeight, 0.01);
        Motion.StepKeyHeld = true;
        menu.PlaylistsList.FocusRow(Tree("b.mov"));
        Check("a step key is held: nothing moves", row.IsGrown && row.Height == Metrics.VideoRow + 18);
        Motion.StepKeyHeld = false;
        Drive.Pump();
        Check("afterwards it does", !row.IsGrown && row.Height == Metrics.VideoRow, row.Height);
        menu.PlaylistsList.FocusRow(Tree("a.mov"));
        Motion.Override = true;
        menu.PlaylistsList.FocusRow(Tree("b.mov"));
        Check("it moves through Motion", Motion.RunningCount > 0 && row.IsGrown);
        Check("and gets there", await Drive.Until(() => !row.IsGrown && row.Height == Metrics.VideoRow));
        Motion.Override = false;
        Same("without a note the row does not grow", Shown("b.mov").ActualHeight, Metrics.VideoRow);

        Choose(menu.TreeMenu(Tree("a.mov"))!, "Remove note");
        Check("removed at once: the folder is back", !Tree("a.mov").HasNote && Tree("a.mov").SecondLine == rig.Folder && rig.Notices[^1].Text == "Note removed");
        rig.Notices[^1].ButtonAction!();
        Same("Undo", Tree("a.mov").SecondLine, "Second set, slow motion");
        File.Delete(a);
        await Task.WhenAll(rig.Shelf.RecheckAsync(), rig.Playlists.RecheckAsync(), notes.RecheckAsync());
        Check("a missing video says so, note or not", await Drive.Until(() => Tree("a.mov") is { SecondLine: "Missing", HasNote: false }));
        menu.Detach();
    }

    private static async Task OtherLists()
    {
        using var rig = new SideRig("other-lists");
        var menu = rig.Menu;
        string a = Dummy.Make(rig.Folder, "a.mov"), b = Dummy.Make(rig.Folder, "b.mov");
        rig.Shelf.Like(a);
        rig.Playlists.Create("Serve");
        string data = Path.Combine(rig.Folder, "..", "other");
        using var shelf = new LikedShelf(data);
        using var lists = new PlaylistStore(data);
        using var notes = new NoteStore(data);
        shelf.Like(b);
        Choose(menu.LikedMenu(menu.LikedRows[0]), "Unlike");
        var undo = rig.Notices[^1].ButtonAction!;

        menu.SetLists(shelf, lists, notes);
        SameList("its liked videos", rig.LikedNames, "b.mov");
        Check("its playlists: none yet", rig.Tree.Length == 0 && menu.ShowsPlaylistsHint);
        undo();
        rig.Playlists.Create("Best");
        await Task.Delay(50);
        Check("the old lists no longer show here", rig.LikedNames is ["b.mov"] && rig.Tree.Length == 0);
        Check("Undo went to the list it came from", rig.Shelf.IsLiked(a) && !shelf.IsLiked(a));
        lists.Create("Work");
        SameList("the new ones do", rig.Tree, "- Work 0");
        menu.SetLists(rig.Shelf, rig.Playlists, null);
        SameList("and back", rig.Tree, "- Serve 0", "- Best 0");
        SameList("without notes no items for them", Items(menu.LikedMenu(menu.LikedRows[0])), "Open", "Unlike", "Show in File Explorer");
    }
}
