using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using FramePlayer.Core;

namespace FramePlayer.Ui.Gallery;

/// <summary>Side menu.</summary>
internal static partial class Checks
{
    private static string[] Items(ContextMenu menu) => [.. menu.Items.Cast<object>().Select(i => i is MenuItem m ? (string)m.Header : "-")];
    private static void Choose(ContextMenu menu, string item) =>
        menu.Items.OfType<MenuItem>().First(i => (string)i.Header == item).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

    private sealed class SideRig : IDisposable
    {
        public readonly string Folder;
        public readonly DurationQueue Durations = new((p, _) => Dummy.DurationOf(p));
        public readonly FolderVideoList List;
        public readonly LikedShelf Shelf;
        public readonly PlaylistStore Playlists;
        public readonly TagStore Tags;
        public readonly SideMenu Menu = new();
        public readonly Window Window;
        public readonly List<string> Opened = [], Shown = [];
        public readonly List<PlaySource> Sources = [], Chosen = [];
        public readonly List<Notice> Notices = [];

        /// <param name="tags">How many tags are set up.</param>
        public SideRig(string name, int tags = 0, double height = 600)
        {
            string root = Dummy.FreshFolder(_temp, name), data = Path.Combine(root, "data");
            Folder = Directory.CreateDirectory(Path.Combine(root, "Videos")).FullName;
            List = new FolderVideoList(Durations);
            Shelf = new LikedShelf(data);
            Playlists = new PlaylistStore(data);
            Tags = new TagStore(data);
            Menu.Tags = TagSet.Default.WithCount(tags);
            Menu.Attach(List, Durations, Shelf, Playlists, Tags);
            Menu.OpenRequested += (_, request) => { Opened.Add(Path.GetFileName(request.Path)); Sources.Add(request.Source); };
            Menu.PlaySourceChosen += (_, source) => Chosen.Add(source);
            Menu.NoticeRequested += (_, notice) => Notices.Add(notice);
            Menu.ShowInExplorer = path => Shown.Add(Path.GetFileName(path));
            Window = Drive.Host(Menu, Metrics.SideMenuWidth, height);
            Window.Activate();
        }

        public string[] Names => [.. Menu.FolderRows.Select(r => r.Name)];
        public string[] LikedNames => [.. Menu.LikedRows.Select(r => r.Name)];
        /// <summary>The tree as text: "+ name 2" an open playlist, "- name 0" a closed one, "  name" a row under one.</summary>
        public string[] Tree => [.. Menu.TreeRows.Select(r => r.Kind == RowKind.Playlist ? $"{(r.IsExpanded ? '+' : '-')} {r.Name} {r.Count}" : "  " + r.Name)];
        public string Video(string name) => Path.Combine(Folder, name);

        public void Dispose()
        {
            Menu.Detach();
            Window.Close();
            List.Dispose();
            Durations.Dispose();
            Shelf.Dispose();
            Playlists.Dispose();
            Tags.Dispose();
        }
    }

    private static async Task FolderList()
    {
        using var rig = new SideRig("folder");
        var menu = rig.Menu;
        Check("hint while no video is open", menu.ShowsFolderHint && menu.FolderCountText == "");
        foreach (string name in new[] { "IMG_10.MOV", "IMG_9.MOV", "IMG_1.MOV", "notes.txt", "clip.mp4" }) Dummy.Make(rig.Folder, name);
        rig.List.SetOpenVideo(Path.Combine(rig.Folder, "IMG_9.MOV"));
        Check("list appears", await Drive.Until(() => menu.FolderRows.Count == 4));
        SameList("natural order, videos only", rig.Names, "clip.mp4", "IMG_1.MOV", "IMG_9.MOV", "IMG_10.MOV");
        SameList("open file marked", menu.FolderRows.Where(r => r.IsOpen).Select(r => r.Name), "IMG_9.MOV");
        Check("count and hint", menu.FolderCountText == "4" && !menu.ShowsFolderHint);
        Same("header tooltip = folder", menu.HeaderTip, rig.Folder);
        Check("durations arrive", await Drive.Until(() => menu.FolderRows.All(r => r.Duration != "")));
        Same("duration text", menu.FolderRows[0].Duration, VideoFiles.FormatDuration(Dummy.DurationOf("clip.mp4")));

        var kept = menu.FolderRows[0];
        Dummy.Make(rig.Folder, "IMG_2.MOV");
        Check("follows a new file", await Drive.Until(() => menu.FolderRows.Count == 5));
        SameList("in its place", rig.Names, "clip.mp4", "IMG_1.MOV", "IMG_2.MOV", "IMG_9.MOV", "IMG_10.MOV");
        Check("other rows are kept", ReferenceEquals(kept, menu.FolderRows[0]));
        File.Move(Path.Combine(rig.Folder, "IMG_1.MOV"), Path.Combine(rig.Folder, "IMG_11.MOV"));
        Check("follows a rename", await Drive.Until(() => menu.FolderRows[^1].Name == "IMG_11.MOV"));
        File.Delete(Path.Combine(rig.Folder, "clip.mp4"));
        Check("follows a deletion", await Drive.Until(() => menu.FolderRows.Count == 4));
        File.Move(Path.Combine(rig.Folder, "IMG_9.MOV"), Path.Combine(rig.Folder, "IMG_9b.MOV"));
        Check("the open file is renamed: still marked", await Drive.Until(() => menu.FolderRows.Any(r => r is { IsOpen: true, Name: "IMG_9b.MOV" })));

        var list = menu.FolderList;
        rig.Window.UpdateLayout();
        Same("row height", list.RowOf(menu.FolderRows[0])!.ActualHeight, Metrics.RowHDense);
        list.Activate(menu.FolderRows[0]);
        list.Activate(menu.FolderRows.First(r => r.IsOpen));
        SameList("a click opens, but not the open file", rig.Opened, "IMG_2.MOV");
        var clickedRow = list.RowOf(menu.FolderRows[2])!;
        foreach (var e in new[] { UIElement.MouseLeftButtonDownEvent, UIElement.MouseLeftButtonUpEvent })
            clickedRow.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = e });
        Check("a mouse click opens, without taking the focus", rig.Opened.Count == 2 && rig.Opened[1] == menu.FolderRows[2].Name && !clickedRow.IsKeyboardFocused, string.Join(",", rig.Opened));
        if (rig.Opened.Count > 1) rig.Opened.RemoveAt(1);
        list.FocusRow(menu.FolderRows[0]);
        Drive.Key(list.RowOf(menu.FolderRows[0])!, Key.Down);
        Check("arrows move the focus only", list.SelectedItem == menu.FolderRows[1] && rig.Opened.Count == 1 && list.RowOf(menu.FolderRows[1])!.IsKeyboardFocused);
        Drive.Key(list.RowOf(menu.FolderRows[1])!, Key.End);
        Same("End", list.SelectedItem, menu.FolderRows[^1]);
        Drive.Key(list.RowOf(menu.FolderRows[^1])!, Key.Enter);
        Same("Enter opens", rig.Opened[^1], "IMG_11.MOV");
        Drive.Key(list.RowOf(menu.FolderRows[^1])!, Key.Delete);
        Check("Delete does nothing here", File.Exists(Path.Combine(rig.Folder, "IMG_11.MOV")) && menu.FolderRows.Count == 4 && rig.Notices.Count == 0);

        var row = menu.FolderRows[0];
        SameList("context menu, no tags set up: no dividers", Items(menu.FolderMenu(row)), "Open", "Like", "Show in File Explorer");
        Choose(menu.FolderMenu(row), "Show in File Explorer");
        SameList("File Explorer through the delegate", rig.Shown, "IMG_2.MOV");
        Choose(menu.FolderMenu(row), "Like");
        SameList("Like from the menu", rig.LikedNames, "IMG_2.MOV");
        SameList("then it says Unlike", Items(menu.FolderMenu(row)), "Open", "Unlike", "Show in File Explorer");
        Choose(menu.FolderMenu(row), "Unlike");
        Same("Unlike from the menu", menu.LikedRows.Count, 0);

        // Shortening in the middle.
        string longName = Dummy.Make(rig.Folder, "A very long file name of the kind that editing programs make final.mp4");
        await Drive.Until(() => menu.FolderRows.Count == 5);
        rig.Window.UpdateLayout();
        var text = Drive.Find<EllipsisText>(list.RowOf(menu.FolderRows[0])!).First();
        Check("middle ellipsis keeps the last 8", text.IsShortened && text.Shown.Contains('…') && text.Shown.EndsWith("inal.mp4") && text.Shown.StartsWith("A very"), text.Shown);
        Check("fits", text.ActualWidth <= 300 - 16 - 32 - 16, text.ActualWidth);
        Same("full name as the row's tooltip", Tip.GetText(list.RowOf(menu.FolderRows[0])!), Path.GetFileName(longName));
        Check("no tooltip on short names", Tip.GetText(list.RowOf(menu.FolderRows[1])!) is null);

        // Many files: only the visible rows exist, the open one is scrolled into view, the position is kept.
        string many = Directory.CreateDirectory(Path.Combine(_temp, "folder", "Many")).FullName;
        for (int i = 0; i < 2000; i++) Dummy.Make(many, $"IMG_{i}.MOV");
        rig.List.SetOpenVideo(Path.Combine(many, "IMG_1500.MOV"));
        Check("2,000 files", await Drive.Until(() => menu.FolderRows.Count == 2000, 15000));
        await Drive.Until(() => list.RowOf(menu.FolderRows[1500]) != null, 2000);
        Check("the open file is in view", list.RowOf(menu.FolderRows[1500]) != null);
        int rows = Drive.Find<VideoRow>(list).Count();
        Check("virtualised", rows is > 5 and < 60, rows);
        var scroller = Drive.Find<ThinScrollViewer>(list).First();
        Drive.Pump();
        double offset = scroller.VerticalOffset;
        Check("scrolled down", offset > 40000, offset);
        Dummy.Make(many, "IMG_5000.MOV");
        await Drive.Until(() => menu.FolderRows.Count == 2001);
        rig.Window.UpdateLayout();
        Same("scroll position is kept", scroller.VerticalOffset, offset);

        rig.List.SetOpenVideo(null);
        Check("closed: hint again", await Drive.Until(() => menu.ShowsFolderHint));
    }

    private static async Task Liked()
    {
        using var rig = new SideRig("liked");
        var menu = rig.Menu;
        var shelf = rig.Shelf;
        Check("hint while empty", menu.ShowsLikedHint);
        string a = Dummy.Make(rig.Folder, "a.mov"), b = Dummy.Make(rig.Folder, "b.mov"), c = Dummy.Make(rig.Folder, "c.mov");
        shelf.Like(a, TimeSpan.FromSeconds(42));
        shelf.Like(b);
        shelf.Like(c);
        SameList("newest first", rig.LikedNames, "c.mov", "b.mov", "a.mov");
        var rowA = menu.LikedRows[2];
        Check("second line and duration", rowA is { Duration: "0:42", IsMissing: false } && rowA.SecondLine == rig.Folder);
        rig.Window.UpdateLayout();
        Same("row height", menu.LikedList.RowOf(rowA)!.ActualHeight, Metrics.VideoRow);
        rig.List.SetOpenVideo(b);
        Check("the open file is marked here too", await Drive.Until(() => menu.LikedRows[1].IsOpen) && !rowA.IsOpen);
        Check("durations reach the shelf", await Drive.Until(() => menu.LikedRows.All(r => r.Duration != "")));
        SameList("context menu", Items(menu.LikedMenu(rowA)), "Open", "Unlike", "Show in File Explorer");

        shelf.Unlike(c);
        SameList("unlike by button: gone, no notice", rig.LikedNames, "b.mov", "a.mov");
        Same("no notice", rig.Notices.Count, 0);
        Choose(menu.LikedMenu(rowA), "Unlike");
        Check("unlike by menu: notice", rig.Notices is [{ Text: "Removed from Liked", ButtonText: "Undo" }] && menu.LikedRows.Count == 1);
        rig.Notices[0].ButtonAction!();
        SameList("Undo puts it back in place", rig.LikedNames, "b.mov", "a.mov");
        rig.Window.UpdateLayout();
        menu.LikedList.FocusRow(menu.LikedRows[1]);
        Drive.Key(menu.LikedList.RowOf(menu.LikedRows[1])!, Key.Delete);
        Check("Delete = unlike with notice", menu.LikedRows.Count == 1 && rig.Notices.Count == 2);
        rig.Notices[1].ButtonAction!();

        File.Delete(a);
        await shelf.RecheckAsync();
        Check("deleted file: missing", await Drive.Until(() => menu.LikedRows[1].IsMissing));
        var missing = menu.LikedRows[1];
        Check("missing row texts", missing is { SecondLine: "Missing", Name: "a.mov" } && missing.RowTip == a);
        SameList("missing: context menu", Items(menu.LikedMenu(missing)), "Locate…", "Remove");
        rig.Window.UpdateLayout();
        var container = menu.LikedList.RowOf(missing)!;
        SameList("missing: buttons", Drive.Find<KitButton>(container).Where(x => x.IsVisible).Select(x => (string)x.Content), "Locate…", "Remove");
        foreach (var button in Drive.Find<KitButton>(container)) Same($"{button.Content}: height", button.ActualHeight, Metrics.SmallButtonHeight);
        Check("missing rows: no buttons elsewhere", Drive.Find<KitButton>(menu.LikedList.RowOf(menu.LikedRows[0])!).All(x => !x.IsVisible));
        rig.Opened.Clear();
        menu.LikedList.Activate(missing);
        Same("clicking a missing row does nothing", rig.Opened.Count, 0);

        string moved = Dummy.Make(rig.Folder, "a found again.mov"), start = "";
        menu.ChooseVideo = folder => { start = folder ?? ""; return moved; };
        Drive.Click(Drive.Find<KitButton>(container).First(x => (string)x.Content == "Locate…"));
        Check("Locate repairs in place", menu.LikedRows[1] is { Name: "a found again.mov", IsMissing: false } && rig.Opened.Count == 0);
        Same("Locate starts in the last folder", start, rig.Folder);
        File.Delete(moved);
        await shelf.RecheckAsync();
        await Drive.Until(() => menu.LikedRows[1].IsMissing);
        menu.ChooseVideo = _ => null;
        Choose(menu.LikedMenu(menu.LikedRows[1]), "Locate…");
        Check("Locate cancelled: nothing changes", menu.LikedRows[1].IsMissing);
        menu.ChooseVideo = _ => b;
        Choose(menu.LikedMenu(menu.LikedRows[1]), "Locate…");
        SameList("Locate to a file on the shelf: one entry", rig.LikedNames, "b.mov");

        File.Delete(c);
        shelf.Like(Dummy.Make(rig.Folder, "d.mov"));
        File.Delete(Path.Combine(rig.Folder, "d.mov"));
        await shelf.RecheckAsync();
        await Drive.Until(() => menu.LikedRows[0].IsMissing);
        rig.Window.UpdateLayout();
        rig.Notices.Clear();
        Drive.Click(Drive.Find<KitButton>(menu.LikedList.RowOf(menu.LikedRows[0])!).First(x => (string)x.Content == "Remove"));
        Check("Remove: at once, with Undo", rig.LikedNames is ["b.mov"] && rig.Notices.Count == 1);
        rig.Notices[0].ButtonAction!();
        SameList("Undo brings the missing one back", rig.LikedNames, "d.mov", "b.mov");
        Check("still missing", menu.LikedRows[0].IsMissing);

        // Nothing animates (DESIGN.md 3.5), also with motion on; quick changes do not get in each other's way.
        Motion.Override = true;
        string e = Dummy.Make(rig.Folder, "e.mov"), f = Dummy.Make(rig.Folder, "f.mov");
        shelf.Like(e);
        shelf.Like(f);
        shelf.Unlike(e);
        shelf.Unlike(f);
        shelf.Like(e);
        Check("quick changes end right, nothing moves", await Drive.Until(() => Motion.RunningCount == 0 && menu.LikedRows.Count == 3, 3000), menu.LikedRows.Count);
        SameList("after quick changes", rig.LikedNames, "e.mov", "d.mov", "b.mov");
        rig.Window.UpdateLayout();
        Check("all rows full height", menu.LikedRows.All(r => menu.LikedList.RowOf(r) is { ActualHeight: Metrics.VideoRow, Opacity: 1 }));
        Motion.Override = false;
        foreach (string id in shelf.Items.Select(i => i.Id).ToList()) shelf.Remove(id);
        Check("empty again: hint", menu.ShowsLikedHint);
    }

    private static async Task SideLayout()
    {
        using var rig = new SideRig("side");
        var menu = rig.Menu;
        for (int i = 0; i < 60; i++) Dummy.Make(rig.Folder, $"IMG_{i}.MOV");
        rig.List.SetOpenVideo(Path.Combine(rig.Folder, "IMG_30.MOV"));
        await Drive.Until(() => menu.FolderRows.Count == 60);
        int moved = 0, stored = 0;
        menu.MenuWidthChanged += (_, _) => moved++;
        menu.LayoutChosen += (_, _) => stored++;
        Same("default width", menu.MenuWidth, 300.0);
        menu.DragWidth(500);
        Same("at most 480", menu.MenuWidth, 480.0);
        menu.DragWidth(-500);
        Same("at least 240", menu.MenuWidth, 240.0);
        menu.MaxMenuWidth = 300;
        menu.DragWidth(500);
        Same("stops where the pane needs its room", menu.MenuWidth, 300.0);
        Same("width events", moved, 3);
        menu.WidthGrip.RaiseEvent(DoubleClick());
        Check("double-click: 300, stored", menu.MenuWidth == 300 && stored == 1, menu.MenuWidth);
        rig.Window.UpdateLayout();
        double all = 600 - 2 * 8 - 16; // without the insets and the gap between the halves
        Check("half and half", Math.Abs(menu.UpperHeight - all / 2) < 1, menu.UpperHeight);
        menu.DragSplit(1000);
        rig.Window.UpdateLayout();
        Check("lower half keeps 120", Math.Abs(menu.UpperHeight - (all - 120)) < 1, menu.UpperHeight);
        menu.DragSplit(-1000);
        rig.Window.UpdateLayout();
        Check("upper half keeps 120", Math.Abs(menu.UpperHeight - 120) < 1, menu.UpperHeight);
        double ratio = menu.SplitRatio;
        rig.Window.Height = 900;
        rig.Window.UpdateLayout();
        Check("the ratio survives resizing", menu.SplitRatio == ratio && Math.Abs(menu.UpperHeight - (900 - 32) * ratio) < 1, menu.UpperHeight);
        menu.Splitter.RaiseEvent(DoubleClick());
        Same("double-click: half", menu.SplitRatio, 0.5);

        // Tab goes to the open file, and one Tab leaves the list again.
        rig.Shelf.Like(Path.Combine(rig.Folder, "IMG_1.MOV"));
        rig.Window.UpdateLayout();
        rig.Window.MoveFocus(new TraversalRequest(FocusNavigationDirection.First));
        Drive.Pump();
        Check("Tab enters at the open file", (Keyboard.FocusedElement as VideoRow)?.Model?.Name == "IMG_30.MOV", Keyboard.FocusedElement);
        var third = menu.FolderRows[28];
        menu.FolderList.FocusRow(third);
        Drive.PostKey(rig.Window, 0x5D);
        Drive.PostKey(rig.Window, 0x5D, up: true);
        await Task.Delay(150);
        Drive.Pump();
        var open = PresentationSource.CurrentSources.OfType<PresentationSource>()
            .Select(x => x.RootVisual is { } root ? Drive.Find<ContextMenu>(root).FirstOrDefault() : null).FirstOrDefault(m => m != null);
        Check("the Menu key opens the row's menu", open is { IsOpen: true, PlacementTarget: VideoRow { Model: var target } } && target == third);
        if (open != null) open.IsOpen = false;
        await Task.Delay(100);
        Drive.Pump();
        Check("afterwards the focus is on that row again", (Keyboard.FocusedElement as VideoRow)?.Model == third, Keyboard.FocusedElement);
        (Keyboard.FocusedElement as UIElement)?.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        Drive.Pump();
        Check("the next Tab is on the tab strip", Keyboard.FocusedElement == menu.TabStrip.TabButtons[0], Keyboard.FocusedElement);
        (Keyboard.FocusedElement as UIElement)?.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        Drive.Pump();
        Check("the one after is in the shelf", (Keyboard.FocusedElement as VideoRow)?.Model?.Name == "IMG_1.MOV", (Keyboard.FocusedElement as VideoRow)?.Model?.Name);
    }

    private static MouseButtonEventArgs DoubleClick() => new(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = Control.MouseDoubleClickEvent };
}
