using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using FramePlayer.Core;

namespace FramePlayer.Ui.Gallery;

/// <summary>Version 1.0.0: the top bar, the side menu with its tabs, playlists tree and tag flags. The "…" menu: ChecksSideMore.cs.</summary>
internal static partial class Checks
{
    private static async Task SideChecks()
    {
        await Part("Top bar: buttons, title slot", () => Do(TopBarLayout));
        await Part("Side menu: tabs", SideTabs);
        await Part("Side menu: playlists tree", PlaylistsTree);
        await Part("Side menu: rename, delete, remove", TreeChanges);
        await Part("Side menu: tag flags", TagFlagRules);
        await Part("Side menu: right-click menus", RowMenus);
        await Part("Side menu: narrow and short", SideSizes);
        await Part("Side menu: 50 playlists of 40 videos", ManyPlaylists);
        await Part("Side menu: dark and light", () => Do(SideColours));
        await NoteChecks(); // ChecksNotes.cs
        await MoreChecks();
    }

    private static void Tick(ContextMenu menu, string item)
    {
        var found = menu.Items.OfType<MenuItem>().First(i => (string)i.Header == item);
        found.IsChecked = !found.IsChecked; // what a click does before it tells
        found.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
    }

    private static string Ticks(ContextMenu menu) => string.Concat(menu.Items.OfType<MenuItem>().Where(i => i.IsCheckable).Select(i => i.IsChecked ? "x" : "-"));

    // ---- Top bar (DESIGN.md 3.2) ----

    private static void TopBarLayout()
    {
        foreach (double width in new[] { 640.0, 1000, 1920 })
        {
            var bar = new TopBar { FileName = "4K120HDR.MOV" };
            Drive.Picture(bar, width, Metrics.TopBarHeight);
            Point At(FrameworkElement e) => e.TranslatePoint(new Point(0, 0), bar);
            Same($"{width}: 44 high", bar.ActualHeight, 44.0);
            SameList($"{width}: Side menu, Settings, Open from x = 8, 4 apart", new[] { bar.SideMenuButton, bar.SettingsButton, bar.OpenButton }.Select(b => $"{At(b).X}"), "8", "44", "80");
            Check($"{width}: buttons 32 across, centred", new[] { bar.SideMenuButton, bar.SettingsButton, bar.OpenButton }.All(b => b.ActualWidth == 32 && b.ActualHeight == 32 && At(b).Y == 6));
            Same($"{width}: the title slot starts 12 after Open", At(bar.TitleSlot).X, 124.0);
            Same($"{width}: and ends 12 before the caption buttons", At(bar.TitleSlot).X + bar.TitleSlot.ActualWidth, width - 138 - 12);
            Same($"{width}: the name is at the slot's left", At(bar.TitleElement).X, 124.0);
        }

        var top = new TopBar();
        Drive.Picture(top, 1000, Metrics.TopBarHeight);
        Same("no video: the app's name", top.TitleElement.Shown, "Scrubby");
        Same("no video: window title", top.WindowTitle, "Scrubby");
        top.FileName = "4K120HDR.MOV";
        Same("the file name, no app name beside it", top.TitleElement.Text, "4K120HDR.MOV");
        Same("window title", top.WindowTitle, "4K120HDR.MOV – Scrubby");
        Same("name in body-strong", top.TitleElement.Style, Theme.Style("body-strong"));
        top.OpeningName = "IMG_7000.MOV";
        Same("a slow opening", top.TitleElement.Text, "Opening IMG_7000.MOV…");
        top.OpeningName = null;
        Same("opened: the name again", top.TitleElement.Text, "4K120HDR.MOV");
        top.FileName = "A very long file name of the kind that editing programs like to make 2026-12-24 final.mp4";
        Drive.Picture(top, 640, Metrics.TopBarHeight);
        Check("a long name is shortened in the middle and stays in its slot", top.TitleElement.IsShortened && top.TitleElement.Shown.EndsWith("inal.mp4") && top.TitleElement.ActualWidth <= 640 - 124 - 150, top.TitleElement.Shown);

        SameList("tooltips", new[] { top.SideMenuButton, top.SettingsButton, top.OpenButton }.Select(b => b.Label), "Side menu", "Settings", "Open video");
        SameList("their keys", new[] { top.SideMenuButton, top.SettingsButton, top.OpenButton }.Select(b => $"{b.Action}"), "SideMenu", "Settings", "Open");
        Check("tooltips show below", new[] { top.SideMenuButton, top.SettingsButton, top.OpenButton }.All(Tip.GetBelow));
        top.SideMenuAvailable = false;
        Check("too narrow: the button is disabled", !top.SideMenuButton.IsEnabled && top.SettingsButton.IsEnabled && top.OpenButton.IsEnabled);
        SameList("too narrow: tooltip, no key", TipTexts(top.SideMenuButton), "Widen the window to show the side menu");
        top.SideMenuAvailable = true;
        Check("wide again", top.SideMenuButton.IsEnabled && top.SideMenuButton.Label == "Side menu");
        var clicks = new List<string>();
        top.SideMenuClicked += (_, _) => clicks.Add("side");
        top.SettingsClicked += (_, _) => clicks.Add("settings");
        top.OpenClicked += (_, _) => clicks.Add("open");
        foreach (var button in new[] { top.SideMenuButton, top.SettingsButton, top.OpenButton }) Drive.Click(button);
        SameList("events", clicks, "side", "settings", "open");

        var window = Drive.Host(top, 1000, Metrics.TopBarHeight);
        top.Notices.Show(new Notice("Playlist deleted", ButtonText: "Undo", ButtonAction: () => { }, Detail: "Serve practice"));
        Drive.Pump();
        Check("a notice replaces the name", top.Notices.IsVisible && !top.TitleElement.IsVisible);
        Check("the notice stands in the title slot", top.Notices.TranslatePoint(new Point(0, 0), top).X >= 124 && top.Notices.TranslatePoint(new Point(top.Notices.ActualWidth, 0), top).X <= 1000 - 150);
        Same("buttons stay where they are", top.OpenButton.TranslatePoint(new Point(0, 0), top).X, 80.0);
        top.Notices.Dismiss();
        Motion.FinishAll();
        Drive.Pump();
        Check("afterwards the name is back", top.TitleElement.IsVisible, top.Notices.Visibility);
        window.Close();
    }

    // ---- Tabs (2.18, 3.4) ----

    private static async Task SideTabs()
    {
        using var rig = new SideRig("tabs");
        var menu = rig.Menu;
        var tabs = menu.TabStrip;
        int chosen = 0;
        menu.TabChosen += (_, _) => chosen++;
        SameList("two tabs", tabs.TabButtons.Select(b => (string)b.Content), "Liked", "Playlists");
        Check("Liked first", menu.Tab == SideMenuTab.Liked && menu.LikedList.IsVisible == false && menu.ShowsLikedHint && !menu.PlaylistsList.IsVisible);
        rig.Window.UpdateLayout();
        Same("strip 32 high", tabs.TabButtons[0].ActualHeight, 32.0);
        Same("first tab at the panel's left edge", tabs.TabButtons[0].TranslatePoint(new Point(0, 0), menu).X, 8.0);
        Same("tabs touch", tabs.TabButtons[1].TranslatePoint(new Point(0, 0), tabs).X, tabs.TabButtons[0].ActualWidth);
        Check("tabs at least 88 wide", tabs.TabButtons.All(b => b.ActualWidth >= 88));
        Same("first tab: the panel's top-left corner is square", tabs.Pane.CornerRadius, new CornerRadius(0, 12, 12, 12));
        SameList("empty texts", Drive.Find<TextBlock>(menu).Where(t => t.IsVisible && t.Text.EndsWith('.')).Select(t => t.Text),
            "Open a video to see the others in its folder.", "Videos you like appear here.");

        Drive.Click(tabs.TabButtons[1]);
        Check("a click switches", menu.Tab == SideMenuTab.Playlists && chosen == 1 && menu.ShowsPlaylistsHint);
        SameList("empty text of Playlists", Drive.Find<TextBlock>(tabs.Pane).Where(t => t.IsVisible).Select(t => t.Text), "No playlists yet. Make one with the … button under the video.");
        Same("second tab: the corner is round", tabs.Pane.CornerRadius, new CornerRadius(12));
        var hint = Drive.Find<TextBlock>(tabs.Pane).First(t => t.IsVisible);
        Check("the text wraps inside the panel, padding 12 x 16", hint.TextWrapping == TextWrapping.Wrap && hint.Margin == new Thickness(16, 12, 16, 12) && hint.ActualHeight > 30 && hint.Style == Theme.Style("note"), hint.ActualHeight);
        menu.Tab = SideMenuTab.Liked;
        Check("set by code: no event", menu.Tab == SideMenuTab.Liked && chosen == 1);

        // Remembered: the owner stores it in the settings and gives it back.
        using var settings = NewSettings("side-tabs");
        Same("the settings start with Liked", settings.Current.SideMenuTab, SideMenuTab.Liked);
        menu.TabChosen += (_, _) => settings.Update(s => s with { SideMenuTab = menu.Tab });
        Drive.Click(tabs.TabButtons[1]);
        Same("stored", settings.Current.SideMenuTab, SideMenuTab.Playlists);
        var next = new SideMenu { Tab = settings.Current.SideMenuTab };
        Check("the next side menu opens with it", next.Tab == SideMenuTab.Playlists && next.ShowsPlaylistsHint);

        // Keyboard: the strip is one stop; Left and Right switch.
        rig.Shelf.Like(Dummy.Make(rig.Folder, "a.mov"));
        string id = rig.Playlists.CreateAndAdd("One", rig.Video("a.mov"))!.Id;
        tabs.TabButtons[1].Focus();
        Check("only the chosen tab is a stop", tabs.TabButtons[1].IsTabStop && !tabs.TabButtons[0].IsTabStop);
        Drive.Key(tabs.TabButtons[1], Key.Left);
        Check("Left: Liked", menu.Tab == SideMenuTab.Liked && tabs.TabButtons[0].IsKeyboardFocused && menu.LikedList.IsVisible);
        Drive.Key(tabs.TabButtons[0], Key.Right);
        Check("Right: Playlists", menu.Tab == SideMenuTab.Playlists && menu.PlaylistsList.IsVisible && !menu.LikedList.IsVisible);
        (Keyboard.FocusedElement as UIElement)?.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        Drive.Pump();
        Check("the next Tab is in the chosen tab's list", (Keyboard.FocusedElement as VideoRow)?.Model?.PlaylistId == id, Keyboard.FocusedElement);
        await Task.CompletedTask;
    }

    // ---- Playlists tree (3.7, 3.8) ----

    private static async Task PlaylistsTree()
    {
        using var rig = new SideRig("tree");
        var (menu, lists) = (rig.Menu, rig.Playlists);
        var tree = menu.PlaylistsList;
        string a = Dummy.Make(rig.Folder, "a.mov"), b = Dummy.Make(rig.Folder, "b.mov"), c = Dummy.Make(rig.Folder, "c.mov"), d = Dummy.Make(rig.Folder, "d.mov");
        string serve = lists.Create("Serve")!.Id, best = lists.Create("Best")!.Id, none = lists.Create("Empty")!.Id;
        foreach (string path in new[] { c, a, b }) lists.Add(serve, path, TimeSpan.FromSeconds(42));
        lists.Add(best, d);
        menu.Tab = SideMenuTab.Playlists;
        rig.Window.UpdateLayout();
        SameList("playlists as created, closed, with their counts", rig.Tree, "- Serve 3", "- Best 1", "- Empty 0");
        int changes = 0;
        menu.OpenPlaylistsChanged += (_, _) => changes++;

        RowModel Row(string name) => menu.TreeRows.First(r => r.Name == name);
        VideoRow Shown(string name)
        {
            rig.Window.UpdateLayout();
            Drive.Pump(); // rows get their contents one at a time
            return tree.RowOf(Row(name))!;
        }
        double X(FrameworkElement e) => e.TranslatePoint(new Point(0, 0), menu).X;
        static FontWeight Weight(VideoRow row) => (FontWeight)row.NameText!.GetValue(TextElement.FontWeightProperty);

        tree.Activate(Row("Serve"));
        SameList("a click opens it: its videos in the order added", rig.Tree, "+ Serve 3", "  c.mov", "  a.mov", "  b.mov", "- Best 1", "- Empty 0");
        Check("told once, with the open ones", changes == 1 && menu.OpenPlaylists.SequenceEqual([serve]));
        Check("opening is not opening a video", rig.Opened.Count == 0);
        var parent = Shown("Serve");
        SameList("open: chevron down, open folder", Drive.Find<Icon>(parent).Select(i => $"{i.Kind} {i.Size}"), "chevron-down 16", "folder-open 20");
        SameList("closed: chevron right, folder", Drive.Find<Icon>(Shown("Best")).Select(i => i.Kind ?? ""), "chevron-right", "folder");
        Same("a playlist is 36 high", parent.ActualHeight, 36.0);
        Same("its videos have two lines", Shown("a.mov").ActualHeight, Metrics.VideoRow);
        // [8 inset][16][chevron 16][4][folder 20][8][name; and [8][16][indent 40][marker 16][name.
        Same("chevron 16 in", X(Drive.Find<Icon>(parent).First()), 24.0);
        Same("folder icon after 4", X(Drive.Find<Icon>(parent).Last()), 44.0);
        Same("playlist name after 8", X(parent.NameText!), 72.0);
        Same("videos are indented 40, then the marker column", X(Shown("a.mov").NameText!), 80.0);
        Same("count at the right, 16 in", X(parent.Part<TextBlock>("Count")!) + parent.Part<TextBlock>("Count")!.ActualWidth, 300 - 8 - 16.0);
        SameList("separators start at the label, at the indent for videos", new[] { "Serve", "a.mov", "Best" }.Select(n => $"{Row(n).LineMargin.Left} {Row(n).IsFirst}"), "64 True", "56 False", "64 False");
        Same("duration of a video", Row("a.mov").Duration, "0:42");

        tree.Activate(Row("Empty"));
        SameList("an open, empty playlist", rig.Tree[^2..], "+ Empty 0", "  No videos yet");
        var note = menu.TreeRows[^1];
        Check("the line is no row to use", note.Kind == RowKind.Note && tree.DressedRowOf(note) is { IsEnabled: false } && menu.TreeMenu(note) is null);
        tree.Activate(note);
        tree.Activate(Row("Empty"));
        Same("a click closes it again", rig.Tree[^1], "- Empty 0");
        Same("told each time", changes, 3);

        // Opening a video tells which list it is played from.
        tree.Activate(Row("a.mov"));
        Check("a click on a video: open it from this playlist", rig.Opened is ["a.mov"] && rig.Sources[0] == PlaySource.Playlist(serve), string.Join(",", rig.Sources));
        menu.FolderList.Activate(new RowModel(b) { Path = b });
        menu.Tab = SideMenuTab.Liked;
        rig.Shelf.Like(d);
        menu.LikedList.Activate(menu.LikedRows[0]);
        SameList("the folder list and Liked say so too", rig.Sources.Select(s => $"{s.Kind}"), "Playlist", "Folder", "Liked");
        menu.Tab = SideMenuTab.Playlists;

        // The window opens the video and says what is played: looks of 3.8.
        rig.List.SetOpenVideo(a);
        menu.Playing = PlaySource.Playlist(serve);
        lists.Add(best, a);
        tree.Activate(Row("Best"));
        Check("the folder list follows", await Drive.Until(() => menu.FolderRows.Count == 4));
        var inServe = menu.TreeRows.First(r => r.Name == "a.mov" && r.PlaylistId == serve);
        var inBest = menu.TreeRows.First(r => r.Name == "a.mov" && r.PlaylistId == best);
        var inFolder = menu.FolderRows.First(r => r.Name == "a.mov");
        Check("the open look in every list", inServe.IsOpen && inBest.IsOpen && inFolder.IsOpen && menu.TreeRows.Count(r => r.IsOpen) == 2);
        Check("the marker only in the list being played", inServe.IsPlaying && !inBest.IsPlaying && !inFolder.IsPlaying);
        Check("that playlist's name is strong", Row("Serve").IsPlaying && !Row("Best").IsPlaying);
        var open = tree.DressedRowOf(inServe)!;
        Check("drawn: marker, strong name", Drive.Find<Icon>(open).Single().Kind == "marker" && Weight(open) == FontWeights.Medium && Weight(Shown("Serve")) == FontWeights.Medium);
        Check("no marker elsewhere", Drive.Find<Icon>(tree.DressedRowOf(inBest)!).Single().Kind is null or "" && Weight(Shown("Best")) != FontWeights.Medium);
        Same("the marker is the 8 x 8 triangle in its 16 column", (Drive.Find<Icon>(open).Single().Size, X(Drive.Find<Icon>(open).Single())), (8.0, 68.0));
        menu.Playing = PlaySource.Folder;
        Check("played from the folder: the marker moves there", !inServe.IsPlaying && inServe.IsOpen && inFolder.IsPlaying && !Row("Serve").IsPlaying);
        menu.Playing = PlaySource.Playlist(serve);

        rig.Opened.Clear();
        tree.Activate(inServe);
        Check("clicking the open video in its list does nothing", rig.Opened.Count == 0 && rig.Chosen.Count == 0);
        tree.Activate(inBest);
        menu.FolderList.Activate(inFolder);
        Check("in another list: that list is played from now on, nothing is opened again", rig.Opened.Count == 0 && rig.Chosen.SequenceEqual([PlaySource.Playlist(best), PlaySource.Folder]), string.Join(",", rig.Chosen));

        // Missing videos: the rules of the liked shelf.
        File.Delete(c);
        await lists.RecheckAsync();
        Check("a deleted file is shown as missing", await Drive.Until(() => Row("c.mov").IsMissing));
        var missing = Shown("c.mov");
        Check("Missing in the second line, and no duration", !Drive.Find<TextBlock>(missing).Any(t => t.IsVisible) && Row("c.mov").SecondLine == "Missing" && Row("c.mov").RowTip == c);
        Same("its name is greyed", (missing.NameText!.GetValue(TextElement.ForegroundProperty) as SolidColorBrush)?.Color, Theme.Color("text-disabled"));
        tree.Activate(Row("c.mov"));
        Check("a click on it does nothing", rig.Opened.Count == 0);
        Dummy.Make(rig.Folder, "c.mov");
        await lists.RecheckAsync();
        Check("found again: back to normal by itself", await Drive.Until(() => !Row("c.mov").IsMissing));

        // The step key rule: nothing is updated while one is held.
        Motion.StepKeyHeld = true;
        lists.Add(best, b);
        lists.Create("Later");
        Drive.Pump();
        Check("not updated while a step key is held", rig.Tree.Length == 8 && !rig.Tree.Contains("- Later 0"), string.Join(" | ", rig.Tree));
        Motion.StepKeyHeld = false;
        Check("updated after it", await Drive.Until(() => rig.Tree.Contains("- Later 0") && rig.Tree.Contains("+ Best 3")), string.Join(" | ", rig.Tree));

        // The open playlists can be given back after a restart.
        var again = new SideMenu { Tab = SideMenuTab.Playlists };
        again.Attach(rig.List, rig.Durations, rig.Shelf, lists, rig.Tags);
        again.OpenPlaylists = [best];
        SameList("open playlists set by the owner", again.TreeRows.Where(r => r.IsExpanded).Select(r => r.Name), "Best");
        again.Detach();
    }

    private static async Task TreeChanges()
    {
        using var rig = new SideRig("tree-changes");
        var (menu, lists) = (rig.Menu, rig.Playlists);
        var tree = menu.PlaylistsList;
        string a = Dummy.Make(rig.Folder, "a.mov"), b = Dummy.Make(rig.Folder, "b.mov"), c = Dummy.Make(rig.Folder, "c.mov");
        string serve = lists.Create("Serve")!.Id, best = lists.Create("Best")!.Id;
        foreach (string path in new[] { a, b, c }) lists.Add(serve, path);
        lists.Add(best, a);
        menu.Tab = SideMenuTab.Playlists;
        menu.OpenPlaylists = [serve];
        rig.Window.Activate();
        Drive.PostKey(rig.Window, 0x10); // any key: the keyboard was the last thing used
        await Task.Delay(100);
        RowModel Row(string name) => menu.TreeRows.First(r => r.Name == name);

        // Rename (3.7): the name becomes a field in place.
        menu.BeginRename(Row("Serve"));
        var field = menu.RenameField!;
        Check("the name becomes a text field, all selected, with the keyboard", field != null && field.Text == "Serve" && field.Box.SelectedText == "Serve" && field.Box.IsKeyboardFocused);
        rig.Window.UpdateLayout();
        var container = tree.RowOf(Row("Serve"))!;
        Check("28 high, in the name's place", field!.Field.ActualHeight == 28 && !container.NameText!.IsVisible, field.Field.ActualHeight);
        Check("its text starts where the name stood", Math.Abs(field.Box.TranslatePoint(new Point(field.Box.Padding.Left + 2, 0), menu).X - container.NameText!.TranslatePoint(new Point(0, 0), menu).X) <= 2,
            $"{field.Box.TranslatePoint(new Point(field.Box.Padding.Left + 2, 0), menu).X} {container.NameText.TranslatePoint(new Point(0, 0), menu).X}");
        field.Text = "";
        Drive.Key(field.Box, Key.Enter);
        Check("an empty name is refused: danger outline, the field stays", menu.RenameField == field && field.Error != null && (field.Back.BorderBrush as SolidColorBrush)?.Color == Theme.Color("danger") && lists.Find(serve)!.Name == "Serve");
        rig.Window.UpdateLayout();
        Check("no sentence under it: the row keeps its height", field.ErrorElement.DesiredSize.Height == 0 && field.ActualHeight == 28 && container.ActualHeight == 36, field.ActualHeight);
        field.Text = "best";
        Check("typing clears the outline", field.Error is null);
        Drive.Key(field.Box, Key.Enter);
        Check("another playlist's name is refused", menu.RenameField == field && field.Error != null && lists.Find(serve)!.Name == "Serve");
        field.Text = "  Serves  ";
        Drive.Key(field.Box, Key.Enter);
        Check("Enter saves", menu.RenameField is null && lists.Find(serve)!.Name == "Serves" && rig.Tree[0] == "+ Serves 3" && tree.RowOf(Row("Serves"))!.NameText!.IsVisible, rig.Tree[0]);
        menu.BeginRename(Row("Serves"));
        menu.RenameField!.Text = "Other";
        Drive.Key(menu.RenameField.Box, Key.Escape);
        Check("Esc gives up", menu.RenameField is null && lists.Find(serve)!.Name == "Serves");
        menu.BeginRename(Row("Serves"));
        Drive.Key(menu.RenameField!.Box, Key.Escape);
        Check("Esc gives up also with nothing typed", menu.RenameField is null);
        tree.FocusRow(Row("Serves"));
        Drive.Key(tree.RowOf(Row("Serves"))!, Key.F2);
        Check("F2 on a focused playlist row renames", menu.RenameField is { Text: "Serves" });
        menu.RenameField!.Text = "Lost";
        Drive.Key(menu.RenameField.Box, Key.Enter);
        Check("after Enter the ring is on the row again", (Keyboard.FocusedElement as VideoRow)?.Model?.Name == "Lost", Keyboard.FocusedElement);
        Drive.Key(tree.RowOf(Row("Lost"))!, Key.F2);
        menu.RenameField!.Text = "Changed";
        menu.TabStrip.TabButtons[1].Focus();
        Drive.Pump();
        Check("a click elsewhere gives up", menu.RenameField is null && lists.Find(serve)!.Name == "Lost");
        tree.FocusRow(Row("a.mov"));
        Drive.Key(tree.RowOf(Row("a.mov"))!, Key.F2);
        Check("F2 on a video does nothing", menu.RenameField is null);
        lists.Rename(serve, "Serve");
        Choose(menu.TreeMenu(Row("Serve"))!, "Rename");
        Drive.Pump();
        Check("Rename from the menu", menu.RenameField is { Text: "Serve" } && menu.RenameField.Box.IsKeyboardFocused);
        menu.EndRename(save: false);

        // Keys of the tree (13.1).
        var video = menu.TreeRows.First(r => r.Name == "b.mov");
        tree.FocusRow(video);
        Drive.Key(tree.RowOf(video)!, Key.Left);
        Same("Left on a video: to its playlist", (Keyboard.FocusedElement as VideoRow)?.Model?.Name, "Serve");
        Drive.Key(tree.RowOf(Row("Serve"))!, Key.Left);
        Check("Left on an open playlist closes it", !Row("Serve").IsExpanded && rig.Tree.Length == 2);
        Drive.Key(tree.RowOf(Row("Serve"))!, Key.Left);
        Check("Left on a closed one does nothing", !Row("Serve").IsExpanded);
        Drive.Key(tree.RowOf(Row("Serve"))!, Key.Right);
        Check("Right opens it", Row("Serve").IsExpanded && (Keyboard.FocusedElement as VideoRow)?.Model?.Name == "Serve");
        Drive.Key(tree.RowOf(Row("Serve"))!, Key.Enter);
        Drive.Key(tree.RowOf(Row("Serve"))!, Key.Enter);
        Check("Enter closes and opens", Row("Serve").IsExpanded && rig.Opened.Count == 0);
        Drive.Key(tree.RowOf(Row("Serve"))!, Key.Down);
        Drive.Key((UIElement)Keyboard.FocusedElement, Key.Enter);
        Check("Down, Enter on a video opens it from the playlist", rig.Opened is ["a.mov"] && rig.Sources[0] == PlaySource.Playlist(serve));

        // Remove from playlist (N6).
        Drive.Key((UIElement)Keyboard.FocusedElement, Key.Delete);
        Check("Delete on a video row removes it, with a notice", rig.Tree.SequenceEqual(["+ Serve 2", "  b.mov", "  c.mov", "- Best 1"]) && rig.Notices is [{ Text: "Removed from playlist", ButtonText: "Undo", Icon: null }], string.Join(" | ", rig.Tree));
        Same("the notice stays 6 s", rig.Notices[0].Time, TimeSpan.FromSeconds(6));
        Same("the ring is on the row that took its place", (Keyboard.FocusedElement as VideoRow)?.Model?.Name, "b.mov");
        Check("the file is untouched", File.Exists(a));
        rig.Notices[0].ButtonAction!();
        SameList("Undo puts it back, at the end", rig.Tree, "+ Serve 3", "  b.mov", "  c.mov", "  a.mov", "- Best 1");
        Choose(menu.TreeMenu(Row("c.mov"))!, "Remove from playlist");
        Check("from the menu", rig.Tree.Length == 4 && rig.Notices.Count == 2 && rig.Notices[1].Text == "Removed from playlist");
        rig.Notices[1].ButtonAction!();

        // Locate for a missing video.
        File.Delete(b);
        await lists.RecheckAsync();
        await Drive.Until(() => Row("b.mov").IsMissing);
        string found = Dummy.Make(rig.Folder, "b found.mov"), start = "";
        menu.ChooseVideo = folder => { start = folder ?? ""; return null; };
        Choose(menu.TreeMenu(Row("b.mov"))!, "Locate…");
        Check("Locate… starts in the last known folder; cancelled, nothing changes", start == rig.Folder && Row("b.mov").IsMissing);
        menu.ChooseVideo = _ => found;
        Choose(menu.TreeMenu(Row("b.mov"))!, "Locate…");
        Check("Locate… repairs the entry and opens nothing", rig.Tree.Contains("  b found.mov") && !rig.Tree.Contains("  b.mov") && rig.Tree[0] == "+ Serve 3" && rig.Opened.Count == 1, string.Join(" | ", rig.Tree));

        // Delete a playlist (N7).
        rig.Notices.Clear();
        Choose(menu.TreeMenu(Row("Serve"))!, "Delete");
        Check("Delete: at once, with a notice that names it", rig.Tree.SequenceEqual(["- Best 1"]) && rig.Notices is [{ Text: "Playlist deleted", Detail: "Serve", ButtonText: "Undo", Icon: null }], string.Join(" | ", rig.Tree));
        rig.Notices[0].ButtonAction!();
        SameList("Undo brings it back with its videos and its place", rig.Tree, "+ Serve 3", "  a.mov", "  c.mov", "  b found.mov", "- Best 1");
        tree.FocusRow(Row("Best"));
        Drive.Key(tree.RowOf(Row("Best"))!, Key.Delete);
        Check("Delete on a focused playlist row", lists.Items.Count == 1 && rig.Notices.Count == 2 && (Keyboard.FocusedElement as VideoRow)?.Model != null);
        rig.Notices[1].ButtonAction!();
        Same("and back", lists.Items.Count, 2);
    }

    // ---- Tag flags (2.20) ----

    private static async Task TagFlagRules()
    {
        using var rig = new SideRig("flags", tags: 5);
        var (menu, store) = (rig.Menu, rig.Tags);
        string[] files = [.. Enumerable.Range(0, 6).Select(i => Dummy.Make(rig.Folder, $"t{i}.mov"))];
        store.Set(files[1], 1, true);
        foreach (int tag in new[] { 2, 0, 1 }) store.Set(files[3], tag, true);
        for (int tag = 0; tag < 5; tag++) store.Set(files[5], tag, true);
        rig.List.SetOpenVideo(files[0]);
        Check("list", await Drive.Until(() => menu.FolderRows.Count == 6));
        rig.Window.UpdateLayout();
        Drive.Pump();

        TagFlags Flags(VideoListBox list, RowModel row) => Drive.Find<TagFlags>(list.DressedRowOf(row)!).First();
        TagFlags Of(int file) => Flags(menu.FolderList, menu.FolderRows[file]);
        string Drawn(TagFlags flags) => string.Join(",", flags.ShownColors) + flags.MoreText;
        double NameX(int file) => menu.FolderList.RowOf(menu.FolderRows[file])!.NameText!.TranslatePoint(new Point(0, 0), menu).X;

        SameList("0, 1, 3 and 5 tags", new[] { 0, 1, 3, 5 }.Select(i => Drawn(Of(i))), "", "mint", "sandstone,mint,sky", "sandstone,mint,sky+2");
        Check("no tags: no flag and no reserved space", Of(0).ActualWidth == 0 && Of(0).Margin.Right == 0 && NameX(0) == 8 + 16 + 16, NameX(0));
        // Whole screen pixels: at 125 % a gap of 6 is drawn as 6.4.
        Check("one flag: 12 wide, then 6 before the name", Math.Abs(NameX(1) - NameX(0) - 18) < 1, NameX(1) - NameX(0));
        Check("three flags, 2 apart", Math.Abs(NameX(3) - NameX(0) - (3 * 12 + 2 * 2 + 6)) < 1.5, NameX(3) - NameX(0));
        var five = Of(5);
        var more = Drive.Find<TextBlock>(five).Single();
        Check("five: three flags and +2, caption, 2 after the last flag", more.Text == "+2" && more.Style == Theme.Style("caption") && more.Margin.Left == 2 && (more.Foreground as SolidColorBrush)?.Color == Theme.Color("text-muted"));
        Check("flags are 12 x 12 in the tag's colour", Drive.Find<TagFlag>(five).All(f => f.ActualWidth == 12 && f.ActualHeight == 12) && (Drive.Find<TagFlag>(five).First().Fill as SolidColorBrush)?.Color == Theme.Color("accent-sandstone"));
        SameList("tooltip: the tag names", new[] { 1, 3, 5 }.Select(i => Tip.GetText(Of(i)) ?? ""), "Tag 2", "Tag 1, Tag 2, Tag 3", "Tag 1, Tag 2, Tag 3, Tag 4, Tag 5");
        Check("spoken with the name", menu.FolderRows[3].SpokenName == "t3.mov, Tag 1, Tag 2, Tag 3", menu.FolderRows[3].SpokenName);

        // Live: tags given and taken, colours, names and the number of tags.
        store.Set(files[0], 4, true);
        Same("a tag given elsewhere shows at once", Drawn(Of(0)), "rose");
        store.Set(files[0], 4, false);
        Same("and goes", Drawn(Of(0)), "");
        var set = menu.Tags;
        var free = set.FreeColours(1).First(c => c != set[1]!.Colour);
        menu.Tags = set.WithColour(1, free);
        Same("a tag's colour changes", Drawn(Of(1)), TagFlags.ColorName(free));
        Same("in every row", Drawn(Of(3)), $"sandstone,{TagFlags.ColorName(free)},sky");
        menu.Tags = menu.Tags.WithName(1, "Slow");
        Same("a tag's name changes", Tip.GetText(Of(1)), "Slow");
        menu.Tags = menu.Tags.WithCount(2);
        SameList("fewer tags: the higher ones are hidden", new[] { 1, 3, 5 }.Select(i => Drawn(Of(i))), TagFlags.ColorName(free), $"sandstone,{TagFlags.ColorName(free)}", $"sandstone,{TagFlags.ColorName(free)}");
        menu.Tags = menu.Tags.WithCount(0);
        rig.Window.UpdateLayout();
        Check("no tags set up: no flags", menu.FolderRows.All(r => r.Tags.Count == 0) && NameX(5) == NameX(0), NameX(5));
        menu.Tags = set;
        Same("more again: the marks come back", Drawn(Of(5)), "sandstone,mint,sky+2");

        // The same in the other two lists.
        rig.Shelf.Like(files[3]);
        string list = rig.Playlists.CreateAndAdd("One", files[5])!.Id;
        rig.Playlists.Add(list, files[0]);
        menu.OpenPlaylists = [list];
        Same("Liked", Drawn(Flags(menu.LikedList, menu.LikedRows[0])), "sandstone,mint,sky");
        menu.Tab = SideMenuTab.Playlists;
        rig.Window.UpdateLayout();
        Same("Playlists", Drawn(Flags(menu.PlaylistsList, menu.TreeRows[1])), "sandstone,mint,sky+2");
        Check("a playlist row has none", Drive.Find<TagFlags>(menu.PlaylistsList.DressedRowOf(menu.TreeRows[0])!).Any() == false);
        // A name keeps its last 8 characters: with too little room for them (240 wide, an indent, a marker, flags) it is cut, never drawn over the duration.
        Check("names are cut at their column's edge", new[] { menu.FolderList.RowOf(menu.FolderRows[5]), menu.PlaylistsList.RowOf(menu.TreeRows[0]), menu.PlaylistsList.RowOf(menu.TreeRows[1]) }.All(r => r?.NameText?.ClipToBounds == true));
        store.Set(files[0], 2, true);
        Same("live there too", Drawn(Flags(menu.PlaylistsList, menu.TreeRows[2])), "sky");

        Motion.StepKeyHeld = true;
        store.Set(files[0], 3, true);
        Drive.Pump();
        Same("not while a step key is held", menu.FolderRows[0].Tags.Count, 1);
        Motion.StepKeyHeld = false;
        Check("afterwards", await Drive.Until(() => menu.FolderRows[0].Tags.Count == 2));
    }

    // ---- Right-click menus (3.9) ----

    private static async Task RowMenus()
    {
        using var rig = new SideRig("menus", tags: 3);
        var (menu, lists) = (rig.Menu, rig.Playlists);
        string a = Dummy.Make(rig.Folder, "a.mov"), b = Dummy.Make(rig.Folder, "b.mov"), c = Dummy.Make(rig.Folder, "c.mov"), gone = Dummy.Make(rig.Folder, "gone.mov");
        string list = lists.Create("Serve")!.Id;
        lists.Add(list, a);
        lists.Add(list, gone);
        rig.Shelf.Like(gone);
        rig.Shelf.Like(b);
        rig.List.SetOpenVideo(a);
        await Drive.Until(() => menu.FolderRows.Count == 4);
        File.Delete(gone);
        await rig.Shelf.RecheckAsync();
        await lists.RecheckAsync();
        await Drive.Until(() => menu.FolderRows.Count == 3 && menu.LikedRows.Any(r => r.IsMissing));
        menu.OpenPlaylists = [list];
        RowModel Folder(string name) => menu.FolderRows.First(r => r.Name == name);
        RowModel Liked(string name) => menu.LikedRows.First(r => r.Name == name);
        RowModel Tree(string name) => menu.TreeRows.First(r => r.Name == name);

        // Folder list.
        var folder = menu.FolderMenu(Folder("c.mov"));
        SameList("folder list", Items(folder), "Open", "Like", "-", "Tag 1", "Tag 2", "Tag 3", "-", "Show in File Explorer");
        SameList("tag items: flag, name, tick", folder.Items.OfType<MenuItem>().Where(i => i.IsCheckable).Select(i => $"{(i.Icon as TagFlag)?.Color} {i.IsChecked} {i.StaysOpenOnClick}"),
            "sandstone False False", "mint False False", "sky False False");
        Tick(folder, "Tag 2");
        Check("choosing a tag ticks it", rig.Tags.TagsOf(c).SequenceEqual([1]) && Folder("c.mov").Tags.Single().Name == "Tag 2");
        Same("the next menu shows the tick", Ticks(menu.FolderMenu(Folder("c.mov"))), "-x-");
        Tick(menu.FolderMenu(Folder("c.mov")), "Tag 2");
        Check("choosing it again unticks it", rig.Tags.TagsOf(c).Count == 0 && Folder("c.mov").Tags.Count == 0);
        Check("Open is disabled on the open video only", !menu.FolderMenu(Folder("a.mov")).Items.OfType<MenuItem>().First().IsEnabled && folder.Items.OfType<MenuItem>().First().IsEnabled);
        Choose(folder, "Open");
        Check("Open", rig.Opened is ["c.mov"] && rig.Sources[0] == PlaySource.Folder);
        Choose(folder, "Show in File Explorer");
        SameList("Show in File Explorer", rig.Shown, "c.mov");
        Choose(folder, "Like");
        Check("Like", rig.Shelf.IsLiked(c) && rig.Notices.Count == 0);
        SameList("then Unlike", Items(menu.FolderMenu(Folder("c.mov")))[..2], "Open", "Unlike");
        Choose(menu.FolderMenu(Folder("c.mov")), "Unlike");
        Check("Unlike from the folder list: no notice", !rig.Shelf.IsLiked(c) && rig.Notices.Count == 0);

        // Liked.
        SameList("liked, available", Items(menu.LikedMenu(Liked("b.mov"))), "Open", "Unlike", "-", "Tag 1", "Tag 2", "Tag 3", "-", "Show in File Explorer");
        Tick(menu.LikedMenu(Liked("b.mov")), "Tag 3");
        Check("a tag from Liked shows in the folder list too", Folder("b.mov").Tags.Single().Name == "Tag 3" && Liked("b.mov").Tags.Count == 1);
        Choose(menu.LikedMenu(Liked("b.mov")), "Open");
        Check("Open from Liked", rig.Opened[^1] == "b.mov" && rig.Sources[^1] == PlaySource.Liked);
        Choose(menu.LikedMenu(Liked("b.mov")), "Unlike");
        Check("Unlike from Liked: notice with Undo", !rig.Shelf.IsLiked(b) && rig.Notices is [{ Text: "Removed from Liked", ButtonText: "Undo", Icon: null }]);
        rig.Notices[0].ButtonAction!();
        SameList("liked, missing", Items(menu.LikedMenu(Liked("gone.mov"))), "Locate…", "Remove");
        Choose(menu.LikedMenu(Liked("gone.mov")), "Remove");
        Check("Remove: notice with Undo", menu.LikedRows.Count == 1 && rig.Notices.Count == 2 && rig.Notices[1].Text == "Removed from Liked");
        rig.Notices[1].ButtonAction!();

        // Playlists.
        var playlist = menu.TreeMenu(Tree("Serve"))!;
        SameList("playlist", Items(playlist), "Rename", "Delete");
        Same("Delete is the danger item, last", ((playlist.Items[^1] as MenuItem)!.Foreground as SolidColorBrush)?.Color, Theme.Color("danger"));
        SameList("video in a playlist", Items(menu.TreeMenu(Tree("a.mov"))!), "Open", "-", "Tag 1", "Tag 2", "Tag 3", "-", "Show in File Explorer", "Remove from playlist");
        Check("Open is disabled on the open video", !menu.TreeMenu(Tree("a.mov"))!.Items.OfType<MenuItem>().First().IsEnabled);
        SameList("missing video in a playlist", Items(menu.TreeMenu(Tree("gone.mov"))!), "Locate…", "Remove from playlist");
        rig.Notices.Clear();
        Choose(menu.TreeMenu(Tree("gone.mov"))!, "Remove from playlist");
        Check("a missing video is removed with the notice", rig.Tree.Length == 2 && rig.Notices is [{ Text: "Removed from playlist" }]);
        lists.Add(list, c);
        Choose(menu.TreeMenu(Tree("c.mov"))!, "Open");
        Check("Open from a playlist", rig.Opened[^1] == "c.mov" && rig.Sources[^1] == PlaySource.Playlist(list));
        Tick(menu.TreeMenu(Tree("c.mov"))!, "Tag 1");
        Check("a tag from a playlist", rig.Tags.Has(c, 0) && Tree("c.mov").Tags.Count == 1);

        // No tags set up: the tag items and both dividers are left out.
        menu.Tags = TagSet.Default.WithCount(0);
        SameList("no tags: folder list", Items(menu.FolderMenu(Folder("c.mov"))), "Open", "Like", "Show in File Explorer");
        SameList("no tags: liked", Items(menu.LikedMenu(Liked("b.mov"))), "Open", "Unlike", "Show in File Explorer");
        SameList("no tags: video in a playlist", Items(menu.TreeMenu(Tree("c.mov"))!), "Open", "Show in File Explorer", "Remove from playlist");
        menu.Tags = TagSet.Default.WithCount(8);
        Same("eight tags: eight items", menu.FolderMenu(Folder("c.mov")).Items.OfType<MenuItem>().Count(i => i.IsCheckable), 8);

        // A real right-click on a tree row opens its menu, and never the video.
        menu.Tab = SideMenuTab.Playlists;
        rig.Window.UpdateLayout();
        Drive.Pump();
        rig.Opened.Clear();
        var row = menu.PlaylistsList.RowOf(Tree("Serve"))!;
        var down = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Right) { RoutedEvent = UIElement.MouseRightButtonDownEvent };
        row.RaiseEvent(down);
        Check("the right button never opens or closes anything", down.Handled && rig.Opened.Count == 0 && Tree("Serve").IsExpanded);
        rig.Window.Activate();
        menu.PlaylistsList.FocusRow(Tree("Serve"));
        Drive.PostKey(rig.Window, 0x5D);
        Drive.PostKey(rig.Window, 0x5D, up: true);
        await Task.Delay(150);
        Drive.Pump();
        var open = PresentationSource.CurrentSources.OfType<PresentationSource>().Select(x => x.RootVisual is { } root ? Drive.Find<ContextMenu>(root).FirstOrDefault() : null).FirstOrDefault(m => m is { IsOpen: true });
        Check("the Menu key on a focused tree row: its menu", open != null && Items(open).SequenceEqual(["Rename", "Delete"]) && rig.Opened.Count == 0, open is null ? "no menu" : string.Join(",", Items(open)));
        if (open != null) open.IsOpen = false;
        await Task.Delay(100);
        Drive.Pump();
    }

    // ---- Sizes (3.4, 3.10) ----

    private static async Task SideSizes()
    {
        using var rig = new SideRig("sizes");
        var menu = rig.Menu;
        Dummy.Make(rig.Folder, "a.mov");
        Dummy.Make(rig.Folder, "b.mov");
        rig.List.SetOpenVideo(rig.Video("a.mov"));
        await Drive.Until(() => menu.FolderRows.Count == 2);
        rig.Window.UpdateLayout();
        Same("width: the hairline is inside it", menu.ActualWidth, 300.0);
        Same("a panel is as tall as its rows, with 8 above and below them", menu.FolderPanel.ActualHeight, 8 + 72 + 8.0);
        Same("the first row begins 8 below the panel's edge", menu.FolderList.RowOf(menu.FolderRows[0])!.TranslatePoint(new Point(0, 0), menu.FolderPanel).Y, 8.0);
        Same("content inset 8", menu.FolderPanel.TranslatePoint(new Point(0, 0), menu), new Point(8, 8 + 28));
        Same("panel width", menu.FolderPanel.ActualWidth, 300 - 16.0);
        var grip = menu.WidthGrip;
        Check("the width's grab zone: 6 wide, inside the side menu", Math.Abs(grip.ActualWidth - 6) < 1 && grip.TranslatePoint(new Point(grip.ActualWidth, 0), menu).X == 300 && grip.Cursor == Cursors.SizeWE, grip.ActualWidth);
        Check("the split's grab zone: 16 high between the halves", menu.Splitter.ActualHeight == 16 && menu.Splitter.Cursor == Cursors.SizeNS && menu.Splitter.TranslatePoint(new Point(0, 0), menu).Y == 8 + menu.UpperHeight);
        for (int i = 0; i < 40; i++) Dummy.Make(rig.Folder, $"IMG_{i}.MOV");
        await Drive.Until(() => menu.FolderRows.Count == 42);
        rig.Window.UpdateLayout();
        Check("many rows: the panel fills its half and scrolls inside", Math.Abs(menu.FolderPanel.ActualHeight - (menu.UpperHeight - 28)) < 0.5 && menu.FolderPanel.Clip != null, menu.FolderPanel.ActualHeight);

        // Narrow windows: the pane keeps 624, the side menu gives way down to 240, then hides; it returns at 904.
        menu.MenuWidth = 400;
        var fits = new List<string>();
        foreach (double width in new[] { 1280.0, 1000, 880, 864, 863, 880, 903, 904, 1280 }) fits.Add($"{width}: {(menu.FitWindow(width) ? menu.MenuWidth : "hidden")}");
        SameList("the side menu at window widths", fits, "1280: 400", "1000: 376", "880: 256", "864: 240", "863: hidden", "880: hidden", "903: hidden", "904: 280", "1280: 400");

        // Short windows: a half never goes under 120.
        rig.Window.Height = 200;
        rig.Window.UpdateLayout();
        Check("short: both halves keep 120", menu.UpperHeight >= 120 && menu.LowerHeight >= 120, $"{menu.UpperHeight} {menu.LowerHeight}");
        rig.Window.Height = 1200;
        rig.Window.UpdateLayout();
        Check("tall: half and half", Math.Abs(menu.UpperHeight - menu.LowerHeight) < 1 && Math.Abs(menu.UpperHeight - (1200 - 32) / 2.0) < 1, menu.UpperHeight);
    }

    // ---- Many playlists: nothing heavy on the interface thread ----

    private static async Task ManyPlaylists()
    {
        using var rig = new SideRig("many-playlists", tags: 4);
        var (menu, lists) = (rig.Menu, rig.Playlists);
        var ids = new List<string>();
        for (int i = 0; i < 2000; i++) Dummy.Make(rig.Folder, $"IMG_{i}.MOV");
        foreach (string extra in new[] { "extra.MOV", "last.MOV", "held.MOV" }) Dummy.Make(rig.Folder, extra);
        for (int p = 0; p < 50; p++)
        {
            string id = lists.Create($"Playlist {p + 1}")!.Id;
            ids.Add(id);
            for (int v = 0; v < 40; v++) lists.Add(id, Path.Combine(rig.Folder, $"IMG_{p * 40 + v}.MOV"), TimeSpan.FromSeconds(v + 1));
        }
        menu.Tab = SideMenuTab.Playlists;
        var clock = Stopwatch.StartNew();
        menu.OpenPlaylists = ids;
        double all = clock.Elapsed.TotalMilliseconds;
        Same("50 playlists of 40 videos, all open", menu.TreeRows.Count, 50 + 2000);
        rig.Window.UpdateLayout();
        int made = Drive.Find<VideoRow>(menu.PlaylistsList).Count();
        Check("only the rows in view exist", made is > 3 and < 40, made);
        Check("and they come up empty: their contents follow one at a time", Drive.Find<VideoRow>(menu.PlaylistsList).Any(r => r.Template is null));
        Drive.Pump();
        await Task.Delay(100);
        Drive.Pump();
        Check("then all of them have their contents", Drive.Find<VideoRow>(menu.PlaylistsList).All(r => r.Template != null));

        // The longest the interface thread is busy in one go. Limits far above what was measured (under 10 ms).
        double Time(Action act)
        {
            clock.Restart();
            act();
            return clock.Elapsed.TotalMilliseconds;
        }
        var tree = menu.PlaylistsList;
        double close = Time(() => tree.Activate(menu.TreeRows[0])), open = Time(() => tree.Activate(menu.TreeRows[0]));
        double add = Time(() => lists.Add(ids[25], Path.Combine(rig.Folder, "extra.MOV"))), tag = Time(() => rig.Tags.Set(Path.Combine(rig.Folder, "IMG_7.MOV"), 2, true));
        double play = Time(() => menu.Playing = PlaySource.Playlist(ids[10])), tab = Time(() => { menu.Tab = SideMenuTab.Liked; menu.Tab = SideMenuTab.Playlists; });
        Console.WriteLine($"  all open {all:0.0} ms, close {close:0.0}, open {open:0.0}, add {add:0.0}, tag {tag:0.0}, list played {play:0.0}, tabs {tab:0.0}");
        Check("opening all at once stays under 250 ms", all < 250, all.ToString("0.0"));
        foreach (var (what, ms) in new[] { ("closing a playlist", close), ("opening one", open), ("adding a video", add), ("tagging a video", tag), ("another list played", play), ("switching tabs", tab) })
            Check($"{what} stays under 60 ms", ms < 60, ms.ToString("0.0"));
        Check("the tag reached its row", menu.TreeRows.First(r => r.Name == "IMG_7.MOV").Tags.Count == 1);

        rig.Window.UpdateLayout();
        var scroller = Drive.Find<ThinScrollViewer>(tree).First();
        scroller.ScrollToVerticalOffset(20000);
        rig.Window.UpdateLayout();
        double offset = scroller.VerticalOffset;
        lists.Add(ids[49], Path.Combine(rig.Folder, "last.MOV"));
        lists.Rename(ids[0], "Renamed");
        rig.Window.UpdateLayout();
        Check("changes elsewhere keep the scroll position", offset > 10000 && scroller.VerticalOffset == offset, $"{offset} {scroller.VerticalOffset}");

        Motion.StepKeyHeld = true;
        int before = menu.TreeRows.Count;
        double held = Time(() => { lists.Add(ids[3], Path.Combine(rig.Folder, "held.MOV")); rig.Tags.Set(Path.Combine(rig.Folder, "IMG_8.MOV"), 1, true); });
        Drive.Pump();
        Check("while a step key is held nothing is updated, and the change costs nothing", menu.TreeRows.Count == before && held < 5, held.ToString("0.0"));
        Motion.StepKeyHeld = false;
        Check("afterwards the tree catches up", await Drive.Until(() => menu.TreeRows.Count == before + 1));
    }

    // ---- Dark and light ----

    private static void SideColours()
    {
        foreach (var kind in new[] { ThemeKind.Dark, ThemeKind.Light })
        {
            Theme.Apply(kind, Theme.DefaultAccent);
            string name = kind.ToString().ToLowerInvariant();
            var top = new TopBar { FileName = "4K120HDR.MOV" };
            var picture = Drive.Picture(top, 600, Metrics.TopBarHeight);
            static string Hex(string token) => $"#{Theme.Color(token).R:X2}{Theme.Color(token).G:X2}{Theme.Color(token).B:X2}";
            string bg = Hex("bg"), block = Hex("block");
            Same($"{name}: the top bar is bg", Drive.Pixel(picture, 300, 4), bg);
            Same($"{name}: its name is text", (top.TitleElement.GetValue(TextElement.ForegroundProperty) as SolidColorBrush)?.Color, Theme.Color("text"));

            var side = new SideMenu();
            picture = Drive.Picture(side, 300, 500);
            Same($"{name}: the side menu is bg", Drive.Pixel(picture, 150, 4), bg);
            Same($"{name}: its panels are block", Drive.Pixel(picture, 284, 60), block);
            Same($"{name}: the chosen tab is block", Drive.Pixel(picture, 30, 262), block);
            Check($"{name}: the other tab has no fill", Drive.Pixel(picture, 150, 262) == bg, Drive.Pixel(picture, 150, 262));
            string edge = Drive.Pixel(picture, 299, 250);
            Check($"{name}: a hairline along the right edge, inside the width", edge != bg && Drive.Pixel(picture, 297, 250) == bg, edge);

            var more = new MoreMenu { VideoPath = "x.mov" };
            more.Measure(new Size(more.Width, 2000));
            picture = Drive.Picture(more, more.Width, more.DesiredSize.Height, background: "video-bg");
            Same($"{name}: the … menu is popup", Drive.Pixel(picture, 24 + 160, 16 + 4), Hex("popup"));
        }
        Theme.Apply(ThemeKind.Dark, Theme.DefaultAccent);
    }
}
