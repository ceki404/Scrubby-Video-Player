using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FramePlayer.Ui.Gallery;

/// <summary>One page of the gallery: a base control in all its states. Its height is that of its content.</summary>
internal sealed record Page(string Name, string Title, double Width, Func<FrameworkElement> Build)
{
    /// <summary>The page's content and how high it is at the page's width.</summary>
    public (FrameworkElement Content, double Height) Make()
    {
        var content = Build();
        content.Measure(new Size(Width, double.PositiveInfinity));
        return (content, Math.Ceiling(content.DesiredSize.Height));
    }
}

/// <summary>
/// The pages of the base controls (DESIGN.md section 2). The gallery window shows them to click through, --shots
/// takes a picture of each in the dark and the light theme, and the checks look at the same elements.
/// </summary>
internal static class Pages
{
    public static readonly string[] TextStyles = ["title-lg", "title", "body", "body-strong", "section", "note", "caption", "readout-lg", "readout", "code"];
    public static readonly string[] States = ["rest", "hover", "pressed", "disabled", "focused"];

    public static readonly Page[] All =
    [
        new("b01-buttons", "Buttons", 760, Buttons),
        new("b02-block-rows", "Block and rows", 500, Rows),
        new("b03-switch-tickbox", "Switch and tick box", 500, Switches),
        new("b04-fields", "Text field and search field", 500, Fields),
        new("b05-dropdown", "Drop-down", 500, DropDowns),
        new("b06-slider", "Sliders and progress bar", 500, Sliders),
        new("b07-tabs", "Tabs", 500, TabsPage),
        new("b08-links-tiles-flags", "Links, icon tiles, tag flags, key caps", 500, Small),
        new("b09-accent-picker", "Accent picker", 500, Accents),
        new("b10-notice-tooltip-scroll", "Notice, tooltip, scroll bar", 600, Popups),
        new("b11-menu", "Menu", 500, MenuPage),
        new("b12-stepper-question", "Stepper and question", 500, StepperAndQuestion),
        new("b13-about", "About, put together", 500, About),
        new("b14-type-icons", "Type and icons", 760, TypeAndIcons),
        new("b15-controls-bar", "Controls bar", 880 + 2 * Metrics.Space5, PagesBar.Build),
    ];

    // ---- helpers ----

    /// <summary>A line of text; "note", "section" and "caption" in "text-muted" unless a colour is given.</summary>
    public static TextBlock Text(string text, string style = "note", string? color = null)
    {
        var block = new TextBlock { Text = text, Style = Theme.Style(style), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        block.SetResourceReference(TextBlock.ForegroundProperty, color ?? (style is "note" or "section" or "caption" ? "text-muted" : "text"));
        return block;
    }

    public static StackPanel Page(params UIElement[] parts)
    {
        var page = new StackPanel { Margin = new Thickness(Metrics.Space5) };
        foreach (var part in parts) page.Children.Add(part);
        return page;
    }

    public static StackPanel Line(double gap, params UIElement[] parts)
    {
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, Metrics.Space3) };
        foreach (var part in parts)
        {
            if (part is FrameworkElement element && line.Children.Count > 0) element.Margin = new Thickness(gap + element.Margin.Left, element.Margin.Top, element.Margin.Right, element.Margin.Bottom);
            line.Children.Add(part);
        }
        return line;
    }

    /// <summary>Looks up the control's style and template although it is not in a window yet.</summary>
    public static T Ready<T>(T control) where T : Control
    {
        control.BeginInit();
        control.EndInit();
        control.ApplyTemplate();
        return control;
    }

    public static void Hot(FrameworkElement element) => Drive.Find<StateFill>(element).First().IsHot = true;
    public static void Down(FrameworkElement element) => Drive.Find<StateFill>(element).First().IsDown = true;

    /// <summary>Puts a control into one of States. The focus ring, which WPF adds only in a window, is laid over by hand.</summary>
    public static FrameworkElement In(Control control, string state)
    {
        control.IsEnabled = state != "disabled";
        Ready(control);
        if (state == "hover") Hot(control);
        if (state == "pressed") Down(control);
        var cell = new Grid { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Children = { control } };
        if (state == "focused") cell.Children.Add(new Control { Style = control.FocusVisualStyle, IsHitTestVisible = false, Focusable = false });
        return cell;
    }

    private static Border Gap(double height = Metrics.Space5) => new() { Height = height };

    // ---- pages ----

    private static UIElement Heading(string text) => new StackPanel { Children = { Text(text, "section"), Gap(Metrics.Space2) } };

    private static Grid Cell(FrameworkElement content, double width) => new() { Width = width, Children = { content } };

    private static FrameworkElement Buttons()
    {
        var page = Page();
        foreach (var (style, label) in new[] { ("button-primary", "Primary"), ("button", "Plain"), ("button-quiet", "Quiet"), ("button-danger", "Danger"), ("button-small", "Small"), ("button-small-quiet", "Small quiet") })
        {
            var line = Line(Metrics.Space3);
            foreach (string state in States)
                line.Children.Add(Cell(In(new KitButton { Content = state == "rest" ? label : state, Style = Theme.Style(style) }, state), 132));
            page.Children.Add(line);
        }
        page.Children.Add(Heading("With an icon before the label and a key cap after it; tinted for the bar preview"));
        page.Children.Add(Line(Metrics.Space3,
            Ready(new KitButton { Content = "Open video…", Icon = "open", KeyCap = ["Ctrl", "O"], Style = Theme.Style("button-primary") }),
            Ready(new KitButton { Content = "Choose…", Icon = "folder" }),
            Ready(new KitButton { Content = "Removed", Tint = ButtonTint.Danger, Style = Theme.Style("button-quiet") }),
            Ready(new KitButton { Content = "Added", Tint = ButtonTint.Success, Style = Theme.Style("button-quiet") })));
        page.Children.Add(Heading("Icon button, 32: the five states, then on (accent), liked, would be removed, would be added"));
        var icons = Line(Metrics.Space3);
        foreach (string state in States) icons.Children.Add(Cell(In(new IconButton { Icon = "camera" }, state), 44));
        icons.Children.Add(Cell(In(new IconButton { Icon = "loop-range", IsOn = true }, "rest"), 44));
        var heart = new IconButton { Icon = "heart", IsIconFilled = true };
        heart.SetResourceReference(Control.ForegroundProperty, "like");
        icons.Children.Add(Cell(In(heart, "rest"), 44));
        icons.Children.Add(Cell(In(new IconButton { Icon = "rotate", Tint = ButtonTint.Danger }, "rest"), 44));
        icons.Children.Add(Cell(In(new IconButton { Icon = "save-clip", Tint = ButtonTint.Success }, "rest"), 44));
        page.Children.Add(icons);
        page.Children.Add(Heading("Compact icon button, 28; round reset button, on a block"));
        var compact = Line(Metrics.Space3);
        foreach (string state in States) compact.Children.Add(Cell(In(new IconButton { Icon = "clear", Style = Theme.Style("icon-button-compact") }, state), 44));
        page.Children.Add(compact);
        var round = Line(Metrics.Space3);
        foreach (string state in States) round.Children.Add(Cell(In(new RoundButton { Label = "Reset to A" }, state), 44));
        var panel = new Border { Padding = new Thickness(Metrics.Space4, Metrics.Space3, Metrics.Space4, 0), CornerRadius = Metrics.RadiusLg, Child = round, HorizontalAlignment = HorizontalAlignment.Left };
        panel.SetResourceReference(Border.BackgroundProperty, "block");
        Surface.SetOn(panel, SurfaceKind.Block);
        page.Children.Add(panel);
        return page;
    }

    public static Block RowsBlock()
    {
        var hovered = Ready(new Row { Title = "Under the pointer", ShowsChevron = true, IsClickable = true });
        Hot(hovered);
        var pressed = Ready(new Row { Title = "Pressed", ShowsChevron = true, IsClickable = true });
        Down(pressed);
        return new Block
        {
            Title = "Rows of every kind", Note = "A note below the block says what the settings above do, in one or two sentences.",
            Rows =
            {
                new Row { Title = "Plain" },
                new Row { Title = "Version", Value = "1.0.0" },
                new Row { Title = "This monitor", Value = "HDR is on" },
                new Row { Title = "Opens a page", Value = "Sandstone", ShowsChevron = true, IsClickable = true },
                hovered,
                pressed,
                new Row { Title = "Show seconds left", Trailing = new Switch { IsOn = true } },
                new Row { Title = "Remember the volume", Subtitle = "A second line, in note style.", Trailing = new Switch() },
                Formats(),
                new Row { Title = "Save folder", Trailing = Pair(new KitButton { Content = "Show", Style = Theme.Style("button-quiet") }, new KitButton { Content = "Choose…", Margin = new Thickness(Metrics.Space3, 0, 0, 0) }) },
                new Row { Title = "Tag name", Trailing = new TextField { Text = "Slow motion", Width = 180 } },
                new Row { Title = "Number of tags", Trailing = new Stepper { Value = "3", ValueWidth = 28 } },
                new Row { Title = "Sandstone", Trailing = new TickBox { IsChecked = true } },
                new Row { Title = "Mint", Trailing = new TickBox() },
                new Row { Title = "Cannot be used", Value = "Off", IsEnabled = false },
                new Row { Title = "Control bar setup…", Tone = RowTone.Accent, IsClickable = true },
                new Row { Title = "Remove all tags", Tone = RowTone.Danger, IsClickable = true },
            },
        };
    }

    private static StackPanel Pair(params UIElement[] parts)
    {
        var pair = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var part in parts) pair.Children.Add(part);
        return pair;
    }

    public static DropDown Formats() => new()
    {
        Title = "Picture format",
        Items = [new DropDownItem("PNG, 8-bit", "sdr8"), new DropDownItem("PNG, 16-bit", "sdr16"), new DropDownItem("HDR PNG", "hdr")],
        SelectedIndex = 0,
    };

    private static FrameworkElement Rows() => Page(
        RowsBlock(),
        Gap(),
        new Block
        {
            Title = "With icon tiles: the section list of Settings",
            Rows =
            {
                new Row { Icon = "tile-playback", Tile = "sand", Title = "Playback", ShowsChevron = true, IsClickable = true },
                new Row { Icon = "tile-appearance", Tile = "lavender", Title = "Appearance", ShowsChevron = true, IsClickable = true },
                new Row { Icon = "tile-performance", Tile = "rose", Title = "Performance", ShowsChevron = true, IsClickable = true },
                new Row { Icon = "tile-saving", Tile = "sage", Title = "Saving", ShowsChevron = true, IsClickable = true },
                new Row { Icon = "tile-keys", Tile = "sky", Title = "Keyboard shortcuts", ShowsChevron = true, IsClickable = true },
                new Row { Icon = "tile-about", Tile = "honey", Title = "About", ShowsChevron = true, IsClickable = true },
            },
        },
        Gap(),
        new Block
        {
            Title = "Dense, with an error, a note and an outside link", IsDense = true,
            Error = "This folder can't be found.",
            Note = "Dense rows are 36 high: the lists of the side menu.",
            Link = new Link { Kind = LinkKind.External, Text = "Open folder" },
            Rows =
            {
                new Row { Icon = "film", Title = "4K120HDR.MOV", Value = "0:42", IsClickable = true },
                new Row { Icon = "film", Title = "IMG_6457.MOV", Value = "12:07", IsClickable = true },
                new Row { Icon = "film", Title = "A very long file name of the kind that editing programs like to make.mp4", Value = "1:02:14", IsClickable = true },
            },
        });

    private static FrameworkElement Switches()
    {
        var mid = new Switch();
        mid.SetValue(Switch.PositionProperty, 0.5);
        var ticks = Line(Metrics.Space5);
        foreach (var (on, state) in new[] { (false, "rest"), (true, "rest"), (false, "disabled"), (true, "disabled") })
            ticks.Children.Add(In(new TickBox { IsChecked = on, Margin = new Thickness(0, 0, Metrics.Space3, 0) }, state));
        var hovered = Ready(new TickBox());
        hovered.ApplyTemplate();
        ticks.Children.Add(hovered);
        return Page(
            Heading("Switch: off, on, half way, disabled off, disabled on, focused"),
            Line(Metrics.Space5, new Switch(), new Switch { IsOn = true }, mid, new Switch { IsEnabled = false }, new Switch { IsOn = true, IsEnabled = false }, In(new Switch { IsOn = true }, "focused")),
            Gap(),
            Heading("Tick box: off, on, disabled off, disabled on; then in rows, which carry the click and the ring"),
            ticks,
            new Block { Rows = { new Row { Title = "Sandstone", Trailing = new TickBox { IsChecked = true } }, new Row { Title = "Mint", Trailing = new TickBox() } } });
    }

    private static FrameworkElement Fields()
    {
        var focused = new TextField { Label = "Being typed in: the ring", Text = "Holiday" };
        var ring = new Border { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(12), Margin = new Thickness(-4), IsHitTestVisible = false };
        ring.SetResourceReference(Border.BorderBrushProperty, "focus");
        focused.Field.Children.Add(ring);
        var search = new SearchField { Placeholder = "Search settings", Text = "frame" };
        return Page(
            new TextField { Placeholder = "Placeholder" }, Gap(Metrics.Space4),
            new TextField { Label = "Playlist name", Text = "Slow motion" }, Gap(Metrics.Space4),
            focused, Gap(Metrics.Space4),
            new TextField { Label = "An exact value, in readout style", Text = "m02s14f037", IsExact = true }, Gap(Metrics.Space4),
            new TextField { Label = "A refused entry", Text = "s14f75", Error = "Second 14 has frames 000 to 059." }, Gap(Metrics.Space4),
            new TextField { Label = "Disabled", Text = "Slow motion", IsEnabled = false }, Gap(),
            Heading("Search field: empty, with text"),
            new SearchField { Placeholder = "Search settings" }, Gap(Metrics.Space3),
            search);
    }

    public static IReadOnlyList<DropDownItem> ThemeItems => [new DropDownItem("Dark", ThemeKind.Dark), new DropDownItem("Light", ThemeKind.Light)];

    private static FrameworkElement DropDowns()
    {
        var list = new StackPanel { MinWidth = Metrics.DropDownMinWidth };
        var items = Formats().Items;
        for (int i = 0; i < items.Count; i++) list.Children.Add(new DropDown.ListRow(items[i], i, i == 0) { IsHighlighted = i == 1 });
        var hovered = Ready(Formats());
        Hot(hovered);
        var disabled = Formats();
        disabled.IsEnabled = false;
        return Page(
            new Block { Title = "A row: at rest, under the pointer, disabled, nothing chosen", Rows = { new DropDown { Title = "Theme", Items = ThemeItems, SelectedIndex = 0 }, hovered, disabled, new DropDown { Title = "Empty" } } },
            Gap(),
            Heading("The open list: a menu under the row, the current value ticked, the row under the pointer or the keyboard filled"),
            new PopupFrame { Padding = new Thickness(0, Metrics.MenuPadding, 0, Metrics.MenuPadding), Content = list, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-Metrics.ShadowRoom.Left, -Metrics.ShadowRoom.Top + 8, 0, 0) });
    }

    private static FrameworkElement Sliders()
    {
        FrameworkElement Labelled(string label, FrameworkElement slider) => new StackPanel { Margin = new Thickness(0, 0, 0, Metrics.Space3), Children = { Text(label), slider } };
        var timeline = new TimelineBar { FrameCount = 6000, Value = 1800 };
        var volume = new VolumeSlider { Value = 0.6, HorizontalAlignment = HorizontalAlignment.Left };
        return Page(
            Labelled("Plain", new Slider { Value = 30 }),
            Labelled("With a safe limit: inside the safe zone", new Slider { Minimum = 1, Maximum = 16, Step = 0.25, SafeMaximum = 8, Value = 4.25 }),
            Labelled("With a safe limit: past it", new Slider { Minimum = 1, Maximum = 16, Step = 0.25, SafeMaximum = 8, Value = 12 }),
            Labelled("Disabled", new Slider { Value = 60, SafeMaximum = 80, IsEnabled = false }),
            Labelled("Volume: 88 wide, 12 thumb", volume),
            Labelled("Timeline: lozenge thumb", timeline),
            Labelled("Progress bar: nothing, a third, all", new ProgressLine()),
            new ProgressLine { Value = 1.0 / 3, Margin = new Thickness(0, 0, 0, Metrics.Space3) },
            new ProgressLine { Value = 1 });
    }

    public static Tabs LikedTabs()
    {
        var tabs = new Tabs();
        tabs.AddTab("Liked", new Block { Rows = { new Row { Title = "4K120HDR.MOV", Value = "0:42" }, new Row { Title = "Beach walk.mov", Value = "1:02:14" } } }.RowsPanelOnly());
        tabs.AddTab("Playlists", new Block { Rows = { new Row { Title = "Slow motion", Value = "12 videos", ShowsChevron = true, IsClickable = true } } }.RowsPanelOnly());
        return tabs;
    }

    /// <summary>The rows of a block without its panel: for inside a pane that is "block" already.</summary>
    private static StackPanel RowsPanelOnly(this Block block)
    {
        var rows = new StackPanel();
        foreach (UIElement row in block.Rows.Cast<UIElement>().ToList())
        {
            block.Rows.Remove(row);
            rows.Children.Add(row);
        }
        return rows;
    }

    private static FrameworkElement TabsPage()
    {
        var two = LikedTabs();
        foreach (var button in two.TabButtons) Ready(button);
        Hot(two.TabButtons[1]);
        var second = LikedTabs();
        second.SelectedIndex = 1;
        return Page(Heading("The first tab chosen, the second under the pointer"), two, Gap(), Heading("The second chosen: the panel's top-left corner is round again"), second);
    }

    private static FrameworkElement Small()
    {
        var tiles = Line(Metrics.Space3);
        string[] icons = ["tile-playback", "tile-saving", "tile-keys", "tile-appearance", "tile-performance", "tile-about"];
        for (int i = 0; i < Theme.TileNames.Count; i++) tiles.Children.Add(new IconTile { Icon = icons[i], Color = Theme.TileNames[i], Margin = new Thickness(0, 0, Metrics.Space3, 0) });
        var flags = Line(2);
        foreach (string color in Theme.TagColors) flags.Children.Add(new TagFlag { Color = color, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 2, 0) });
        var hovered = new Link { Kind = LinkKind.External, Text = "github.com/ceki404", Url = "https://github.com/ceki404" };
        hovered.TextElement.TextDecorations = TextDecorations.Underline;
        var sentence = Line(0, Text("Change them in ", "body"), new Link { Text = "Keyboard shortcuts" }, Text(".", "body"));
        return Page(
            Heading("A link that leaves the app: note size, an arrow after it; the second under the pointer, the third with the ring"),
            Line(Metrics.Space5, new Link { Kind = LinkKind.External, Text = "Open folder" }, hovered, In(new Link { Kind = LinkKind.External, Text = "Open folder" }, "focused")),
            Heading("A link inside a sentence stays in the app: no arrow"),
            sentence,
            Heading("A link that is a row stays in the app too"),
            new Block { Rows = { new Row { Title = "Control bar setup…", Tone = RowTone.Accent, IsClickable = true } } },
            Gap(Metrics.Space3),
            Heading("Icon tiles"), tiles,
            Heading("Tag flags: the eight tag colours, 12 x 12, 2 apart"), flags,
            Heading("Key caps"),
            Line(Metrics.Space3, new KeyCaps { Caps = ["Ctrl", "O"] }, new KeyCaps { Caps = ["Space"] }, new KeyCaps { Caps = ["Left"] }, new KeyCaps { Caps = ["Ctrl", "Shift", "Page Down"] }, new KeyCaps { Caps = ["\\"] }));
    }

    private static FrameworkElement Accents() => Page(
        new Block { Title = "Theme", Rows = { new Row { Title = "Accent colour", Value = Theme.AccentLabel(Theme.Accent) }, new AccentPicker { Selected = Theme.Accent } } },
        Gap(),
        new Block { Title = "Disabled", Rows = { new AccentPicker { Selected = "sky", IsEnabled = false } } });

    private static FrameworkElement Popups()
    {
        NoticeView InBar(Notice notice)
        {
            var view = new NoticeView { Margin = new Thickness(0, 0, 0, Metrics.Space2) };
            view.Show(notice);
            return view;
        }
        PopupFrame Floating(Notice notice)
        {
            var view = new NoticeView { IsPanel = false, MinHeight = 28, HorizontalAlignment = HorizontalAlignment.Stretch };
            view.Show(notice);
            return new PopupFrame { Padding = new Thickness(Metrics.Space4, Metrics.Space2, Metrics.Space4, Metrics.Space2), Content = view, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-Metrics.ShadowRoom.Left, -12, 0, -20) };
        }
        PopupFrame Tooltip(FrameworkElement owner) =>
            new() { CornerRadius = Metrics.RadiusMd, Padding = new Thickness(10, 6, 10, 6), Content = Tip.Content(owner), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-Metrics.ShadowRoom.Left, -12, 0, -20) };
        var bar = Shots.Bar(_ => { });
        var rows = new StackPanel();
        for (int i = 1; i <= 12; i++) rows.Children.Add(new Row { Title = $"Row {i}" });
        var scroller = new ThinScrollViewer { Height = 110, Content = rows };
        scroller.Loaded += (_, _) => scroller.ScrollToVerticalOffset(120);
        return Page(
            Heading("Notice in a window: in the title slot of the top bar, 32 high on block"),
            InBar(new Notice("Saved", "check-circle", ButtonText: "Show", Detail: "IMG_4821_m02s14f037.png")),
            InBar(Ui.Notice.SaveFailed("the save folder can't be found", () => { })),
            InBar(Ui.Notice.LeaveFullscreen("H")),
            Heading("Notice in fullscreen: its own small window, always dark"),
            Floating(new Notice("Saved", "check-circle", ButtonText: "Show", Detail: "IMG_4821_m02s14f037.png")),
            Heading("Tooltips, with the action's key"),
            Tooltip(bar.SaveFrameButton), Tooltip(bar.Volume.Slider), Tooltip(new TopBar { SideMenuAvailable = false }.SideMenuButton),
            Gap(Metrics.Space3),
            Heading("Scroll bar: a thumb only, shown while the pointer is over the list or it scrolls"),
            new Block { Rows = { scroller }, HorizontalAlignment = HorizontalAlignment.Left, Width = 440 });
    }

    /// <summary>The parts a menu can have: a right-click menu of tags, then the parts of the "…" menu.</summary>
    public static ContextMenu ExampleMenu(Action<string>? log = null)
    {
        void Log(string what) => log?.Invoke(what);
        return Menus.Menu(
            Menus.Item("Show in File Explorer", () => Log("explorer")),
            Menus.Item("Rename…", () => Log("rename")),
            Menus.Separator(),
            Menus.Tick("Slow motion", true, on => Log($"slow {on}"), flag: "sandstone"),
            Menus.Tick("To cut", false, on => Log($"cut {on}"), flag: "mint"),
            Menus.Separator(),
            Menus.Title("Subtitles"),
            Menus.Switch("Show subtitles", true, on => Log($"subtitles {on}")),
            Menus.Custom(new Stepper { Value = "+150 ms", HorizontalAlignment = HorizontalAlignment.Right }),
            Menus.Separator(),
            Menus.Danger("Remove from playlist", () => Log("remove")));
    }

    private static FrameworkElement MenuPage()
    {
        // The real menu is a pop-up; here its parts stand in the same frame, to be seen without opening it.
        var menu = ExampleMenu();
        var parts = new StackPanel { MinWidth = Metrics.MenuMinWidth, MaxWidth = Metrics.MenuMaxWidth };
        foreach (Control item in menu.Items.Cast<Control>().ToList())
        {
            menu.Items.Remove(item);
            if (item is Separator and not MenuTitle) item.Style = (Style)Application.Current.FindResource(MenuItem.SeparatorStyleKey);
            parts.Children.Add(item);
        }
        ((MenuItem)parts.Children[1]).IsEnabled = false;
        var open = new KitButton { Content = "Open the real menu", HorizontalAlignment = HorizontalAlignment.Left };
        open.Click += (_, _) =>
        {
            var real = ExampleMenu();
            real.PlacementTarget = open;
            real.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            real.HorizontalOffset = -Metrics.ShadowRoom.Left;
            real.VerticalOffset = -Metrics.ShadowRoom.Top + Metrics.Space1;
            real.IsOpen = true;
        };
        return Page(open, new PopupFrame { Padding = new Thickness(0, Metrics.MenuPadding, 0, Metrics.MenuPadding), Content = parts, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-Metrics.ShadowRoom.Left, -8, 0, 0) });
    }

    private static FrameworkElement StepperAndQuestion()
    {
        var host = new Grid { Height = 300, Margin = new Thickness(-Metrics.Space5, 0, -Metrics.Space5, -Metrics.Space5) };
        host.Children.Add(new Border { Padding = new Thickness(Metrics.Space5), Child = new Block { Title = "Behind the question", Rows = { new Row { Title = "Next frame", Trailing = new KeyCaps { Caps = ["D"] } }, new Row { Title = "Previous frame", Trailing = new KeyCaps { Caps = ["A"] } } } } });
        var question = Question.Ask(host, "Save your changes?", "You changed 2 keyboard shortcuts and have not saved them.", "Save", "Discard", _ => { });
        Motion.FinishAll();
        question.Opacity = 1;
        return Page(
            Heading("Stepper: the value in a box of fixed width; at its lower limit; in a row, which takes the ring"),
            Line(Metrics.Space5, new Stepper { Value = "+150 ms" }, new Stepper { Value = "0 ms" }, new Stepper { Value = "1", ValueWidth = 28, CanStepDown = false }),
            new Block { Rows = { new Row { Title = "Delay", Trailing = new Stepper { Value = "−50 ms" } }, new Row { Title = "Number of tags", Trailing = new Stepper { Value = "8", ValueWidth = 28, CanStepUp = false } } } },
            Gap(),
            Heading("Question: inside its window, over a scrim"),
            host);
    }

    private static FrameworkElement About() => Page(
        new Block
        {
            Rows =
            {
                new Row { Title = "Scrubby", Value = "1.0.0" },
                new Row { Title = "Made by", Value = "ceki404" },
                new Row { Title = "Keyboard shortcuts…", Tone = RowTone.Accent, IsClickable = true },
            },
            Link = new Link { Kind = LinkKind.External, Text = "github.com/ceki404", Url = "https://github.com/ceki404" },
        },
        Gap(),
        new ProseBlock
        {
            Title = "Why I made this",
            Paragraphs =
            [
                "I wanted a player that steps through a video one frame at a time without ever waiting, forward and backward.",
                "Everything else in it is there to get to the right frame quickly and to save it exactly as it is.",
            ],
            Note = "A prose block: paragraphs of body text, 8 apart.",
        });

    private static FrameworkElement TypeAndIcons()
    {
        var page = Page();
        foreach (string style in TextStyles)
            page.Children.Add(new TextBlock { Text = $"{style}  Hamburgefonstiv 0123456789 m02s14f037 −2:37 3× 42 %", Style = Theme.Style(style), Margin = new Thickness(0, 0, 0, Metrics.Space2) });
        var icons = new WrapPanel { Margin = new Thickness(0, Metrics.Space3, 0, 0) };
        foreach (string icon in Checks.IconNames)
        {
            var cell = new StackPanel { Width = 100, Margin = new Thickness(0, Metrics.Space2, 0, 0) };
            cell.Children.Add(new Icon { Kind = icon, HorizontalAlignment = HorizontalAlignment.Center });
            var name = Text(icon, "caption");
            name.HorizontalAlignment = HorizontalAlignment.Center;
            cell.Children.Add(name);
            icons.Children.Add(cell);
        }
        page.Children.Add(icons);
        return page;
    }
}
