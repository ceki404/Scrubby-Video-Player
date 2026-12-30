using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FramePlayer.Core;

namespace FramePlayer.Ui.Gallery;

/// <summary>The settings window of DESIGN.md section 6: shell, search, Playback, Appearance, Saving, About, keyboard, timing.</summary>
internal static partial class Checks
{
    private static async Task SettingsChecks()
    {
        await Part("Settings: window and section list", SettingsShell);
        await Part("Settings: search", SettingsSearch);
        await Part("Settings: Playback", SettingsPlayback);
        await Part("Settings: Appearance and tags", SettingsAppearance);
        await Part("Settings: Control bar setup", SettingsBarSetup);
        await Part("Settings: Performance", SettingsPerformance);
        await Part("Settings: Saving", SettingsSaving);
        await Part("Settings: Keyboard shortcuts", SettingsKeys);
        await Part("Settings: leaving with unsaved keys", SettingsLeave);
        await Part("Settings: About", () => Do(SettingsAbout));
        await Part("Settings: keyboard only", SettingsKeyboardOnly);
        await Part("Settings: themes, scaling and timing", SettingsLooksAndTiming);
    }

    // ---- helpers ----

    private static SettingsDemo OpenSettings(string name, FakePerformance? pc = null, Action<SettingsStore>? before = null)
    {
        var store = SettingsDemo.NewStore(Path.Combine(_temp, "settings-" + name));
        before?.Invoke(store);
        var demo = SettingsDemo.Open(store, new KeyBindings(store), pc);
        demo.Window.Activate();
        Drive.Pump();
        return demo;
    }

    private static void CloseSettings(SettingsDemo demo)
    {
        demo.Window.CloseNow();
        Drive.Pump();
        demo.Settings.Dispose();
    }

    private static T SectionOf<T>(SettingsDemo demo, SettingsSection section) where T : SectionView
    {
        if (demo.Window.Section != section || demo.Window.IsBarSetupOpen) demo.Window.Open(section);
        Drive.Pump();
        return (T)demo.Window.View(section);
    }

    /// <summary>The blocks of a section as "title: row, row / note".</summary>
    private static IEnumerable<Block> BlocksOf(Panel view) => view.Children.OfType<Block>();

    private static string RowTitles(Block block) => string.Join(", ", block.Rows.OfType<Row>().Where(r => r.Visibility == Visibility.Visible).Select(r => r.Title));

    private static Point At(FrameworkElement element, Visual root) => element.TranslatePoint(new Point(0, 0), (UIElement)root);

    /// <summary>Chooses an item of a drop-down with the keyboard: Enter opens, Down moves, Enter chooses.</summary>
    private static void ChooseByKeys(DropDown box, int index)
    {
        box.Focus();
        Drive.Key(box, Key.Enter);
        Drive.Key(box, Key.Home);
        for (int i = 0; i < index; i++) Drive.Key(box, Key.Down);
        Drive.Key(box, Key.Enter);
        Drive.Pump();
    }

    private static string? Token(Brush? brush) => brush is SolidColorBrush b
        ? new[] { "text", "text-muted", "text-disabled", "danger", "accent", "success", "block-hover", "field", "border", "block", "bg" }.FirstOrDefault(t => Theme.Color(t) == b.Color)
        : null;

    // ---- shell ----

    private static async Task SettingsShell()
    {
        var demo = OpenSettings("shell");
        var window = demo.Window;
        var root = (FrameworkElement)window.Content;
        Same("title", window.Title, "Scrubby settings");
        Check("not resizable, not in the taskbar", window.ResizeMode == ResizeMode.NoResize && !window.ShowInTaskbar);
        Same("content width", root.ActualWidth, 752.0);
        if (SystemParameters.WorkArea.Height >= 780) Same("content height", root.ActualHeight, 720.0);
        Paints("fill bg", window.Background, "bg");

        var heading = Drive.Find<TextBlock>(root).First(t => t.Text == "Settings");
        Same("header: Settings in title-lg", heading.Style, Theme.Style("title-lg"));
        Same("header: 16 in from the column's edge", At(heading, root).X, 40.0);
        Check("header: centred in its 40 row", Math.Abs(At(heading, root).Y + heading.ActualHeight / 2 - 44) <= 1, At(heading, root).Y);
        Same("search field: 440 wide", window.Search.ActualWidth, 440.0);
        Same("search field: in the right column", At(window.Search, root).X, 288.0);
        Same("search field: placeholder", window.Search.Placeholder, "Search");

        // Section list.
        SameList("section list", window.SectionRows.Select(r => $"{r.Title}/{r.Tile}/{r.Icon}"),
            "Playback/sand/tile-playback", "Appearance/lavender/tile-appearance", "Performance/rose/tile-performance",
            "Saving/sage/tile-saving", "Keyboard shortcuts/sky/tile-keys", "About/honey/tile-about");
        var list = window.SectionRows[0];
        Same("section list: at the left, under the header", At(list, root), new Point(24, 88));
        Same("section list: 240 wide", list.ActualWidth, 240.0);
        Check("section list: icon tiles", window.SectionRows.All(r => Drive.Find<IconTile>(r).Count() == 1));
        Check("section list: opens-a-page rows", window.SectionRows.All(r => r.ShowsChevron && r.IsClickable));
        Same("starts on Playback", window.Section, SettingsSection.Playback);

        window.Open(SettingsSection.About);
        foreach (var row in window.SectionRows)
        {
            window.ScrollArea.ScrollToEnd();
            Drive.Click(row);
            Same($"{row.Title}: click opens it", window.Section, row.Section);
            Same($"{row.Title}: title", window.ShownTitle, row.Title);
            Same($"{row.Title}: remembered", demo.Settings.Current.LastSettingsSection, row.Section);
            Same($"{row.Title}: scrolled to its top", window.ScrollArea.VerticalOffset, 0.0);
            SameList($"{row.Title}: only its row looks chosen", window.SectionRows.Where(r => r.IsChosen).Select(r => r.Title), row.Title);
            Same($"{row.Title}: label in body-strong", row.TitleElement.Style, Theme.Style("body-strong"));
            Paints($"{row.Title}: fill block-hover", Drive.Find<StateFill>(row).First().Background, "block-hover");
            SameList($"{row.Title}: the list is one Tab stop", window.SectionRows.Where(r => r.IsTabStop).Select(r => r.Title), row.Title);

            var title = Drive.Find<TextBlock>(window.ScrollArea).First(t => t.Text == row.Title && t.Style == Theme.Style("title"));
            Same($"{row.Title}: name 16 in", At(title, root).X, 304.0);
            var view = window.View(row.Section);
            Same($"{row.Title}: groups 16 under the name", At(view, root).Y - (At(title, root).Y + title.ActualHeight), 16.0);
            var blocks = BlocksOf(view).Where(b => b.IsVisible).ToList();
            Check($"{row.Title}: groups 24 apart", blocks.Zip(blocks.Skip(1)).All(p => Math.Abs(At(p.Second, view).Y - (At(p.First, view).Y + p.First.ActualHeight) - 24) < 0.01));
            Check($"{row.Title}: blocks 440 wide", blocks.All(b => b.ActualWidth == 440));
        }
        Same("unchosen rows: label in body", window.SectionRows[0].TitleElement.Style, Theme.Style("body"));
        Check("unchosen rows: no fill", Drive.Find<StateFill>(window.SectionRows[0]).First().Background is null or SolidColorBrush { Color.A: 0 });

        // Up and Down move and open at once.
        Drive.Key(window.SectionRows[5], Key.Up);
        Same("Up opens the section above", window.Section, SettingsSection.KeyboardShortcuts);
        Drive.Key(window.SectionRows[4], Key.Down);
        Drive.Key(window.SectionRows[5], Key.Down);
        Same("Down stops at the last one", window.Section, SettingsSection.About);

        // Applies at once, shows changes from outside, follows theme and accent.
        var playback = SectionOf<PlaybackSection>(demo, SettingsSection.Playback);
        demo.Settings.Update(s => s with { SkipBackSeconds = 30, ViewInHdr = false });
        Drive.Pump();
        Same("a change from outside shows", (playback.SkipBack.Value, playback.ViewInHdr.IsOn), ("30 seconds", false));
        bool raised = false;
        await Task.Run(() => demo.Settings.Update(s => s with { SkipBackSeconds = 45 }));
        await Drive.Until(() => raised = playback.SkipBack.Value == "45 seconds", 2000);
        Check("a change from another thread shows", raised, playback.SkipBack.Value);
        demo.Settings.Update(s => s with { Theme = AppTheme.Light, Accent = Accent.Sky });
        Same("theme and accent follow the settings live", (Theme.Current, Theme.Accent), (ThemeKind.Light, "sky"));
        Drive.Pump();
        Same("the window is repainted", Drive.Pixel(Drive.Photo(window, 752, 100, 1), 4, 4), Name(Theme.Color("bg")));
        demo.Settings.Update(s => s with { Theme = AppTheme.Dark, Accent = Accent.Sandstone });
        Same("and back", (Theme.Current, Theme.Accent), (ThemeKind.Dark, Theme.DefaultAccent));

        // Ctrl+F and Esc.
        Drive.HoldCtrl(true);
        Drive.Key(window.SectionRows[0], Key.F);
        Drive.HoldCtrl(false);
        Same("Ctrl+F: the search field has the caret", FocusManager.GetFocusedElement(window), window.Search.Box);
        window.Search.Text = "skip";
        Drive.Key(window.Search.Box, Key.Escape);
        Check("Esc: first clears the search text", window.Search.Text == "" && window.IsVisible);
        window.OpenBarSetup();
        Drive.Pump();
        Drive.Key(window.BarPage.Toggle(BarPart.PanAndZoom), Key.Escape);
        Check("Esc: then goes back from Control bar setup", !window.IsBarSetupOpen && window.IsVisible && window.Section == SettingsSection.Appearance);
        Drive.Key(window.SectionRows[1], Key.Escape);
        Check("Esc: then closes the window", !window.IsVisible);
        demo.Settings.Flush();

        // The last section is shown again.
        var again = SettingsDemo.Open(demo.Settings, demo.Keys);
        Same("opens on the section it was left on", (again.Window.Section, again.Window.ShownTitle), (SettingsSection.Appearance, "Appearance"));
        Check("Control bar setup is not reopened", !again.Window.IsBarSetupOpen);
        CloseSettings(again);
    }

    // ---- search ----

    private static async Task SettingsSearch()
    {
        var demo = OpenSettings("search");
        var window = demo.Window;
        string Results() => string.Join(" | ", Drive.Find<Block>(window.ScrollArea).Where(b => b.IsVisible)
            .Select(b => $"{b.Title}: {string.Join(", ", b.Rows.OfType<Row>().Select(r => $"{r.Title} = {r.Value}"))}"));
        string Counts() => string.Join(",", window.SectionRows.Select(r => r.Value ?? "-"));

        window.Search.Text = "hdr";
        Drive.Pump();
        Same("heading", window.ShownTitle, "Results");
        Same("results: one block per section, label and current value",
            Results(), $"Playback: View in HDR = On | Saving: Save frames as = Standard, HDR pictures folder = {demo.Settings.Current.HdrFolder}");
        Check("results: opens-a-page rows", window.ResultRows.All(r => r.Row.ShowsChevron && r.Row.IsClickable));
        Same("section list: match counts", Counts(), "1,-,-,2,-,-");
        Check("section list: no row looks chosen", !window.SectionRows.Any(r => r.IsChosen));
        Same("showing results is not leaving the section", window.Section, SettingsSection.Playback);

        window.Search.Text = "  CRUB ";
        Drive.Pump();
        Same("any capitals, anywhere in a word",
            Results(), "Appearance: Frame scrubbing = On | Keyboard shortcuts: 3× scrub = Ctrl+A, Ctrl+D | About: About Scrubby = Version 1.1.0");
        window.Search.Text = "folder clips";
        Same("every word must fit", Results(), $"Saving: Clips folder = {demo.Settings.Current.ClipsFolder}");
        window.Search.Text = "space";
        Same("a shortcut by the name of its key", Results(), "Saving: Workspaces = Off | Keyboard shortcuts: Play or pause = Space");
        window.Search.Text = "bar";
        Same("values of Appearance lines", Results(), "Playback: Control bar setup = 3 of 4 on | Appearance: Control bar size = 100\u00A0%, Read-outs follow the control bar size = On, Control bar setup = 3 of 4 on");
        window.Search.Text = "tag";
        Same("a line without a value", Results(), "Appearance: Number of tags = 4, Tag names and colours = ");
        window.Search.Text = "buffer";
        Same("values of Performance lines", Results(), "Appearance: Frame scrubbing = On | Performance: Buffer size = 4\u00A0GB");
        window.Search.Text = "gpu";
        Same("the card's name", Results(), "Performance: Graphics card = NVIDIA GeForce RTX 3080");

        window.Search.Text = "pan xylophone";
        Drive.Pump();
        Same("nothing found", window.NothingFound, "No setting matches “pan xylophone”.");
        var none = Drive.Find<TextBlock>(window.ScrollArea).First(t => t.Text.StartsWith("No setting"));
        Check("nothing found: body, text-muted, 16 in", none.Style == Theme.Style("body") && Token(none.Foreground) == "text-muted" && At(none, window.ScrollArea).X == 16);
        Same("nothing found: no counts", Counts(), "-,-,-,-,-,-");

        // Keys between the field and the results.
        window.Search.Text = "skip";
        Drive.Pump();
        Drive.Key(window.Search.Box, Key.Down);
        Same("Down in the field: the first result", FocusManager.GetFocusedElement(window), window.ResultRows[0].Row);
        Drive.Key(window.ResultRows[0].Row, Key.Up);
        Same("Up from the first result: the field", FocusManager.GetFocusedElement(window), window.Search.Box);

        // Clicking a section clears the search and opens it.
        Drive.Click(window.SectionRows[3]);
        Check("a click on a section clears the search and opens it", window.Search.Text == "" && window.Section == SettingsSection.Saving && window.ShownTitle == "Saving");

        // Every line of the index can be opened from its result.
        foreach (var line in SettingsIndex.All)
        {
            string name = $"{SettingsIndex.Title(line.Section)} / {line.Title}";
            window.Search.Text = line.Title.Replace("×", " ");
            Drive.Pump();
            var result = window.ResultRows.FirstOrDefault(r => r.Line == line).Row;
            if (result is null) { Check($"{name}: found by its title", false); continue; }
            Drive.Click(result);
            await Dispatcher.Yield(DispatcherPriority.ContextIdle);
            Drive.Pump();
            Check($"{name}: opens its section", window.Section == line.Section && window.IsBarSetupOpen == (line.BarPart != null), $"{window.Section} {window.IsBarSetupOpen}");
            Same($"{name}: the search text is cleared", window.Search.Text, "");
            if (window.Revealed is not { } target) { Check($"{name}: the ring is on its control", false); continue; }
            Check($"{name}: the ring is on its control", window.ShowsOwnRing || target.IsKeyboardFocusWithin, target.GetType().Name);
            string kind = target switch { Switch => "switch", DropDown => "drop-down", KeyField => "key field", Slider => "slider", TextBox => "text box", Row { IsClickable: false } => "line", KitButton => "button", _ => "line" };
            string wanted = line.Id switch
            {
                SettingId.SkipBack or SettingId.SkipForward or SettingId.Theme or SettingId.TimelineLabel or SettingId.SaveMode or SettingId.StandardDepth => "drop-down",
                SettingId.SubtitlesByDefault or SettingId.SmartReset or SettingId.ViewInHdr => "switch",
                SettingId.FrameScrubbing or SettingId.FrameStamp or SettingId.PanAndZoom or SettingId.ClipOptions or SettingId.ReadoutsFollowBar or SettingId.Workspaces => "switch",
                SettingId.Accent or SettingId.BarSetup or SettingId.BarSetupLink or SettingId.BufferTest or SettingId.PicturesFolder or SettingId.HdrFolder or SettingId.ClipsFolder => "button",
                SettingId.TagList => "text box",
                SettingId.BufferSize or SettingId.TextSize or SettingId.BarSize => "slider",
                SettingId.Shortcut => "key field",
                _ => "line",
            };
            Same($"{name}: the kind of control", kind, wanted);
            if (line.BarPart is null)
            {
                double top = At(target, window.ScrollArea).Y;
                Check($"{name}: scrolled into view", top >= 0 && top + Math.Min(target.ActualHeight, 300) <= window.ScrollArea.ViewportHeight + 0.5, top);
            }
        }
        Drive.Click(window.SectionRows[0]);
        Check("the ring goes with the next click", window.Revealed is null && !window.ShowsOwnRing);

        // From Control bar setup: results, then back to the page.
        window.OpenBarSetup();
        window.Search.Text = "theme";
        Drive.Pump();
        Check("search from Control bar setup shows results and the section list", window.ShownTitle == "Results" && window.SectionRows[0].IsVisible && !window.BarPage.IsVisible);
        window.Search.Clear();
        Drive.Pump();
        Check("cleared: back on Control bar setup", window.IsBarSetupOpen && window.BarPage.IsVisible && window.ShownTitle == "Control bar setup");
        CloseSettings(demo);
    }

    // ---- Playback ----

    private static async Task SettingsPlayback()
    {
        var demo = OpenSettings("playback");
        var view = SectionOf<PlaybackSection>(demo, SettingsSection.Playback);
        var blocks = BlocksOf(view).ToList();
        SameList("blocks and lines", blocks.Select(b => $"{b.Title}: {RowTitles(b)}"),
            "Skipping: Skip back, Skip forward, Control bar setup", "Subtitles: Show subtitles when a video has them", "Resetting the view: Smart reset", "HDR: View in HDR, This monitor");
        SameList("notes", blocks.Select(b => b.Note ?? ""),
            "How far the skip keys jump. A playing video keeps playing.",
            "Subtitles come from the video file or from a subtitle file with the same name next to it. You can switch them for each video in the … menu.",
            "With this on, pressing a reset key a second time brings the previous view back, as long as you did not move the picture in between.",
            "HDR videos are shown in HDR when the monitor is in HDR mode. With this off, they are shown in standard colours.");
        foreach (var box in new[] { view.SkipBack, view.SkipForward })
            SameList($"{box.Title}: choices", box.Items.Select(i => i.Text), "3 seconds", "5 seconds", "10 seconds", "15 seconds", "30 seconds", "45 seconds", "60 seconds");
        Same("defaults", (view.SkipBack.Value, view.SkipForward.Value, view.Subtitles.IsOn, view.SmartReset.IsOn, view.ViewInHdr.IsOn), ("10 seconds", "10 seconds", false, false, true));
        Check("switch rows carry a switch", blocks.Skip(1).All(b => b.Rows.OfType<Row>().First().Trailing is Switch));

        ChooseByKeys(view.SkipBack, 0);
        ChooseByKeys(view.SkipForward, 6);
        Same("the drop-downs write the skips", (demo.Settings.Current.SkipBackSeconds, demo.Settings.Current.SkipForwardSeconds), (3, 60));
        Drive.Click(view.Subtitles);
        Drive.Click(view.SmartReset);
        Drive.Click(view.ViewInHdr);
        var s = demo.Settings.Current;
        Same("the switches write their settings", (s.SubtitlesByDefault, s.SmartReset, s.ViewInHdr), (true, true, false));
        demo.Settings.Update(x => x with { SubtitlesByDefault = false, SmartReset = false, ViewInHdr = true, SkipBackSeconds = 15 });
        Same("changes from outside show", (view.Subtitles.IsOn, view.SmartReset.IsOn, view.ViewInHdr.IsOn, view.SkipBack.Value), (false, false, true, "15 seconds"));

        Same("bar row: the same as in Appearance", (view.BarSetup.Value, view.BarSetup.ShowsChevron, view.BarSetup.IsClickable), ("3 of 4 on", true, true));
        Drive.Click(view.BarSetup);
        Check("bar row: a click opens Control bar setup", demo.Window.IsBarSetupOpen && demo.Window.ShownTitle == "Control bar setup");
        view = SectionOf<PlaybackSection>(demo, SettingsSection.Playback);

        Same("this monitor: HDR is on", view.MonitorText, "HDR is on");
        demo.Window.MonitorHdr = MonitorHdr.Off;
        Same("this monitor: HDR is off", view.MonitorText, "HDR is off");
        demo.Window.MonitorHdr = MonitorHdr.None;
        Same("this monitor: No HDR", view.MonitorText, "No HDR");
        CloseSettings(demo);
        await Task.CompletedTask;
    }

    // ---- Appearance and tags ----

    private static async Task SettingsAppearance()
    {
        var demo = OpenSettings("appearance");
        var window = demo.Window;
        var view = SectionOf<AppearanceSection>(demo, SettingsSection.Appearance);
        var blocks = BlocksOf(view).ToList();
        SameList("blocks and lines", blocks.Select(b => $"{b.Title}: {RowTitles(b)}"), "Theme: Theme, Accent colour", "Sizes: Read-outs follow the control bar size", "Controls bar: Control bar setup, Timeline label", "Tags: Number of tags");
        SameList("notes", blocks.Select(b => b.Note ?? ""), "The video area stays black in both themes.", AppearanceSection.SizesNote, AppearanceSection.BarNote,
            "Tags mark videos in the lists with a small coloured flag. Lowering the number hides the higher tags and keeps their marks.");
        SameList("theme choices", view.ThemeChoice.Items.Select(i => i.Text), "Dark", "Light");

        ChooseByKeys(view.ThemeChoice, 1);
        Same("theme: stored and applied at once", (demo.Settings.Current.Theme, Theme.Current), (AppTheme.Light, ThemeKind.Light));
        ChooseByKeys(view.ThemeChoice, 0);
        Same("theme: and back", (demo.Settings.Current.Theme, Theme.Current), (AppTheme.Dark, ThemeKind.Dark));

        // Swatches.
        var swatches = view.Swatches.Swatches.ToList();
        Same("swatches: one per accent, 8 in a line", (swatches.Count, swatches.Count(x => At(x, view.Swatches).Y == 0)), (Theme.AccentNames.Count, 8));
        Near("swatches: 40.5 square", swatches[0].ActualWidth, 40.5, 0.5); // whole pixels at 125 %
        Same("swatches: under the accent row in the Theme block", blocks[0].Rows.IndexOf(view.Swatches), 2);
        foreach (var swatch in swatches)
        {
            Drive.Click(swatch);
            Same($"accent {swatch.Accent}: stored, applied, named", (demo.Settings.Current.Accent.ToString().ToLowerInvariant(), Theme.Accent, view.AccentName),
                (swatch.Accent, swatch.Accent, Theme.AccentLabel(swatch.Accent)));
        }
        swatches[^1].Focus();
        Drive.Key(swatches[^1], Key.Left);
        Same("accent: an arrow key chooses the next one at once", Theme.Accent, swatches[^2].Accent);
        demo.Settings.Update(s => s with { Accent = Accent.Sandstone });
        Check("accent: a change from outside shows", swatches[0].IsSelected && view.AccentName == "Sandstone");

        // Control bar setup row.
        Same("bar row: value", view.BarSetup.Value, "3 of 4 on");
        Check("bar row: opens a page", view.BarSetup.ShowsChevron && view.BarSetup.IsClickable);
        demo.Settings.Update(s => s with { Bar = new BarParts(true, true, true, true) });
        Same("bar row: follows the switches", view.BarSetup.Value, "4 of 4 on");
        demo.Settings.Update(s => s with { Bar = BarParts.Default });
        Drive.Click(view.BarSetup);
        Check("bar row: a click opens Control bar setup", window.IsBarSetupOpen && window.ShownTitle == "Control bar setup");
        window.ClosePage();
        Drive.Pump();

        // Timeline label.
        SameList("timeline label: choices", view.TimelineLabel.Items.Select(i => i.Text), "Frame stamp", "Time", "Both");
        Same("timeline label: the frame stamp by default", view.TimelineLabel.Value, "Frame stamp");
        ChooseByKeys(view.TimelineLabel, 2);
        Same("timeline label: stored", demo.Settings.Current.TimelineLabel, TimelineLabel.Both);

        // Tags: the number.
        List<TagRow> Shown() => [.. view.TagRows.Where(r => r.Visibility == Visibility.Visible)];
        TagSet Tags() => demo.Settings.Current.Tags;
        Same("tags: 4 by default", (view.TagCount.Value, Shown().Count), ("4", 4));
        Same("tags: value box 28", view.TagCount.ValueWidth, 28.0);
        SameList("tags: default names", Shown().Select(r => r.NameField.Text), "Tag 1", "Tag 2", "Tag 3", "Tag 4");
        SameList("tags: default colours", Tags().WithCount(8).Active.Select(t => t.Colour.ToString().ToLowerInvariant()), [.. Theme.TagColors]);
        SameList("tags: the flags and buttons show them", Shown().Select(r => $"{r.FlagColour}/{r.ColourButton.ShownColour}"), "sandstone/sandstone", "mint/mint", "sky/sky", "lavender/lavender");
        view.TagRows[3].NameField.Text = "Keep me";
        Same("tags: a name applies as typed", Tags()[3]!.Name, "Keep me");
        for (int i = 0; i < 5; i++) Drive.Click(view.TagCount.Minus);
        Check("tags: down to 0, then the minus is off", Tags().Count == 0 && Shown().Count == 0 && view.TagCount.Value == "0" && !view.TagCount.CanStepDown);
        for (int i = 0; i < 9; i++) Drive.Click(view.TagCount.Plus);
        Check("tags: up to 8, then the plus is off", Tags().Count == 8 && Shown().Count == 8 && view.TagCount.Value == "8" && !view.TagCount.CanStepUp);
        Same("tags: a hidden tag kept its name", view.TagRows[3].NameField.Text, "Keep me");
        Drive.Key(view.TagCountRow, Key.Left);
        Same("tags: Left on the row steps down", Tags().Count, 7);
        demo.Settings.Update(s => s with { Tags = s.Tags.WithCount(4) });
        Same("tags: a change from outside shows", (view.TagCount.Value, Shown().Count), ("4", 4));

        // Tags: names.
        var second = view.TagRows[1];
        Same("names: at most 24 characters", second.NameField.Box.MaxLength, 24);
        Same("names: field 220 wide", second.NameField.ActualWidth, 220.0);
        second.NameField.Text = "Keep me";
        Check("names: two tags may share a name", Tags()[1]!.Name == "Keep me" && Tags()[3]!.Name == "Keep me");
        second.NameField.Box.Focus();
        bool typing = second.NameField.Box.IsKeyboardFocused;
        second.NameField.Text = "";
        Same("names: left empty, the tag goes back to Tag N", Tags()[1]!.Name, "Tag 2");
        if (typing) Same("names: the field stays empty while it is typed in", second.NameField.Text, "");
        view.TagCountRow.Focus();
        Drive.Pump();
        Same("names: the field shows Tag N once it is left", second.NameField.Text, "Tag 2");
        demo.Settings.Update(s => s with { Tags = s.Tags.WithName(0, "From outside") });
        Same("names: a change from outside shows", view.TagRows[0].NameField.Text, "From outside");

        // Tags: colours.
        var button = second.ColourButton;
        Same("colour button: 32 x 32", button.RenderSize, new Size(32, 32));
        Same("colour button: tooltip", Tip.GetText(button), "Change colour");
        Same("tag row: flag box 16 in, field 12 after it", (At(Drive.Find<TagFlag>(second).First(), second).X >= 0, At(second.NameField, second).X), (true, 32.0));
        Drive.Click(button);
        Check("colour list: opens", button.IsOpen);
        var chips = button.Chips.ToList();
        Same("colour list: 8 chips of 32, 4 in a line, 8 apart", (chips.Count, chips[0].Width, Canvas.GetLeft(chips[1]), Canvas.GetTop(chips[4])), (8, 32.0, 40.0, 40.0));
        SameList("colour list: own, used and free", chips.Select(c => c.IsOwn ? "own" : c.CanChoose ? "free" : "used"), "used", "own", "used", "used", "free", "free", "free", "free");
        SameList("colour list: tooltips", chips.Select(c => c.TipText ?? ""), "Used by From outside", "Mint", "Used by Tag 3", "Used by Keep me", "Rose", "Terracotta", "Honey", "Olive");
        Check("colour list: used chips at 30 %", chips.Where(c => !c.CanChoose).All(c => c.Opacity == 0.3) && chips.Where(c => c.CanChoose).All(c => c.Opacity == 1));
        Same("colour list: the ring starts on its own colour", button.Highlighted, TagColour.Mint);
        Drive.Key(button, Key.Left);
        Same("colour list: Left does not step onto a used chip", button.Highlighted, TagColour.Mint);
        Drive.Key(button, Key.Right);
        Same("colour list: Right goes to the next free chip", button.Highlighted, TagColour.Rose);
        Drive.Key(button, Key.Right);
        Drive.Key(button, Key.Up);
        Same("colour list: Up from under the own colour", button.Highlighted, TagColour.Mint);
        Drive.Key(button, Key.Down);
        Same("colour list: Down again", button.Highlighted, TagColour.Terracotta);
        Drive.Key(button, Key.Escape);
        Check("colour list: Esc closes without a change", !button.IsOpen && Tags()[1]!.Colour == TagColour.Mint && window.IsVisible);
        Drive.Click(button);
        Drive.Key(button, Key.Right);
        Drive.Key(button, Key.Enter);
        Check("colour list: Enter chooses and closes", !button.IsOpen && Tags()[1]!.Colour == TagColour.Rose);
        Same("colour: flag and button follow", (second.FlagColour, button.ShownColour), ("rose", "rose"));
        Drive.Click(button);
        button.Choose(button.Chips.First(c => c.Colour == TagColour.Sandstone));
        Check("colour list: a used chip cannot be chosen", button.IsOpen && Tags()[1]!.Colour == TagColour.Rose);
        button.Choose(button.Chips.First(c => c.Colour == TagColour.Olive));
        Check("colour list: a click on a free chip chooses and closes", !button.IsOpen && Tags()[1]!.Colour == TagColour.Olive);
        Check("colours: all eight stay different", Tags().WithCount(8).Active.Select(t => t.Colour).Distinct().Count() == 8);
        CloseSettings(demo);
        await Task.CompletedTask;
    }

    // ---- Saving ----

    private static async Task SettingsSaving()
    {
        var demo = OpenSettings("saving");
        var view = SectionOf<SavingSection>(demo, SettingsSection.Saving);
        var blocks = BlocksOf(view).ToList();
        SameList("blocks", blocks.Select(b => b.Title ?? ""), "Pictures", "Standard pictures", "HDR pictures", "Clips", "Workspaces");
        Same("Pictures: lines", RowTitles(blocks[0]), "Save frames as, Standard colour depth");
        SameList("notes", blocks.Select(b => b.Note ?? "-"),
            "Frames are saved as PNG at full video size, whatever the zoom. A video that is not HDR is always saved as a standard picture.", "-",
            "HDR pictures end in _hdr, so the two kinds are never mixed up.",
            "Clips are saved as HEVC video in an .mp4 file, exact to the frame, with sound and HDR kept.", SavingSection.WorkspacesNote);
        SameList("Save frames as: choices", view.SaveMode.Items.Select(i => i.Text), "Standard", "HDR", "Both");
        SameList("Standard colour depth: choices", view.Depth.Items.Select(i => i.Text), "8-bit", "16-bit");
        Same("defaults", (view.SaveMode.Value, view.Depth.Value), ("Standard", "8-bit"));
        ChooseByKeys(view.SaveMode, 2);
        ChooseByKeys(view.Depth, 1);
        Same("the drop-downs write their settings", (demo.Settings.Current.SaveMode, demo.Settings.Current.StandardDepth), (SaveMode.Both, StandardDepth.Bits16));
        demo.Settings.Update(s => s with { SaveMode = SaveMode.Hdr, StandardDepth = StandardDepth.Bits8 });
        Same("changes from outside show", (view.SaveMode.Value, view.Depth.Value), ("HDR", "8-bit"));

        var s = demo.Settings.Current;
        SameList("folders: the paths", view.Folders.Select(f => f.ShownPath), s.PicturesFolder, s.HdrFolder, s.ClipsFolder);
        foreach (var folder in view.Folders)
        {
            string name = folder.Title!;
            var row = (FrameworkElement)folder.Rows[0];
            var icon = Drive.Find<Icon>(row).First();
            Check($"{name}: folder icon, 20, text-muted", icon.Kind == "folder" && icon.Size == 20 && Token(icon.Foreground) == "text-muted");
            Check($"{name}: path in code, shortened in the middle", folder.PathElement.Style == Theme.Style("code") && !folder.PathElement.AtEnd);
            Same($"{name}: Change…", folder.ChangeButton.Content, "Change…");
            Check($"{name}: outside link Open folder", folder.Link == folder.OpenLink && folder.OpenLink.Text == "Open folder" && folder.OpenLink.Kind == LinkKind.External);

            // Not made yet: no error, the link is off and says why.
            await folder.Checking;
            Same($"{name}: not made yet", (folder.State, folder.Error, folder.OpenLink.IsEnabled, Tip.GetText(folder.OpenLink)),
                (FolderState.NotMadeYet, null, false, "This folder is made when the first file is saved"));
            Same($"{name}: the disabled link is grey", Token(folder.OpenLink.TextElement.Foreground), "text-disabled");

            // Change…: the dialog starts in the current folder; cancelled, nothing changes.
            string before = folder.Path;
            demo.NextFolder = null;
            Drive.Click(folder.ChangeButton);
            Check($"{name}: the dialog starts in the current folder; cancelled, nothing changes", demo.DialogsStartedIn[^1] == before && folder.Path == before);
            string chosen = Path.Combine(_temp, "settings-saving", "Chosen " + name);
            Directory.CreateDirectory(chosen);
            demo.NextFolder = chosen;
            Drive.Click(folder.ChangeButton);
            await folder.Checking;
            Same($"{name}: the new folder applies at once", (folder.Path, folder.ShownPath, folder.State), (chosen, chosen, FolderState.Exists));
            Check($"{name}: the link is on, without a tooltip", folder.OpenLink.IsEnabled && Tip.GetText(folder.OpenLink) is null && Token(folder.OpenLink.TextElement.Foreground) == "accent");
            Drive.Click(folder.OpenLink);
            Same($"{name}: Open folder opens it", demo.ShownFolders[^1], chosen);
        }
        var now = demo.Settings.Current;
        Check("each block writes its own folder", now.PicturesFolder.EndsWith("Chosen Standard pictures") && now.HdrFolder.EndsWith("Chosen HDR pictures") && now.ClipsFolder.EndsWith("Chosen Clips"));

        // A folder that cannot be reached.
        string? letter = "QXYZWVUT".Select(c => c + @":\").FirstOrDefault(d => !Directory.Exists(d));
        if (letter != null)
        {
            string gone = letter + @"Not there\Frames";
            demo.Settings.Update(x => x with { HdrFolder = gone });
            await view.Hdr.Checking;
            Same("unreachable: error sentence, link off", (view.Hdr.State, view.Hdr.Error, view.Hdr.OpenLink.IsEnabled), (FolderState.Unreachable, "This folder can't be found. Choose another one.", false));
            Same("unreachable: path in danger", Token(System.Windows.Documents.TextElement.GetForeground(view.Hdr.PathElement)), "danger");
            Check("unreachable: the other folders are untouched", view.Pictures.Error is null && view.Clips.Error is null);
        }
        // Looked at again when the window gets the focus.
        string late = Path.Combine(_temp, "settings-saving", "Made later");
        demo.Settings.Update(x => x with { HdrFolder = late });
        await view.Hdr.Checking;
        Same("not there yet", (view.Hdr.State, view.Hdr.Error), (FolderState.NotMadeYet, null));
        Same("path back in text", Token(System.Windows.Documents.TextElement.GetForeground(view.Hdr.PathElement)), "text");
        Directory.CreateDirectory(late);
        view.OnWindowActivated();
        await view.Hdr.Checking;
        Same("checked again when the window gets the focus", view.Hdr.State, FolderState.Exists);
        CloseSettings(demo);
    }

    // ---- About ----

    private static void SettingsAbout()
    {
        var demo = OpenSettings("about");
        var view = SectionOf<AboutSection>(demo, SettingsSection.About);
        var blocks = BlocksOf(view).ToList();
        SameList("block titles", blocks.Select(b => b.Title ?? "-"), "About", "Why I made this", "-");
        SameList("About rows", blocks[0].Rows.OfType<Row>().Select(r => $"{r.Title} · {r.Value}"), "Scrubby · Version 1.1.0", "Made by · ceki404", "Coded with AI · Yes", "Uses AI to run · No");
        Same("version from AppInfo", blocks[0].Rows.OfType<Row>().First().Value, "Version " + AppInfo.Version);
        Check("outside link under block 1", blocks[0].Link == view.GitHub && view.GitHub.Text == "ceki404 on GitHub" && view.GitHub.Kind == LinkKind.External && view.GitHub.Url == "https://github.com/ceki404");
        var opened = new List<string>();
        var open = Link.OpenUrl;
        Link.OpenUrl = opened.Add;
        Drive.Click(view.GitHub);
        Link.OpenUrl = open;
        SameList("the link opens GitHub in the browser", opened, "https://github.com/ceki404");
        SameList("prose", blocks.Skip(1).Cast<ProseBlock>().SelectMany(b => b.Paragraphs),
            "I made this app because I needed a tool to pull single frames out of videos. Everything else I tried worked, but it lagged and was awkward to use and set up. This app lets me put as much of my PC's power into it as I like, so it runs as fast as I want.",
            "This app was coded entirely with AI. I am not a software engineer. I made it for my own use, and that is all there is to it. If you have a suggestion or find a bug, please let me know on GitHub. If you would rather not use AI-made apps, feel free to explore software from other makers.");
        var built = view.Children.OfType<TextBlock>().Single();
        Check("built on: caption, text-muted, 16 in", built.Text == "Built on FFmpeg (LGPL) and Roboto (Apache 2.0)." && built.Style == Theme.Style("caption") && Token(built.Foreground) == "text-muted" && built.Margin.Left == 16);
        CloseSettings(demo);
    }

    // ---- keyboard only ----

    private static async Task SettingsKeyboardOnly()
    {
        var demo = OpenSettings("keyboard", before: s => s.Update(x => x with { Tags = x.Tags.WithCount(2) }));
        var window = demo.Window;
        window.Activate();
        Drive.PostKey(window, 0x10);
        await Task.Delay(100);
        window.Search.Box.Focus();
        if (!window.Search.Box.IsKeyboardFocused)
        {
            Check("the settings window can take the keyboard", false, "another window kept it");
            CloseSettings(demo);
            return;
        }

        // One round with Tab from the search field, as far as it goes.
        List<DependencyObject> Round()
        {
            var seen = new List<DependencyObject>();
            window.Search.Box.Focus();
            for (int i = 0; i < 80; i++)
            {
                if (Keyboard.FocusedElement is not DependencyObject at) break;
                if (seen.Contains(at)) break;
                seen.Add(at);
                (at as UIElement)?.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
                if (at is ContentElement content) content.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            }
            return seen;
        }
        void Stops(string name, List<DependencyObject> round, params DependencyObject[] wanted)
        {
            var content = round.Skip(2).ToList();
            Check($"{name}: Tab goes search field, section list, then the content", round.Count >= 2 && round[0] == window.Search.Box && round[1] is SectionRow { IsChosen: true }, round.Count);
            Check($"{name}: every control is a Tab stop, top to bottom", content.SequenceEqual(wanted), string.Join(", ", content.Select(c => (c as FrameworkElement)?.GetType().Name ?? c.GetType().Name)));
        }

        var playback = SectionOf<PlaybackSection>(demo, SettingsSection.Playback);
        Stops("Playback", Round(), playback.SkipBack, playback.SkipForward, playback.BarSetup, playback.Subtitles, playback.SmartReset, playback.ViewInHdr);
        playback.Subtitles.Focus();
        Drive.Press(playback.Subtitles, Key.Space);
        Check("Playback: Space flips the focused switch", demo.Settings.Current.SubtitlesByDefault);

        // The section list: Down opens the next section and keeps the focus in the list.
        window.SectionRows[0].Focus();
        Drive.Key(window.SectionRows[0], Key.Down);
        Check("section list: Down opens Appearance and the focus follows", window.Section == SettingsSection.Appearance && window.SectionRows[1].IsKeyboardFocused);

        var appearance = (AppearanceSection)window.View(SettingsSection.Appearance);
        Stops("Appearance", Round(), appearance.ThemeChoice, appearance.Swatches.Swatches.First(x => x.IsSelected), appearance.TextSize, appearance.BarSize, appearance.ReadoutsFollowBar, appearance.BarSetup, appearance.TimelineLabel, appearance.TagCountRow,
            appearance.TagRows[0].NameField.Box, appearance.TagRows[0].ColourButton, appearance.TagRows[1].NameField.Box, appearance.TagRows[1].ColourButton);
        appearance.TagCountRow.Focus();
        Drive.Key(appearance.TagCountRow, Key.Right);
        Same("Appearance: Right on the tag number steps up", demo.Settings.Current.Tags.Count, 3);
        appearance.TagRows[0].ColourButton.Focus();
        Drive.Press(appearance.TagRows[0].ColourButton, Key.Space);
        Check("Appearance: Space opens the colour list", appearance.TagRows[0].ColourButton.IsOpen);
        Drive.Key(appearance.TagRows[0].ColourButton, Key.Escape);

        // Control bar setup.
        appearance.BarSetup.Focus();
        Drive.Key(appearance.BarSetup, Key.Enter);
        Drive.Pump();
        var page = window.BarPage;
        Check("Control bar setup: Enter on its row opens it, the first switch has the ring", window.IsBarSetupOpen && page.Toggle(BarPart.FrameScrubbing).IsKeyboardFocused, $"{window.IsBarSetupOpen} {Keyboard.FocusedElement}");
        Same("Control bar setup: the ring on a line shows its help text", (page.Hovered, page.HelpText.StartsWith("The step keys")), (BarPart.FrameScrubbing, true));
        var barRound = Round();
        Check("Control bar setup: Tab reaches the back button and the three switches that are on",
            barRound.Skip(1).SequenceEqual([window.BackButton, page.Toggle(BarPart.FrameScrubbing), page.Toggle(BarPart.PanAndZoom), page.Toggle(BarPart.ClipOptions)])
            || barRound.Skip(1).SequenceEqual([window.BackButton, page.Toggle(BarPart.FrameScrubbing), page.Toggle(BarPart.FrameStamp), page.Toggle(BarPart.PanAndZoom), page.Toggle(BarPart.ClipOptions)]),
            string.Join(", ", barRound.Select(c => c.GetType().Name)));
        page.Toggle(BarPart.FrameStamp).Focus();
        Drive.Press(page.Toggle(BarPart.FrameStamp), Key.Space);
        Check("Control bar setup: Space flips the switch with the ring", demo.Settings.Current.Bar.FrameStamp);
        Same("Control bar setup: its line stays the one shown", page.Hovered, BarPart.FrameStamp);
        Drive.Key(page.Toggle(BarPart.FrameStamp), Key.Escape);
        Check("Control bar setup: Esc goes back, the focus is on its row", !window.IsBarSetupOpen && appearance.BarSetup.IsKeyboardFocused);

        var performance = SectionOf<PerformanceSection>(demo, SettingsSection.Performance);
        Stops("Performance", Round(), performance.Slider, performance.RunButton);

        var saving = SectionOf<SavingSection>(demo, SettingsSection.Saving);
        foreach (var folder in saving.Folders) await folder.Checking;
        Stops("Saving", Round(), saving.SaveMode, saving.Depth, saving.Pictures.ChangeButton, saving.Hdr.ChangeButton, saving.Clips.ChangeButton, saving.WorkspacesOn);
        Directory.CreateDirectory(saving.Pictures.Path);
        saving.OnWindowActivated();
        await saving.Pictures.Checking;
        Stops("Saving, a folder that exists", Round(), saving.SaveMode, saving.Depth, saving.Pictures.ChangeButton, saving.Pictures.OpenLink, saving.Hdr.ChangeButton, saving.Clips.ChangeButton, saving.WorkspacesOn);

        var keys = SectionOf<KeysSection>(demo, SettingsSection.KeyboardShortcuts);
        Stops("Keyboard shortcuts", Round(), [.. PlayerActions.All.Select(a => keys.Line(a.Action).Field)]);
        var field = keys.Line(PlayerAction.Mute).Field;
        field.Focus();
        Drive.Key(field, Key.Enter);
        Check("Keyboard shortcuts: Enter on a field starts listening", keys.Line(PlayerAction.Mute).IsListening);
        Drive.Key(field, Key.Tab);
        Check("Keyboard shortcuts: Tab is refused while listening, the focus stays", keys.Status == "This key is reserved." && field.IsKeyboardFocused);
        Drive.Key(field, Key.N);
        Same("Keyboard shortcuts: the next key is taken", keys.Draft[PlayerAction.Mute], new KeyCombo('N'));
        Stops("Keyboard shortcuts with a change: the reset button and the footer follow", Round(),
            [.. PlayerActions.All.SelectMany(a => a.Action == PlayerAction.Mute ? new DependencyObject[] { field, keys.Line(a.Action).ResetButton } : [keys.Line(a.Action).Field]),
             keys.ResetAllButton, keys.DiscardButton, keys.SaveButton]);
        keys.SaveButton.Focus();
        Drive.Key(keys.SaveButton, Key.Enter);
        Same("Keyboard shortcuts: Enter on Save saves", demo.Keys[PlayerAction.Mute], new KeyCombo('N'));

        var about = SectionOf<AboutSection>(demo, SettingsSection.About);
        Stops("About", Round(), about.GitHub);
        CloseSettings(demo);
    }

    // ---- themes, scaling, timing ----

    private static async Task SettingsLooksAndTiming()
    {
        var demo = OpenSettings("looks");
        var window = demo.Window;
        var root = (FrameworkElement)window.Content;
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            demo.Settings.Update(s => s with { Theme = theme });
            foreach (var section in Enum.GetValues<SettingsSection>())
            {
                window.Open(section);
                Drive.Pump();
                var picture = Drive.Photo(window, root.ActualWidth, root.ActualHeight, 1);
                Same($"{theme}: {section} stands on bg", Drive.Pixel(picture, 3, 3), Name(Theme.Color("bg")));
                Same($"{theme}: {section}: its first block is filled with block", Drive.Pixel(picture, 300, (int)At(BlocksOf(window.View(section)).First().RowsPanel, root).Y + 4), Name(Theme.Color("block")));
                int marks = 0;
                for (int y = 100; y < root.ActualHeight - 30; y += 9)
                    for (int x = 300; x < 720; x += 13)
                        if (Drive.Pixel(picture, x, y) != Name(Theme.Color("bg"))) marks++;
                Check($"{theme}: {section} shows something", marks > 300, marks);
            }
        }
        // Nothing is clipped at 150 %.
        window.Open(SettingsSection.Appearance);
        Drive.Pump();
        window.Content = null;
        var big = Drive.Picture(root, 752, 720, 1.5);
        Same("150 %: stands on bg", Drive.Pixel(big, 4, 4), Name(Theme.Color("bg")));
        foreach (var block in Drive.Find<Block>(root).Where(b => b.IsVisible)) Check("150 %: blocks keep their width", block.ActualWidth is 440 or 240, block.ActualWidth);
        window.Content = root;
        CloseSettings(demo);

        // How long the interface thread is busy in one go: printed, with a loose limit.
        using var store = SettingsDemo.NewStore(Path.Combine(_temp, "settings-timing"));
        var bindings = new KeyBindings(store);
        SettingsWindow? timed = null;
        double opening = await SettingsBlock(() =>
        {
            timed = new SettingsWindow(store, bindings, performance: FakePerformance.Card10()) { PlaceAt = new Point(-20000, -20000), BarPreviewElement = new BarPreviewStandIn() };
            timed.Show();
        });
        Console.WriteLine($"  opening the settings window: the interface thread was busy for at most {opening:0.0} ms in one go");
        Check("opening the window: under 500 ms in one go", opening < 500, opening);
        foreach (var section in Enum.GetValues<SettingsSection>().Skip(1).Append(SettingsSection.Playback))
        {
            double first = await SettingsBlock(() => timed!.Open(section));
            Console.WriteLine($"  switching to {SettingsIndex.Title(section)}{(section == SettingsSection.Playback ? " (seen before)" : ", first time")}: at most {first:0.0} ms in one go");
            Check($"switching to {section}: under 500 ms in one go", first < 500, first);
        }
        double again = await SettingsBlock(() => timed!.Open(SettingsSection.KeyboardShortcuts));
        Console.WriteLine($"  switching to Keyboard shortcuts again: at most {again:0.0} ms in one go");
        double bar = await SettingsBlock(() => timed!.OpenBarSetup());
        Console.WriteLine($"  opening Control bar setup: at most {bar:0.0} ms in one go");
        double search = await SettingsBlock(() => timed!.Search.Text = "s");
        Console.WriteLine($"  typing a letter into the search field (51 results): at most {search:0.0} ms in one go");
        Check("search: under 500 ms in one go", search < 500, search);
        timed!.CloseNow();
    }

    /// <summary>Runs act and waits until the interface has settled: the longest single piece of work it caused, in ms.</summary>
    private static async Task<double> SettingsBlock(Action act)
    {
        double longest = 0;
        var started = new Dictionary<DispatcherOperation, long>(); // one may run inside another
        var dispatcher = Dispatcher.CurrentDispatcher;
        void Started(object? s, DispatcherHookEventArgs e) => started[e.Operation] = Stopwatch.GetTimestamp();
        void Completed(object? s, DispatcherHookEventArgs e)
        {
            if (started.Remove(e.Operation, out long at)) longest = Math.Max(longest, Stopwatch.GetElapsedTime(at).TotalMilliseconds);
        }
        dispatcher.Hooks.OperationStarted += Started;
        dispatcher.Hooks.OperationCompleted += Completed;
        await dispatcher.InvokeAsync(act, DispatcherPriority.Normal);
        await Task.Delay(300);
        dispatcher.Hooks.OperationStarted -= Started;
        dispatcher.Hooks.OperationCompleted -= Completed;
        return longest;
    }

    /// <summary>Every section, the bar setup page and the search results, for "No text or icon without a colour".</summary>
    private static void SettingsColours(Action<string, DependencyObject> look)
    {
        var demo = OpenSettings("colours");
        foreach (var section in Enum.GetValues<SettingsSection>())
        {
            demo.Window.Open(section);
            Drive.Pump();
            look($"settings: {section}", demo.Window);
        }
        demo.Window.OpenBarSetup();
        Drive.Pump();
        look("settings: bar setup", demo.Window);
        demo.Window.Search.Text = "s";
        Drive.Pump();
        look("settings: results", demo.Window);
        CloseSettings(demo);
    }
}
