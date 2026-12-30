using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FramePlayer.Core;

namespace FramePlayer.Ui.Gallery;

/// <summary>The "…" menu (DESIGN.md section 5): its three sections, its keys, and its pop-up window.</summary>
internal static partial class Checks
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetFocus();

    private static async Task MoreChecks()
    {
        await Part("… menu: panel and subtitles", () => Do(MoreSubtitles));
        await Part("… menu: playlists and tags", MoreStores);
        await Part("… menu: new playlist", MoreNewPlaylist);
        await Part("… menu: keys", MoreKeys);
        await Part("… menu: pop-up window", MorePopupRules);
    }

    /// <summary>English, picture subtitles that cannot be shown, and a file next to the video.</summary>
    private static FakeSubtitles ThreeTracks() => new(new("English"), new("German · PGS", IsSupported: false), new("English · SRT file"));

    private sealed class MoreRig : IDisposable
    {
        public readonly string Video, Other;
        public readonly PlaylistStore Playlists;
        public readonly TagStore Tags;
        public readonly MoreMenu Menu;
        public Window? Window;
        public int Closes, SetUps;

        public MoreRig(string name, FakeSubtitles? subtitles = null, int tags = 2)
        {
            string root = Dummy.FreshFolder(_temp, name), data = Path.Combine(root, "data");
            Video = Dummy.Make(root, "open.mov");
            Other = Dummy.Make(root, "other.mov");
            Playlists = new PlaylistStore(data);
            Tags = new TagStore(data);
            Menu = new MoreMenu { Playlists = Playlists, TagStore = Tags, Tags = TagSet.Default.WithCount(tags), Subtitles = subtitles, VideoPath = Video, VideoDuration = TimeSpan.FromSeconds(42) };
            Menu.CloseRequested += (_, _) => Closes++;
            Menu.SetUpTagsRequested += (_, _) => SetUps++;
        }

        public string[] Keys => [.. Menu.Rows.Select(r => r.Key)];
        public string[] Labels => [.. Menu.Rows.Select(r => r.Label.Text)];
        public TickBox Box(string key) => Drive.Find<TickBox>(Menu.Row(key)!).Single();

        public void Show(double height = 700)
        {
            Window = Drive.Host(new Border { Child = Menu, VerticalAlignment = VerticalAlignment.Top }, Menu.Width, height);
            Window.Activate();
        }

        public void Dispose()
        {
            Window?.Close();
            Playlists.Dispose();
            Tags.Dispose();
        }
    }

    private static void MoreSubtitles()
    {
        Same("delay texts", string.Join(" | ", new[] { 0, 150, -50, 1000 }.Select(MoreMenu.DelayText)), "0 ms | +150 ms | −50 ms | +1000 ms");

        // The panel.
        var subtitles = ThreeTracks();
        using var rig = new MoreRig("more-subtitles", subtitles);
        var menu = rig.Menu;
        rig.Show();
        var frame = Drive.Find<PopupFrame>(menu).Single();
        Check("320 wide, padding 8 top and bottom, radius 12", menu.ActualWidth - 48 == 320 && frame.Padding == new Thickness(0, 8, 0, 8) && frame.CornerRadius == new CornerRadius(12), menu.ActualWidth);
        var titles = Drive.Find<TextBlock>(menu).Where(t => t.Style == Theme.Style("section")).ToList();
        SameList("three sections, always in this order", titles.Select(t => t.Text), "Subtitles", "Playlists", "Tags");
        Check("titles: rows 28 high, 16 from the left, muted", titles.All(t => ((FrameworkElement)t.Parent).ActualHeight == 28 && t.TranslatePoint(new Point(0, 0), menu).X == 24 + 16 && (t.Foreground as SolidColorBrush)?.Color == Theme.Color("text-muted")));
        Same("12 between sections", ((FrameworkElement)titles[1].Parent).Margin.Top, 12.0);
        Same("none above the first", ((FrameworkElement)titles[0].Parent).Margin.Top, 0.0);
        SameList("rows", rig.Labels, "Show subtitles", "Track", "Delay", "New playlist…", "Tag 1", "Tag 2");
        Check("rows 36 high, labels 16 in, body", menu.Rows.All(r => r.ActualHeight == 36 && r.Label.Style == Theme.Style("body")) && menu.Row("show")!.Label.TranslatePoint(new Point(0, 0), menu).X == 40);
        SameList("separators on top of every row but a section's first, from the label", menu.Rows.Select(r => r.HasLine ? $"{r.LineStart}" : "-"), "-", "16", "16", "16", "-", "44");

        // Three tracks, one of them not supported; subtitles off.
        Check("off: the switch is off and can be used", !menu.ShowSwitch.IsOn && menu.ShowSwitch.IsEnabled);
        Check("the track's name, muted, with a chevron", menu.TrackText == "English" && menu.ShowsTrackChevron && Drive.Find<Icon>(menu.Row("track")!).Single().Kind == "chevron-down");
        Check("delay disabled while subtitles are off", !menu.Row("delay")!.IsEnabled && !menu.DelayStepper.Minus.IsEnabled && menu.DelayStepper.Value == "0 ms");
        Drive.Click(menu.ShowSwitch);
        Check("the switch switches them on", subtitles.IsOn && menu.ShowSwitch.IsOn && menu.Row("delay")!.IsEnabled && rig.Closes == 0);
        subtitles.SetOn(false);
        Check("the Subtitles key changes it too, and the switch follows", !menu.ShowSwitch.IsOn && !menu.Row("delay")!.IsEnabled);
        subtitles.SetOn(true);

        // The track list opens in place.
        menu.Row("track")!.Use!();
        SameList("one row per track under the row", rig.Keys[..5], "show", "track", "track:0", "track:1", "track:2");
        Check("chevron up while open", menu.TracksOpen && Drive.Find<Icon>(menu.Row("track")!).Single().Kind == "chevron-up");
        rig.Window!.UpdateLayout();
        Check("labels indented 16 more", menu.Row("track:0")!.Label.TranslatePoint(new Point(0, 0), menu).X == 56 && menu.Row("track:0")!.LineStart == 32);
        SameList("a tick at the right end of the current one", Enumerable.Range(0, 3).Select(i => Drive.Find<Icon>(menu.Row("track:" + i)!).Single().Kind ?? ""), "check", "", "");
        Check("a track that is not supported is greyed and cannot be chosen", !menu.Row("track:1")!.IsEnabled && !menu.Row("track:1")!.IsStop && (menu.Row("track:1")!.Label.Foreground as SolidColorBrush)?.Color == Theme.Color("text-disabled") && menu.Row("track:2")!.IsStop);
        subtitles.SetOn(false);
        subtitles.Calls.Clear();
        menu.Row("track:2")!.Use!();
        Check("choosing a track closes the list and switches subtitles on", !menu.TracksOpen && subtitles is { SelectedTrack: 2, IsOn: true } && menu.TrackText == "English · SRT file" && menu.ShowSwitch.IsOn && rig.Closes == 0, string.Join(",", subtitles.Calls));
        menu.Row("track")!.Use!();
        menu.Row("track")!.Use!();
        Check("a second click on Track closes the list", !menu.TracksOpen && menu.Rows.Count == 6);

        // Delay: steps of 50 ms.
        subtitles.Calls.Clear();
        var stepper = menu.DelayStepper;
        for (int i = 0; i < 3; i++) Drive.Click(stepper.Plus);
        Check("plus three times", stepper.Value == "+150 ms" && subtitles.Calls.SequenceEqual(["delay 50", "delay 100", "delay 150"]), stepper.Value);
        for (int i = 0; i < 4; i++) Drive.Click(stepper.Minus);
        Same("minus four times", stepper.Value, "−50 ms");
        Drive.Click(stepper.Plus);
        Same("back", stepper.Value, "0 ms");
        subtitles.SetDelay(250);
        Same("changed by key: the value follows", stepper.Value, "+250 ms");
        Check("value: readout, in a box 72 wide", stepper.ValueWidth == 72 && stepper.ValueElement.Style == Theme.Style("readout"));
        SameList("tooltips with their keys' actions", new[] { stepper.Minus, stepper.Plus }.Select(b => $"{b.Label} {b.Action}"), "Earlier SubtitlesEarlier", "Later SubtitlesLater");
        Same("nothing closed the menu", rig.Closes, 0);

        // A video without subtitles.
        menu.Subtitles = null;
        Check("no subtitles: the switch off and disabled", !menu.ShowSwitch.IsOn && !menu.ShowSwitch.IsEnabled && !menu.Row("show")!.IsEnabled);
        Check("Track says No subtitles, greyed, no chevron", menu.TrackText == "No subtitles" && !menu.ShowsTrackChevron && !menu.Row("track")!.IsStop
            && (Drive.Find<TextBlock>(menu.Row("track")!).Last().Foreground as SolidColorBrush)?.Color == Theme.Color("text-disabled"));
        Check("Delay disabled", !menu.Row("delay")!.IsEnabled && stepper.Value == "0 ms");
        menu.Subtitles = new FakeSubtitles(new SubtitleChoice("German · PGS", IsSupported: false));
        Check("only tracks that cannot be shown: as without subtitles, but the list can be looked at", !menu.ShowSwitch.IsEnabled && menu.TrackText == "No subtitles" && menu.ShowsTrackChevron && menu.Row("track")!.IsStop);
        menu.Row("track")!.Use!();
        Check("its row is greyed", menu.Row("track:0") is { IsEnabled: false });

        // No video (the More button is disabled then).
        menu.Subtitles = ThreeTracks();
        rig.Playlists.Create("One");
        menu.VideoPath = null;
        Check("no video: nothing can be used", menu.Rows.All(r => !r.IsStop) && menu.TrackText == "No subtitles" && !rig.Box("tag:0").IsEnabled && !menu.Row("new")!.IsEnabled, string.Join(",", menu.Rows.Where(r => r.IsStop).Select(r => r.Key)));
        Check("keys find no row", menu.HandleKey(Key.Down) && menu.Rows.All(r => !r.HasRing));
    }

    private static async Task MoreStores()
    {
        using var rig = new MoreRig("more-stores");
        var (menu, lists, tags) = (rig.Menu, rig.Playlists, rig.Tags);
        rig.Show();
        SameList("no playlists yet", menu.Notes, "No playlists yet");
        var none = Drive.Find<TextBlock>(menu).First(t => t.Text == "No playlists yet");
        Check("a line in body, muted, above New playlist…", none.Style == Theme.Style("body") && (none.Foreground as SolidColorBrush)?.Color == Theme.Color("text-muted") && rig.Keys.SequenceEqual(["show", "track", "delay", "new", "tag:0", "tag:1"]));
        Same("New playlist… is a link row", (menu.Row("new")!.Label.Foreground as SolidColorBrush)?.Color, Theme.Color("accent"));

        string serve = lists.Create("Serve")!.Id, best = lists.Create("Best")!.Id;
        lists.Add(serve, rig.Video);
        rig.Window!.UpdateLayout();
        SameList("one row per playlist, in the order of the Playlists tab, then the link", rig.Keys[3..6], "playlist:" + serve, "playlist:" + best, "new");
        Check("no line any more", menu.Notes.Count == 0);
        var row = menu.Row("playlist:" + best)!;
        Check("folder icon 20, 8, name, tick box at the right", Drive.Find<Icon>(row).First() is { Kind: "folder", Size: 20 } icon && icon.TranslatePoint(new Point(0, 0), menu).X == 40
            && row.Label.TranslatePoint(new Point(0, 0), menu).X == 68 && rig.Box(row.Key).TranslatePoint(new Point(20, 0), menu).X == 24 + 320 - 16, row.Label.TranslatePoint(new Point(0, 0), menu).X);
        Check("ticked = the open video is in it", rig.Box("playlist:" + serve).IsChecked && !rig.Box("playlist:" + best).IsChecked);

        row.Use!();
        Check("the whole row ticks: the video is added", lists.Containing(rig.Video).Count == 2 && rig.Box("playlist:" + best).IsChecked && lists.Find(best)!.Videos[0].Duration == TimeSpan.FromSeconds(42));
        menu.Row("playlist:" + serve)!.Use!();
        Check("and unticks: it is taken out", lists.Containing(rig.Video).SequenceEqual([best]) && !rig.Box("playlist:" + serve).IsChecked);
        Same("the menu stays open while things are ticked", rig.Closes, 0);
        foreach (var e in new[] { UIElement.MouseLeftButtonDownEvent, UIElement.MouseLeftButtonUpEvent })
            menu.Row("playlist:" + serve)!.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = e });
        Check("a mouse click anywhere on the row ticks", lists.Containing(rig.Video).Count == 2);
        lists.Remove(best, rig.Video);
        Check("changed in the side menu: the tick follows", !rig.Box("playlist:" + best).IsChecked);
        await Task.Run(() => lists.Create("From another thread"));
        Check("a change from another thread arrives", await Drive.Until(() => menu.Rows.Any(r => r.Label.Text == "From another thread")));

        // Tags.
        SameList("one row per tag that is set up, in tag order", menu.Rows.Where(r => r.Key.StartsWith("tag:")).Select(r => $"{r.Label.Text} {Drive.Find<TagFlag>(r).Single().Color}"), "Tag 1 sandstone", "Tag 2 mint");
        var tag = menu.Row("tag:1")!;
        rig.Window!.UpdateLayout(); // the change from the other thread made all rows new
        var flag = Drive.Find<TagFlag>(tag).Single();
        Check("flag in a 20 box, 8, name", ((FrameworkElement)flag.Parent).ActualWidth == 20 && ((FrameworkElement)flag.Parent).TranslatePoint(new Point(0, 0), menu).X == 40 && tag.Label.TranslatePoint(new Point(0, 0), menu).X == 68 && flag.ActualWidth == 12);
        tag.Use!();
        Check("the whole row ticks the tag", tags.Has(rig.Video, 1) && rig.Box("tag:1").IsChecked && !rig.Box("tag:0").IsChecked);
        menu.Row("tag:0")!.Use!();
        Check("a video can have several", tags.TagsOf(rig.Video).SequenceEqual([0, 1]));
        menu.Row("tag:1")!.Use!();
        Check("and unticks", tags.TagsOf(rig.Video).SequenceEqual([0]) && !rig.Box("tag:1").IsChecked && rig.Closes == 0);
        tags.Set(rig.Video, 1, true);
        Check("a tag given in the side menu shows here", rig.Box("tag:1").IsChecked);
        menu.Tags = menu.Tags.WithCount(5).WithName(4, "Keep");
        SameList("more tags set up", menu.Rows.Where(r => r.Key.StartsWith("tag:")).Select(r => r.Label.Text), "Tag 1", "Tag 2", "Tag 3", "Tag 4", "Keep");

        menu.Tags = menu.Tags.WithCount(0);
        SameList("no tags set up", menu.Notes, "No tags are set up");
        Check("then the link Set up tags…", menu.Rows[^1] is { Key: "setup" } link && link.Label.Text == "Set up tags…" && (link.Label.Foreground as SolidColorBrush)?.Color == Theme.Color("accent"));
        menu.Row("setup")!.Use!();
        Check("it asks for the settings and closes the menu", rig.SetUps == 1 && rig.Closes == 1);

        // Another video.
        menu.Tags = TagSet.Default.WithCount(2);
        lists.Add(best, rig.Other);
        menu.VideoPath = rig.Other;
        Check("another video opening closes the menu", rig.Closes == 2);
        Check("and the ticks are that video's", rig.Box("playlist:" + best).IsChecked && !rig.Box("playlist:" + serve).IsChecked && !rig.Box("tag:0").IsChecked);
    }

    private static async Task MoreNewPlaylist()
    {
        using var rig = new MoreRig("more-new");
        var (menu, lists) = (rig.Menu, rig.Playlists);
        var home = new Border { Focusable = true, Height = 10 };
        rig.Window = await Drive.HostActive(new StackPanel { Children = { home, menu } }, menu.Width, 700);
        home.Focus();
        lists.Create("Best");

        menu.Row("new")!.Use!();
        var field = menu.NameField!;
        Check("New playlist… turns into the name field, which takes the keyboard at once", field != null && menu.IsNaming && field.Box.IsKeyboardFocused && menu.Row("new") is null);
        rig.Window.UpdateLayout();
        Check("a row 52 high holding a field over the full row width", field!.ActualHeight == 36 && field.Margin == new Thickness(16, 8, 16, 8) && field.ActualWidth == 320 - 32, $"{field.ActualHeight} {field.ActualWidth}");
        Check("placeholder, at most 40 characters", field.Placeholder == "Playlist name" && field.Box.MaxLength == 40);
        Check("the field gets every key: none is the menu's", new[] { Key.Down, Key.Up, Key.Enter, Key.Escape, Key.Left, Key.Home, Key.Space }.All(k => !menu.HandleKey(k)));

        Drive.Key(field.Box, Key.Enter);
        Check("Enter with an empty field: nothing", menu.NameField == field && field.Error is null && lists.Items.Count == 1);
        Drive.Type(field.Box, "   ");
        Drive.Key(field.Box, Key.Enter);
        Check("only spaces: nothing", menu.NameField == field && lists.Items.Count == 1);
        field.Text = "";
        Drive.Type(field.Box, "best");
        Drive.Key(field.Box, Key.Enter);
        rig.Window.UpdateLayout();
        Check("a name that exists is refused", menu.NameField == field && lists.Items.Count == 1 && field.Error == "There is already a playlist with this name." && (field.Back.BorderBrush as SolidColorBrush)?.Color == Theme.Color("danger"));
        Check("the row grows by 22", Math.Abs(field.ActualHeight - (36 + 22)) < 1, field.ActualHeight);
        Drive.Type(field.Box, "!");
        Check("typing clears it", field.Error is null && field.Text == "best!");
        field.Text = "";
        Drive.Type(field.Box, "Slow serves");
        Drive.Key(field.Box, Key.Enter);
        var made = lists.Items[^1];
        Check("Enter with a name: the playlist is created and the video added", lists.Items.Count == 2 && made.Name == "Slow serves" && made.Videos.Single().Path == rig.Video && made.Videos[0].Duration == TimeSpan.FromSeconds(42));
        Check("the new row appears ticked above, the field is New playlist… again", menu.NameField is null && rig.Keys[^4..].SequenceEqual(["playlist:" + made.Id, "new", "tag:0", "tag:1"]) && rig.Box("playlist:" + made.Id).IsChecked, string.Join(",", rig.Keys));
        Check("the keyboard is back where it was", home.IsKeyboardFocused && rig.Closes == 0, Keyboard.FocusedElement);

        menu.Row("new")!.Use!();
        Drive.Type(menu.NameField!.Box, "Given up");
        Drive.Key(menu.NameField.Box, Key.Escape);
        Check("Esc gives up the field; the menu stays open", menu.NameField is null && lists.Items.Count == 2 && rig.Closes == 0 && home.IsKeyboardFocused);
        menu.Row("new")!.Use!();
        Drive.Key(menu.NameField!.Box, Key.Escape);
        Check("Esc on an empty field too", menu.NameField is null && rig.Closes == 0);

        menu.Row("new")!.Use!();
        Drive.Type(menu.NameField!.Box, "Half typed");
        var other = menu.Row("tag:0")!;
        other.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseDownEvent });
        Check("a click elsewhere in the menu gives up the field", menu.NameField is null && lists.Items.Count == 2);
        menu.Row("new")!.Use!();
        home.Focus();
        Drive.Pump();
        Check("so does the keyboard going elsewhere", menu.NameField is null);

        // A very long name.
        menu.Row("new")!.Use!();
        Drive.Type(menu.NameField!.Box, new string('x', 35) + " a very long name that goes on");
        Same("typing stops at 40 characters", menu.NameField.Text.Length, 40);
        Drive.Key(menu.NameField.Box, Key.Enter);
        Check("it is created with 40", lists.Items.Count == 3 && lists.Items[^1].Name.Length == 40);
        rig.Window.UpdateLayout();
        var row = menu.Row("playlist:" + lists.Items[^1].Id)!;
        Check("its row shortens the name with an ellipsis and keeps its tick box", row.Label.TextTrimming == TextTrimming.CharacterEllipsis
            && rig.Box(row.Key).TranslatePoint(new Point(20, 0), menu).X == 24 + 320 - 16 && row.Label.TranslatePoint(new Point(row.Label.ActualWidth, 0), menu).X <= rig.Box(row.Key).TranslatePoint(new Point(0, 0), menu).X - 12);

        menu.Row("new")!.Use!();
        menu.Reset();
        Check("closing the menu gives up the field", menu.NameField is null);
        menu.VideoPath = null;
        menu.Row("new")!.Use?.Invoke();
        Check("no video: no field", menu.NameField is null && !menu.Row("new")!.IsEnabled);
    }

    private static async Task MoreKeys()
    {
        var subtitles = ThreeTracks();
        subtitles.SetOn(true);
        using var rig = new MoreRig("more-keys", subtitles);
        var (menu, lists) = (rig.Menu, rig.Playlists);
        string serve = lists.Create("Serve")!.Id, best = lists.Create("Best")!.Id;
        var home = new Border { Focusable = true, Height = 10 };
        rig.Window = await Drive.HostActive(new StackPanel { Children = { home, menu } }, menu.Width, 700);
        home.Focus();
        string[] all = ["show", "track", "delay", "playlist:" + serve, "playlist:" + best, "new", "tag:0", "tag:1"];
        string Ring() => menu.RingKey ?? "none";
        string Walk(Key key, int times, ModifierKeys modifiers = ModifierKeys.None)
        {
            var seen = new List<string>();
            for (int i = 0; i < times; i++)
            {
                if (!menu.HandleKey(key, modifiers)) seen.Add("not handled");
                seen.Add(Ring());
            }
            return string.Join(" ", seen);
        }

        Check("opened: no ring, and the keyboard stays where it was", Ring() == "none" && menu.Rows.All(r => !r.HasRing) && home.IsKeyboardFocused && !menu.ShowsRing);
        Check("without a ring Enter, Left and Right are not the menu's", !menu.HandleKey(Key.Enter) && !menu.HandleKey(Key.Left) && !menu.HandleKey(Key.Right));
        Same("Down: the first press puts the ring on the first row, then on; titles are skipped; it wraps", Walk(Key.Down, 9), string.Join(" ", all) + " show");
        Check("the ring is drawn on that row only", menu.Row("show")!.HasRing && menu.Rows.Count(r => r.HasRing) == 1 && menu.ShowsRing && home.IsKeyboardFocused);
        Same("Up wraps the other way", Walk(Key.Up, 3), "tag:1 tag:0 new");
        Same("Home and End", Walk(Key.Home, 1) + " " + Walk(Key.End, 1), "show tag:1");
        Same("Tab as Down", Walk(Key.Tab, 2), "show track");
        Same("Shift+Tab as Up", Walk(Key.Tab, 2, ModifierKeys.Shift), "show tag:1");
        menu.Reset();
        Same("Up as the first press: the first row too", Walk(Key.Up, 1), "show");
        menu.Reset();
        Same("Tab as the first press", Walk(Key.Tab, 1), "show");
        Check("other keys and keys with Ctrl are not the menu's", new[] { Key.Space, Key.S, Key.PageDown, Key.F2, Key.Delete }.All(k => !menu.HandleKey(k)) && !menu.HandleKey(Key.Down, ModifierKeys.Control) && Ring() == "show");

        // Enter uses the row with the ring.
        subtitles.Calls.Clear();
        menu.HandleKey(Key.Enter);
        Check("Enter on Show subtitles flips the switch", subtitles.Calls.SequenceEqual(["off"]) && !menu.ShowSwitch.IsOn);
        Same("Delay is disabled now: the ring skips it", Walk(Key.Down, 2), "track playlist:" + serve);
        menu.HandleKey(Key.Home);
        menu.HandleKey(Key.Enter);
        menu.HandleKey(Key.Down);
        menu.HandleKey(Key.Enter);
        Check("Enter on Track opens the list", menu.TracksOpen && Ring() == "track");
        Same("the ring goes through the tracks, skipping the one that cannot be shown", Walk(Key.Down, 3), "track:0 track:2 delay");
        menu.HandleKey(Key.Up);
        subtitles.Calls.Clear();
        menu.HandleKey(Key.Enter);
        Check("Enter chooses the track; the ring is on Track again", !menu.TracksOpen && subtitles.SelectedTrack == 2 && Ring() == "track" && menu.Row("track")!.HasRing);
        menu.HandleKey(Key.Enter);
        menu.HandleKey(Key.Down);
        Check("Esc closes the open track list first", menu.HandleKey(Key.Escape) && !menu.TracksOpen && rig.Closes == 0 && Ring() == "track");
        Check("Esc again closes the menu", menu.HandleKey(Key.Escape) && rig.Closes == 1);

        // Left and Right on Delay.
        menu.HandleKey(Key.Down);
        Same("ring on Delay", Ring(), "delay");
        subtitles.Calls.Clear();
        Check("Right on Delay: plus", menu.HandleKey(Key.Right) && menu.HandleKey(Key.Right) && menu.DelayStepper.Value == "+100 ms");
        Check("Left on Delay: minus", menu.HandleKey(Key.Left) && menu.DelayStepper.Value == "+50 ms" && subtitles.Calls.SequenceEqual(["delay 50", "delay 100", "delay 50"]));
        Check("Enter on Delay does nothing, and is the menu's", menu.HandleKey(Key.Enter) && subtitles.DelayMs == 50);
        menu.HandleKey(Key.Down);
        Check("Left and Right on another row are not the menu's (they may be step keys)", !menu.HandleKey(Key.Left) && !menu.HandleKey(Key.Right) && subtitles.DelayMs == 50);

        // Ticks, the link, the name field.
        menu.HandleKey(Key.Enter);
        Check("Enter ticks a playlist", lists.Containing(rig.Video).SequenceEqual([serve]) && Ring() == "playlist:" + serve && menu.Row("playlist:" + serve)!.HasRing);
        menu.HandleKey(Key.End);
        menu.HandleKey(Key.Enter);
        Check("Enter ticks a tag", rig.Tags.Has(rig.Video, 1) && Ring() == "tag:1" && rig.Closes == 1);
        Walk(Key.Up, 2);
        menu.HandleKey(Key.Enter);
        Check("Enter on New playlist… opens the name field", menu.IsNaming && menu.NameField!.Box.IsKeyboardFocused);
        Check("while it is open the field gets every key", !menu.HandleKey(Key.Down) && !menu.HandleKey(Key.Escape) && menu.IsNaming);
        Drive.Key(menu.NameField!.Box, Key.Escape);
        Check("Esc closes the name field first; the menu stays, the ring is on the link", !menu.IsNaming && rig.Closes == 1 && Ring() == "new" && home.IsKeyboardFocused);

        // The ring survives what changes under it.
        menu.HandleKey(Key.Up);
        lists.Delete(best);
        Check("the row with the ring went away: the first row has it", Ring() == "show" && menu.Row("show")!.HasRing);
        menu.Tags = TagSet.Default.WithCount(0);
        menu.HandleKey(Key.End);
        menu.HandleKey(Key.Enter);
        Check("Enter on Set up tags…", rig.SetUps == 1 && rig.Closes == 2);
        menu.Reset();
        Check("opened again: no ring, list closed", Ring() == "none" && !menu.TracksOpen && menu.Rows.All(r => !r.HasRing));
    }

    private static async Task MorePopupRules()
    {
        var subtitles = ThreeTracks();
        using var rig = new MoreRig("more-popup", subtitles);
        var menu = rig.Menu;
        for (int i = 0; i < 12; i++) rig.Playlists.Create($"Playlist {i + 1}");

        // A window as the main one: a video area above a bar with the More button at its right end.
        var more = new IconButton { Icon = "more", Label = "More", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 40, 12, 0), VerticalAlignment = VerticalAlignment.Top };
        var bar = new Border { Height = 96, Child = more };
        var video = new Border { Focusable = true };
        var pane = new DockPanel();
        DockPanel.SetDock(bar, Dock.Bottom);
        pane.Children.Add(bar);
        pane.Children.Add(video);
        var window = await Drive.HostActive(pane, 900, 700);
        (window.Left, window.Top) = (60, 60); // on the screen: a pop-up is kept on it
        window.UpdateLayout();
        Drive.Pump();
        video.Focus();

        var popup = new MorePopup(menu);
        int opened = 0, closed = 0;
        popup.Opened += (_, _) => opened++;
        popup.Closed += (_, _) => closed++;
        double room = video.ActualHeight - 16;

        menu.VideoPath = null;
        popup.Open(more, bar, room);
        Check("no video: it does not open", !popup.IsOpen && opened == 0);
        menu.VideoPath = rig.Video;
        popup.Open(more, bar, room);
        Check("opens", await Drive.Until(() => popup.IsOpen && opened == 1 && menu.IsVisible));
        await Task.Delay(200);
        Drive.Pump();
        double scale = VisualTreeHelper.GetDpi(window).DpiScaleX;
        var corner = menu.PointToScreen(new Point(menu.ActualWidth - Metrics.ShadowRoom.Right, menu.ActualHeight - Metrics.ShadowRoom.Bottom));
        var button = more.PointToScreen(new Point(more.ActualWidth, 0));
        var barTop = bar.PointToScreen(new Point(0, 0));
        Check("right edge = the More button's right edge", Math.Abs(corner.X - button.X) <= 1.5, $"{corner.X} {button.X}");
        Check("bottom edge 8 above the bar's top edge", Math.Abs(corner.Y - (barTop.Y - 8 * scale)) <= 1.5, $"{corner.Y} {barTop.Y}");
        Check("it lies over the video", menu.PointToScreen(new Point(Metrics.ShadowRoom.Left, Metrics.ShadowRoom.Top)).Y >= video.PointToScreen(new Point(0, 0)).Y);
        Check("as tall as the video area − 16 at most; beyond that the whole panel scrolls", Math.Abs(menu.ActualHeight - 48 - room) < 1 && menu.Scroller.ScrollableHeight > 0, $"{menu.ActualHeight - 48} {room}");
        Check("the keyboard stays on the video", video.IsKeyboardFocused);
        menu.HandleKey(Key.End);
        Drive.Pump();
        Check("the ring's row is scrolled into view", menu.Scroller.VerticalOffset > 0 && menu.RingKey == "tag:1");

        menu.Row("tag:0")!.Use!();
        Drive.Click(menu.ShowSwitch);
        Drive.Click(menu.DelayStepper.Plus);
        menu.Row("track")!.Use!();
        menu.Row("track:2")!.Use!();
        Drive.Pump();
        Check("stays open when a switch, tick box, track or stepper is used", popup.IsOpen && closed == 0 && rig.Tags.Has(rig.Video, 0) && subtitles is { IsOn: true, DelayMs: 50, SelectedTrack: 2 });

        menu.HandleKey(Key.Home);
        menu.Row("new")!.Use!();
        Drive.Pump();
        Check("the name field takes the keyboard inside the pop-up", menu.NameField is { } field && field.Box.IsKeyboardFocused, Keyboard.FocusedElement);
        Drive.PostRaw(GetFocus(), Drive.WmKeyDown, 'Q'); // to the window that has the focus for Windows: the main one
        await Task.Delay(100);
        Drive.Pump();
        Check("a key Windows delivers is typed into it", menu.NameField?.Text == "q", menu.NameField?.Text);
        if (menu.NameField != null) menu.NameField.Text = "";
        if (menu.NameField != null)
        {
            Drive.Type(menu.NameField.Box, "From the pop-up");
            Drive.Key(menu.NameField.Box, Key.Enter);
        }
        Drive.Pump();
        Check("a playlist made there", rig.Playlists.Items[^1].Name == "From the pop-up" && popup.IsOpen && !menu.IsNaming);
        Check("afterwards the keyboard is on the video again", video.IsKeyboardFocused, Keyboard.FocusedElement);

        Check("Esc closes it", menu.HandleKey(Key.Escape) && await Drive.Until(() => !popup.IsOpen && closed == 1));
        Check("opened with the mouse: the More button does not get the focus", !more.IsKeyboardFocused);
        popup.Open(more, bar, room, byKeyboard: true);
        await Drive.Until(() => popup.IsOpen);
        Check("opened again: no ring, at the top, lists closed", menu.RingKey is null && menu.Scroller.VerticalOffset == 0 && !menu.TracksOpen && popup.OpenedByKeyboard);
        menu.HandleKey(Key.Escape);
        Check("opened with the keyboard: Esc puts the ring back on the More button", await Drive.Until(() => closed == 2) && more.IsKeyboardFocused, Keyboard.FocusedElement);
        video.Focus();

        popup.Open(more, bar, room);
        await Drive.Until(() => popup.IsOpen);
        menu.VideoPath = rig.Other;
        Check("another video opening closes it", await Drive.Until(() => !popup.IsOpen && closed == 3));
        popup.Open(more, bar, room);
        await Drive.Until(() => popup.IsOpen);
        popup.Close();
        Check("Close (a step key, the More button again)", await Drive.Until(() => !popup.IsOpen && closed == 4));

        // Clicks.
        static MouseButtonEventArgs Down() => new(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseDownEvent };
        popup.Toggle(more, bar, room);
        Check("a click on More opens it", popup.IsOpen && opened == 5, opened);
        more.RaiseEvent(Down());
        Check("pressing the More button again does not close it by itself", popup.IsOpen);
        popup.Toggle(more, bar, room);
        Check("its click does: More again closes", !popup.IsOpen && closed == 5);
        popup.Toggle(more, bar, room);
        video.RaiseEvent(Down());
        Check("a click anywhere else in the window closes it", !popup.IsOpen && closed == 6);
        video.RaiseEvent(Down());
        Same("closed once", closed, 6);

        // The window loses the focus, moves, changes size.
        popup.Open(more, bar, room);
        var other = Drive.Host(new Border(), 200, 100);
        other.Activate();
        Check("the window losing the focus closes it", await Drive.Until(() => !popup.IsOpen && closed == 7, 2000));
        other.Close();
        window.Activate();
        await Drive.Until(() => window.IsActive, 2000);
        popup.Open(more, bar, room);
        window.Left += 10;
        Check("the window moving closes it", await Drive.Until(() => !popup.IsOpen && closed == 8, 2000));
        popup.Open(more, bar, room);
        window.Width -= 10;
        Check("the window changing size closes it", await Drive.Until(() => !popup.IsOpen && closed == 9, 2000));
        popup.Close();
        window.Close();
    }
}
