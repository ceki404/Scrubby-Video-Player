using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FramePlayer.Core;

namespace FramePlayer.Ui.Gallery;

/// <summary>The base controls of DESIGN.md section 2: sizes, colours from tokens, keyboard, state changes.</summary>
internal static partial class Checks
{
    private static string Argb(Color c) => $"#{c.A:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
    private static string Shown(Brush? brush) => brush is SolidColorBrush solid ? Argb(solid.Color) : "none";

    /// <summary>The brush is the token's colour, in the theme that is on now.</summary>
    private static void Paints(string what, Brush? brush, string token) => Same(what, Shown(brush), Argb(Theme.Color(token)));

    /// <summary>Sizes are rounded to whole pixels of the screen: at 125 % that moves them by up to 0.4.</summary>
    private static void Near(string what, double actual, double expected, double within = 0.5) => Check(what, Math.Abs(actual - expected) <= within, $"got '{actual}', expected '{expected}'");

    private static StateFill FillOf(FrameworkElement control) => Drive.Find<StateFill>(control).First();

    private static T Part<T>(FrameworkElement control, string name) where T : FrameworkElement => Drive.Find<T>(control).First(part => part.Name == name);

    /// <summary>What the state fill shows at rest, hot and down, as token names would give it.</summary>
    private static void Ladder(string what, FrameworkElement control, string? rest, string hover, string pressed)
    {
        var fill = FillOf(control);
        Same($"{what}: at rest", Shown(fill.Background), rest is null ? "none" : Argb(Theme.Color(rest)));
        fill.IsHot = true;
        Paints($"{what}: under the pointer", fill.Background, hover);
        fill.IsDown = true;
        Paints($"{what}: pressed", fill.Background, pressed);
        fill.IsDown = fill.IsHot = false;
    }

    private static async Task BlockAndRows()
    {
        var block = Pages.RowsBlock();
        block.Margin = new Thickness(24);
        block.VerticalAlignment = VerticalAlignment.Top;
        var window = await Drive.HostActive(block, 488, 1000);
        var rows = block.Rows.OfType<Row>().ToList();
        Row Named(string title) => rows.First(r => r.Title == title);

        foreach (var theme in BothThemes)
        {
            Theme.Apply(theme, Theme.DefaultAccent);
            Drive.Pump();
            Paints($"{Id(theme)}: the block is on block", block.RowsPanel.Background, "block");
            Paints($"{Id(theme)}: section title is muted", block.TitleElement.Foreground, "text-muted");
            Paints($"{Id(theme)}: note is muted", block.NoteElement.Foreground, "text-muted");
            Paints($"{Id(theme)}: row title", Named("Plain").TitleElement.Foreground, "text");
            Paints($"{Id(theme)}: row value is muted", Named("Version").ValueElement.Foreground, "text-muted");
            Paints($"{Id(theme)}: a status word is muted too, never coloured", Named("This monitor").ValueElement.Foreground, "text-muted");
            Paints($"{Id(theme)}: a link row is accent", Named("Control bar setup…").TitleElement.Foreground, "accent");
            Paints($"{Id(theme)}: a row that removes is danger", Named("Remove all tags").TitleElement.Foreground, "danger");
            Paints($"{Id(theme)}: a disabled row's title", Named("Cannot be used").TitleElement.Foreground, "text-disabled");
            Ladder($"{Id(theme)}: a clickable row in a block", Named("Opens a page"), null, "block-hover", "block-pressed");
        }
        Theme.Apply(ThemeKind.Dark, Theme.DefaultAccent);

        Same("block is 440 wide here", block.RowsPanel.ActualWidth, 440.0);
        Same("its corners are radius-lg", (block.RowsPanel.Clip as RectangleGeometry)?.RadiusX, Metrics.RadiusLg.TopLeft);
        Same("block is never wider than 440", block.MaxWidth, 440.0);
        Same("title style and margin", (block.TitleElement.FontSize, block.TitleElement.Margin), (13.0, new Thickness(16, 0, 16, 8)));
        Same("note margin", block.NoteElement.Margin, new Thickness(16, 8, 16, 0));
        Check("plain rows are 44 high", rows.Where(r => r.Subtitle is null && r.Trailing is not TextField).All(r => r.ActualHeight == Metrics.RowH), string.Join(" ", rows.Select(r => r.ActualHeight)));
        Check("a row with a second line grows", Named("Remember the volume").ActualHeight > Metrics.RowH + 10, Named("Remember the volume").ActualHeight);
        Same("the second line is note style, muted", (Named("Remember the volume").SubtitleElement.FontSize, Shown(Named("Remember the volume").SubtitleElement.Foreground)), (13.0, Argb(Theme.Color("text-muted"))));
        Same("hairlines between rows, none above the first or below the last", block.RowsPanel.LineTops.Count, rows.Count - 1);
        Same("hairlines begin 16 in", block.RowsPanel.LineInset, 16.0);
        var title = Named("Plain").TitleElement;
        Same("row text begins 16 in", title.TranslatePoint(new Point(0, 0), block.RowsPanel).X, 16.0);
        var chevron = Named("Opens a page").ChevronElement;
        Same("the chevron ends 12 from the edge", block.RowsPanel.ActualWidth - chevron.TranslatePoint(new Point(chevron.ActualWidth, 0), block.RowsPanel).X, 12.0);
        Paints("the chevron is muted", chevron.Foreground, "text-muted");

        // Which rows click, and what takes the ring.
        Check("a plain row takes no focus and shows no hover", !Named("Version").Focusable && FillOf(Named("Version")).Visibility == Visibility.Collapsed);
        Check("a row with a switch is not clickable: only the switch is", !Named("Show seconds left").IsClickable && !Named("Show seconds left").Focusable && Named("Show seconds left").Trailing is Switch { Focusable: true });
        var ticked = Named("Sandstone");
        var box = (TickBox)ticked.Trailing!;
        Check("a row with a tick box is clickable; the box is not a stop of its own", ticked.IsClickable && ticked.Focusable && !box.Focusable && !box.IsHitTestVisible);
        int toggled = 0, clicked = 0;
        box.Toggled += (_, _) => toggled++;
        ticked.Click += (_, _) => clicked++;
        Drive.Click(ticked);
        Same("a click on the row flips its tick box", (box.IsChecked, toggled, clicked), (false, 1, 1));
        ticked.Focus();
        Drive.Press(ticked, Key.Space);
        Same("Space on the row flips it back", (box.IsChecked, toggled), (true, 2));
        Drive.Key(ticked, Key.Enter);
        Same("Enter too", (box.IsChecked, toggled), (false, 3));
        Same("the ring of a row is inside it: inset 2, radius 6", RingOf(ticked), (new Thickness(2), 6.0, 2.0));

        var stepped = Named("Number of tags");
        var stepper = (Stepper)stepped.Trailing!;
        var steps = new List<int>();
        stepper.Stepped += (_, direction) => steps.Add(direction);
        Check("a row with a stepper takes the ring but does not click", stepped.Focusable && !stepped.IsClickable && !stepper.Minus.Focusable && !stepper.Plus.Focusable);
        stepped.Focus();
        Drive.Key(stepped, Key.Right);
        Drive.Key(stepped, Key.Left);
        SameList("Left and Right on the row step", steps.Select(s => s.ToString()), "1", "-1");

        var opens = Named("Opens a page");
        int opened = 0;
        opens.Click += (_, _) => opened++;
        opens.Focus();
        Drive.Key(opens, Key.Enter);
        Drive.Press(opens, Key.Space);
        Same("Enter and Space click a clickable row", opened, 2);
        Check("a disabled row cannot be clicked", !Drive.Click(Named("Cannot be used")));
        Same("screen reader: the row's name is its title", new ButtonAutomationPeer(opens).GetName(), "Opens a page");

        // Icons, tiles, dense rows, the parts below a block.
        var tiles = new Block { Rows = { new Row { Icon = "tile-playback", Tile = "sand", Title = "Playback" }, new Row { Icon = "tile-about", Tile = "honey", Title = "About" } } };
        var dense = new Block
        {
            IsDense = true, Error = "This folder can't be found.", Note = "A note.", Link = new Link { Kind = LinkKind.External, Text = "Open folder" },
            Rows = { new Row { Icon = "film", Title = "One" }, new Row { Title = "Two" }, new Row { Title = "Hidden", Visibility = Visibility.Collapsed }, new Row { Title = "Three" } },
        };
        window.Content = new StackPanel { Margin = new Thickness(24), Children = { tiles, dense } };
        Drive.Pump();
        var tile = Drive.Find<IconTile>(tiles).First();
        Same("icon tile: 28, radius 6", (tile.ActualWidth, tile.ActualHeight, tile.CornerRadius.TopLeft), (28.0, 28.0, 6.0));
        var tileIcon = Drive.Find<Icon>(tile).Single();
        Same("icon tile: its icon at 20, filled, in on-tile", (tileIcon.ActualWidth, Icon.ModeOf(tileIcon.Kind!), Shown(tileIcon.Foreground)), (20.0, IconMode.Fill, Argb(Theme.Color("on-tile"))));
        Paints("icon tile: its colour", tile.Background, "tile-sand");
        Same("with tiles the hairline begins after the tile", tiles.RowsPanel.LineInset, 16.0 + 28 + 12);
        Check("dense rows are 36 high", dense.Rows.OfType<Row>().Where(r => r.IsVisible).All(r => r.ActualHeight == Metrics.RowHDense));
        Same("a collapsed row leaves no hairline", dense.RowsPanel.LineTops.Count, 2);
        Same("with a plain icon the hairline begins after it", dense.RowsPanel.LineInset, 16.0 + 20 + 12);
        Paints("the error sentence is danger", dense.ErrorElement.Foreground, "danger");
        double error = dense.ErrorElement.TranslatePoint(new Point(0, 0), dense).Y, note = dense.NoteElement.TranslatePoint(new Point(0, 0), dense).Y, link = dense.Link!.TranslatePoint(new Point(0, 0), dense).Y;
        Check("below the block: the error, then the note, then the outside link", error < note && note < link && error > dense.RowsPanel.ActualHeight, $"{error} {note} {link}");
        dense.Error = null;
        Same("no error: collapsed", dense.ErrorElement.Visibility, Visibility.Collapsed);

        // A control on bg, not in a block, climbs the other ladder.
        var onBg = new Row { Title = "On bg", IsClickable = true };
        window.Content = onBg;
        Drive.Pump();
        Ladder("a clickable row on bg", onBg, null, "block", "block-hover");
        window.Close();
    }

    /// <summary>Margin, corner radius and thickness of the ring a control gets from the keyboard.</summary>
    private static (Thickness Margin, double Radius, double Thickness) RingOf(Control control)
    {
        var ring = new Control { Style = control.FocusVisualStyle };
        ring.ApplyTemplate();
        var shape = Drive.Find<System.Windows.Shapes.Rectangle>(ring).First();
        return (shape.Margin, shape.RadiusX, shape.StrokeThickness);
    }

    private static async Task SwitchesAndButtons()
    {
        var plain = new KitButton { Content = "Plain" };
        var primary = new KitButton { Content = "Primary", Style = Theme.Style("button-primary") };
        var quiet = new KitButton { Content = "Quiet", Style = Theme.Style("button-quiet") };
        var danger = new KitButton { Content = "Remove", Style = Theme.Style("button-danger") };
        var small = new KitButton { Content = "Show", Style = Theme.Style("button-small") };
        var smallQuiet = new KitButton { Content = "Show", Style = Theme.Style("button-small-quiet") };
        var withIcon = new KitButton { Content = "Open video…", Icon = "open", KeyCap = ["Ctrl", "O"], Style = Theme.Style("button-primary") };
        var icon = new IconButton { Icon = "camera", Label = "Save frame" };
        var on = new IconButton { Icon = "loop-range", IsOn = true };
        var compact = new IconButton { Icon = "clear", Style = Theme.Style("icon-button-compact") };
        var removed = new IconButton { Icon = "rotate", Tint = ButtonTint.Danger };
        var added = new IconButton { Icon = "save-clip", Tint = ButtonTint.Success };
        var round = new RoundButton { Label = "Reset to A" };
        var toggle = new Switch();
        var off = new Switch { IsEnabled = false };
        var tick = new TickBox { Content = "Tick" };
        var panel = new WrapPanel { Margin = new Thickness(24) };
        foreach (var control in new FrameworkElement[] { plain, primary, quiet, danger, small, smallQuiet, withIcon, icon, on, compact, removed, added, round, toggle, off, tick })
        {
            control.Margin = new Thickness(0, 0, 12, 12);
            panel.Children.Add(control);
        }
        var window = await Drive.HostActive(panel, 700, 300);

        foreach (var theme in BothThemes)
        {
            Theme.Apply(theme, "sky");
            Drive.Pump();
            string at = Id(theme);
            Ladder($"{at}: plain button on bg", plain, null, "block", "block-hover");
            Paints($"{at}: plain button's edge", Part<Border>(plain, "Edge").BorderBrush, "border");
            Paints($"{at}: plain button's label", Part<TextBlock>(plain, "Label").Foreground, "text");
            Ladder($"{at}: primary button", primary, "accent", "accent-hover", "accent-pressed");
            Paints($"{at}: primary button's label", Part<TextBlock>(primary, "Label").Foreground, "on-accent");
            Same($"{at}: primary button has no edge", Part<Border>(primary, "Edge").BorderThickness.Left, 0.0);
            Ladder($"{at}: quiet button", quiet, null, "block", "block-hover");
            Same($"{at}: quiet button has no edge", Part<Border>(quiet, "Edge").BorderThickness.Left, 0.0);
            Ladder($"{at}: danger button", danger, null, "danger-tint", "danger-tint");
            Paints($"{at}: danger button's label and edge", Part<TextBlock>(danger, "Label").Foreground, "danger");
            Paints($"{at}: danger button's edge", Part<Border>(danger, "Edge").BorderBrush, "danger");
            Ladder($"{at}: icon button on bg", icon, null, "block", "block-hover");
            Paints($"{at}: icon button's icon", Part<Icon>(icon, "PART_Icon").Foreground, "text");
            Paints($"{at}: an icon button that is on has an accent icon", Part<Icon>(on, "PART_Icon").Foreground, "accent");
            Paints($"{at}: would be removed: danger wash", FillOf(removed).Background, "danger-tint");
            Paints($"{at}: would be removed: danger icon", Part<Icon>(removed, "PART_Icon").Foreground, "danger");
            Paints($"{at}: would be added: success wash", FillOf(added).Background, "success-tint");
            Paints($"{at}: would be added: success icon", Part<Icon>(added, "PART_Icon").Foreground, "success");
            Paints($"{at}: round reset button's icon is accent", Part<Icon>(round, "PART_Icon").Foreground, "accent");
            plain.IsEnabled = false;
            Drive.Pump();
            Paints($"{at}: disabled label", Part<TextBlock>(plain, "Label").Foreground, "text-disabled");
            FillOf(plain).IsHot = true;
            Same($"{at}: a disabled button shows no hover", Shown(FillOf(plain).Background), "none");
            FillOf(plain).IsHot = false;
            plain.IsEnabled = true;
        }
        Theme.Apply(ThemeKind.Dark, Theme.DefaultAccent);
        Drive.Pump();

        // Sizes of DESIGN.md 2.6 and 2.7.
        Same("button: 36 high, at least 72 wide", (plain.ActualHeight, plain.ActualWidth >= 72, plain.MinWidth), (36.0, true, 72.0));
        Same("button: radius-md", FillOf(plain).CornerRadius, Metrics.RadiusMd);
        var label = Part<TextBlock>(primary, "Label");
        Same("button: label is body-strong, 16 from the edges", (label.FontSize, label.FontWeight, label.TranslatePoint(new Point(0, 0), primary).X), (15.0, FontWeights.Medium, 16.0));
        Same("small button: 28 high", (small.ActualHeight, smallQuiet.ActualHeight), (28.0, 28.0));
        Same("small button: side padding 8, no least width", (small.Padding.Left, small.Padding.Right, smallQuiet.MinWidth), (8.0, 8.0, 0.0));
        var lead = Part<Icon>(withIcon, "Lead");
        var cap = Part<KeyCaps>(withIcon, "Cap");
        Check("button with icon and key cap: the icon before the label, 8 apart; the cap after it, 8 apart",
            lead.IsVisible && cap.IsVisible && Part<TextBlock>(withIcon, "Label").TranslatePoint(new Point(0, 0), lead).X == 20 + 8
            && cap.TranslatePoint(new Point(0, 0), Part<TextBlock>(withIcon, "Label")).X == Part<TextBlock>(withIcon, "Label").ActualWidth + 8);
        Check("button without them: neither takes room", !Part<Icon>(plain, "Lead").IsVisible && !Part<KeyCaps>(plain, "Cap").IsVisible);
        Same("icon button: 32 x 32 with a 20 icon", (icon.ActualWidth, icon.ActualHeight, Part<Icon>(icon, "PART_Icon").ActualWidth), (32.0, 32.0, 20.0));
        Same("compact icon button: 28 x 28", (compact.ActualWidth, compact.ActualHeight), (28.0, 28.0));
        Same("round reset button: 28 x 28, icon 16", (round.ActualWidth, round.ActualHeight, Part<Icon>(round, "PART_Icon").ActualWidth), (28.0, 28.0, 16.0));
        Same("round reset button: its icon and its name", (round.Icon, new ButtonAutomationPeer(round).GetName()), ("reset", "Reset to A"));
        Same("ring of a button: 2 px, 2 away, radius = the button's + 4", RingOf(plain), (new Thickness(-4), 12.0, 2.0));
        Same("ring of an icon button: the same", RingOf(icon), (new Thickness(-4), 12.0, 2.0));
        Check("ring of a round button: a circle", RingOf(round) is { Radius: >= 18, Thickness: 2 } circle && circle.Margin == new Thickness(-4));

        // Keyboard.
        int clicks = 0;
        plain.Click += (_, _) => clicks++;
        plain.Focus();
        Drive.Key(plain, Key.Enter);
        Drive.Press(plain, Key.Space);
        Same("Enter and Space press a button", clicks, 2);
        Check("a click with the mouse does not move the focus onto a button of the bar kind", icon.Focusable);

        // Switch (2.5).
        Near("switch: 46 wide", toggle.ActualWidth, 46);
        Near("switch: 26 high", toggle.ActualHeight, 26);
        Same("switch: a round ring", RingOf(toggle).Radius >= 13, true);
        int told = 0;
        toggle.Toggled += (_, _) => told++;
        Motion.Override = true;
        Drive.Click(toggle);
        Check("switch: on at once, the knob on its way", toggle.IsOn && told == 1 && toggle.Position < 1, toggle.Position);
        Check("switch: the knob arrives within 120 ms or so", await Drive.Until(() => toggle.Position == 1, 1000));
        Motion.Override = false;
        toggle.Focus();
        Drive.Press(toggle, Key.Space);
        Same("switch: Space turns it off; without animations the knob is there at once", (toggle.IsOn, told, toggle.Position), (false, 2, 0.0));
        Drive.Key(toggle, Key.Enter);
        Same("switch: Enter too", (toggle.IsOn, told), (true, 3));
        toggle.IsOn = false;
        Same("switch: set by code, nothing is reported", told, 3);
        var peer = (IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(toggle).GetPattern(PatternInterface.Toggle);
        peer.Toggle();
        Same("switch: a screen reader can flip it and read it", (toggle.IsOn, peer.ToggleState), (true, ToggleState.On));
        Same("switch: disabled is at 45 %", off.Opacity, 0.45);
        foreach (var theme in BothThemes)
        {
            Theme.Apply(theme, Theme.DefaultAccent);
            toggle.IsOn = false;
            Drive.Pump();
            var picture = Drive.Shot(toggle);
            Same($"{Id(theme)}: switch off is switch-off with a knob at the left", (Drive.Pixel(picture, 34, 13), Drive.Pixel(picture, 13, 13)), (Name(Theme.Color("switch-off")), Name(Theme.Color("knob"))));
            toggle.IsOn = true;
            Drive.Pump();
            picture = Drive.Shot(toggle);
            Same($"{Id(theme)}: switch on is accent with the knob at the right", (Drive.Pixel(picture, 10, 13), Drive.Pixel(picture, 31, 13)), (Name(Theme.Color("accent")), Name(Theme.Color("knob"))));
        }
        Theme.Apply(ThemeKind.Dark, Theme.DefaultAccent);

        // Tick box (2.13).
        var boxEdge = Part<Border>(tick, "Box");
        Same("tick box: 20 x 20, radius-sm, 1.5 outline", (boxEdge.ActualWidth, boxEdge.ActualHeight, boxEdge.CornerRadius, boxEdge.BorderThickness.Left), (20.0, 20.0, Metrics.RadiusSm, 1.5));
        Paints("tick box off: border outline", boxEdge.BorderBrush, "border");
        int ticks = 0;
        tick.Toggled += (_, _) => ticks++;
        Drive.Click(tick);
        Drive.Pump();
        Check("tick box on: accent fill, a tick in on-accent, no outline", tick.IsChecked && ticks == 1 && Shown(boxEdge.Background) == Argb(Theme.Color("accent")) && Part<Icon>(tick, "Tick").IsVisible && boxEdge.BorderThickness.Left == 0,
            $"{Shown(boxEdge.Background)} {boxEdge.BorderThickness.Left}");
        Paints("tick box: the tick", Part<Icon>(tick, "Tick").Foreground, "on-accent");
        Near("tick box: the tick is 14", Part<Icon>(tick, "Tick").ActualWidth, 14);
        tick.Focus();
        Drive.Press(tick, Key.Space);
        Same("tick box: Space", (tick.IsChecked, ticks), (false, 2));
        tick.IsEnabled = false;
        Drive.Pump();
        Same("tick box: disabled is at 45 %", Part<StackPanel>(tick, "Root").Opacity, 0.45);
        Same("tick box: a screen reader sees a check box", UIElementAutomationPeer.CreatePeerForElement(tick).GetAutomationControlType(), AutomationControlType.CheckBox);
        window.Close();

        // Key caps (2.21).
        var caps = new KeyCaps { Caps = ["Ctrl", "O"], HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var capsWindow = Drive.Host(caps, 200, 60);
        var boxes = Drive.Find<Border>(caps).ToList();
        Same("key caps: one box per key", boxes.Count, 2);
        Near("key cap: 22 high", boxes[0].ActualHeight, 22);
        Same("key cap: radius-sm, 1 px edge, 7 to the text", (boxes[0].CornerRadius, boxes[0].BorderThickness.Left, boxes[0].BorderThickness.Left + boxes[0].Padding.Left), (Metrics.RadiusSm, 1.0, 7.0));
        Check("key cap: at least 22 wide", boxes.All(b => b.ActualWidth >= 22), string.Join(" ", boxes.Select(b => b.ActualWidth)));
        Same("key cap: no fill", Shown(boxes[0].Background), "none");
        Paints("key cap: border edge", boxes[0].BorderBrush, "border");
        var capText = Drive.Find<TextBlock>(boxes[0]).First();
        Same("key cap: caption text", (capText.Text, capText.FontSize), ("Ctrl", 12.0));
        Paints("key cap: text colour", capText.Foreground, "text");
        Near("key caps: 4 apart", boxes[1].TranslatePoint(new Point(0, 0), caps).X - boxes[0].ActualWidth, 4);
        capsWindow.Close();
    }

    private static async Task FieldRules()
    {
        var field = new TextField { Label = "Playlist name", Text = "Slow motion" };
        var exact = new TextField { Text = "m02s14f037", IsExact = true, Margin = new Thickness(0, 12, 0, 0) };
        var search = new SearchField { Placeholder = "Search settings", Margin = new Thickness(0, 12, 0, 0) };
        var other = new KitButton { Content = "Other", Margin = new Thickness(0, 12, 0, 0) };
        var window = await Drive.HostActive(new StackPanel { Margin = new Thickness(24), Children = { field, exact, search, other } }, 400, 400);

        foreach (var theme in BothThemes)
        {
            Theme.Apply(theme, Theme.DefaultAccent);
            Drive.Pump();
            Paints($"{Id(theme)}: text field fill", field.Back.Background, "field");
            Paints($"{Id(theme)}: text field edge", field.Back.BorderBrush, "border");
            Paints($"{Id(theme)}: typed text", field.Box.Foreground, "text");
            Paints($"{Id(theme)}: the caret", field.Box.CaretBrush, "text");
            Paints($"{Id(theme)}: selected text is accent-tint", field.Box.SelectionBrush, "accent-tint");
            Paints($"{Id(theme)}: search field fill", search.Back.Background, "block");
        }
        Theme.Apply(ThemeKind.Dark, Theme.DefaultAccent);
        Same("text field: 36 high, radius-md, 1 px edge", (field.Field.ActualHeight, field.Back.CornerRadius, field.Back.BorderThickness.Left), (36.0, Metrics.RadiusMd, 1.0));
        Same("search field: 36 high", search.ActualHeight, 36.0);
        Same("text field: body text", (field.Box.FontSize, field.Box.FontWeight), (15.0, FontWeights.Regular));
        var label = Drive.Find<TextBlock>(field).First(t => t.Text == "Playlist name");
        Same("text field: label is note, muted, 4 above", (label.FontSize, Shown(label.Foreground), label.Margin.Bottom), (13.0, Argb(Theme.Color("text-muted")), 4.0));
        Same("an exact value is in readout style", (((FontFamily)exact.Box.FontFamily).Source == ((FontFamily)Theme.Resource("font-mono")).Source, exact.Box.FontWeight), (true, FontWeights.Medium));
        Same("search field: no edge", search.Back.BorderThickness.Left, 0.0);
        Same("screen reader: the field's name is its label", AutomationProperties.GetName(field.Box), "Playlist name");
        Same("screen reader: the search field's name is its placeholder", AutomationProperties.GetName(search.Box), "Search settings");

        // The ring, also after a click; Enter and Esc.
        Check("no ring without the focus", !field.ShowsRing);
        field.Box.Focus();
        Drive.Pump();
        Check("being typed in: the ring", field.ShowsRing);
        int submitted = 0, cancelled = 0, changed = 0;
        field.Submitted += (_, _) => submitted++;
        field.Cancelled += (_, _) => cancelled++;
        field.TextChanged += (_, _) => changed++;
        Check("Esc with nothing typed is left to the window", !Drive.Key(field.Box, Key.Escape) && cancelled == 0);
        field.Box.Text = "Holiday";
        Check("Enter accepts", Drive.Key(field.Box, Key.Enter) && submitted == 1 && changed == 1);
        field.Box.Text = "Holiday 2";
        Check("Esc gives up: the text of the last Enter is back, all selected", Drive.Key(field.Box, Key.Escape) && cancelled == 1 && field.Text == "Holiday" && field.Box.SelectedText == "Holiday", field.Text);
        field.Error = "A playlist with this name exists.";
        Drive.Pump();
        Paints("a refused entry: danger edge", field.Back.BorderBrush, "danger");
        Check("a refused entry: the sentence below in danger, the ring gone", field.ErrorElement.IsVisible && Shown(field.ErrorElement.Foreground) == Argb(Theme.Color("danger")) && !field.ShowsRing);
        Same("a refused entry is read out", AutomationProperties.GetLiveSetting(field.ErrorElement), AutomationLiveSetting.Polite);
        field.Box.Text = "Holiday 3";
        Check("the next keystroke clears it", field.Error is null && field.ShowsRing && Shown(field.Back.BorderBrush) == Argb(Theme.Color("border")));
        other.Focus();
        Drive.Pump();
        Check("focus gone: no ring", !field.ShowsRing);
        field.IsEnabled = false;
        Same("disabled: 45 %", field.Opacity, 0.45);

        // Search field.
        Check("search: empty shows the placeholder and no clear button", !search.ClearButton.IsVisible);
        search.Box.Focus();
        search.Text = "frame";
        Drive.Pump();
        Check("search: with text the clear button shows", search.ClearButton.IsVisible);
        Same("search: the clear button is compact and named", (search.ClearButton.ActualWidth, search.ClearButton.Label), (28.0, "Clear search"));
        Paints("search: the clear button's icon is muted", search.ClearButton.Foreground, "text-muted");
        Drive.Click(search.ClearButton);
        Check("search: the button clears and the field keeps the focus", search.Text == "" && search.Box.IsKeyboardFocused);
        search.Text = "frame";
        Check("search: Esc clears", Drive.Key(search.Box, Key.Escape) && search.Text == "");
        Check("search: Esc on an empty field is left to the window", !Drive.Key(search.Box, Key.Escape));
        window.Close();
    }

    private static async Task DropDownRules()
    {
        var drop = Pages.Formats();
        var theme = new DropDown { Title = "Theme", Items = Pages.ThemeItems, SelectedValue = ThemeKind.Light };
        var block = new Block { Rows = { drop, theme }, Margin = new Thickness(24), VerticalAlignment = VerticalAlignment.Top };
        var window = await Drive.HostActive(block, 488, 400);

        Same("a drop-down is a row: 44 high, title left", (drop.ActualHeight, drop.Title), (44.0, "Picture format"));
        Same("the value at the right, muted", (drop.Value, Shown(drop.ValueElement.Foreground)), ("PNG, 8-bit", Argb(Theme.Color("text-muted"))));
        Same("with a chevron down", (drop.ChevronElement.Kind, drop.ChevronElement.IsVisible), ("chevron-down", true));
        Same("chosen by value", (theme.SelectedIndex, theme.Value), (1, "Light"));
        Ladder("the row hovers like any row of a block", drop, null, "block-hover", "block-pressed");
        Same("screen reader: a combo box with its value", (UIElementAutomationPeer.CreatePeerForElement(drop).GetAutomationControlType(), ((IValueProvider)UIElementAutomationPeer.CreatePeerForElement(drop).GetPattern(PatternInterface.Value)).Value), (AutomationControlType.ComboBox, "PNG, 8-bit"));

        int changed = 0;
        drop.SelectionChanged += (_, _) => changed++;
        drop.Focus();
        Check("closed: Up and Down do nothing", Drive.Key(drop, Key.Down) && Drive.Key(drop, Key.Up) && !drop.IsOpen && drop.SelectedIndex == 0 && changed == 0);
        Drive.Key(drop, Key.Enter);
        Check("Enter opens the list", drop.IsOpen);
        await Task.Delay(50);
        Drive.Pump();
        var rows = drop.ListRows.ToList();
        Same("the list has the choices", string.Join(", ", rows.Select(r => Drive.Find<TextBlock>(r).First().Text)), "PNG, 8-bit, PNG, 16-bit, HDR PNG");
        Check("the current value is ticked and highlighted", rows[0].IsCurrent && rows[0].IsHighlighted && Drive.Find<Icon>(rows[0]).Any(i => i.Kind == "check" && i.IsVisible) && !Drive.Find<Icon>(rows[1]).Any(i => i.IsVisible));
        Same("list rows are 36 high", rows[0].ActualHeight, 36.0);
        Paints("the highlighted row is popup-hover", rows[0].Shown, "popup-hover");
        Same("the others have no fill", Shown(rows[1].Shown), "none");
        Check("the list is at least 160 wide", drop.PopupContent.ActualWidth - Metrics.ShadowRoom.Left - Metrics.ShadowRoom.Right >= 160, drop.PopupContent.ActualWidth);
        // Where the list goes: sizes in device pixels, the frame's shadow room included.
        double dpi = VisualTreeHelper.GetDpi(drop).DpiScaleX;
        var places = drop.Place(new Size(300 * dpi, 200 * dpi), new Size(440 * dpi, 44 * dpi), default);
        Same("the list's right edge is in line with the row's", places[0].Point.X + (300 - Metrics.ShadowRoom.Right) * dpi, 440 * dpi);
        Same("the list is right under the row", places[0].Point.Y + Metrics.ShadowRoom.Top * dpi, 44 * dpi);
        Same("above when there is no room below", places[1].Point.Y + (200 - Metrics.ShadowRoom.Bottom) * dpi, 0.0);
        Drive.Key(drop, Key.Down);
        Drive.Key(drop, Key.Down);
        Same("Down moves the highlight", drop.HighlightedIndex, 2);
        Drive.Key(drop, Key.Down);
        Same("and wraps", drop.HighlightedIndex, 0);
        Drive.Key(drop, Key.Up);
        Same("Up wraps too", drop.HighlightedIndex, 2);
        Drive.Key(drop, Key.Home);
        Drive.Key(drop, Key.Down);
        Check("nothing is chosen yet", drop.SelectedIndex == 0 && changed == 0 && drop.HighlightedIndex == 1);
        Drive.Key(drop, Key.Enter);
        Same("Enter chooses and closes", (drop.IsOpen, drop.SelectedIndex, drop.Value, drop.SelectedValue, changed), (false, 1, "PNG, 16-bit", (object)"sdr16", 1));
        Check("the focus is still on the row", drop.IsKeyboardFocused);
        Drive.Press(drop, Key.Space);
        Check("Space opens", drop.IsOpen);
        Drive.Key(drop, Key.End);
        Drive.Key(drop, Key.Escape);
        Same("Esc closes without choosing", (drop.IsOpen, drop.SelectedIndex, changed), (false, 1, 1));
        Drive.Click(drop);
        Check("a click opens", drop.IsOpen);
        Drive.Key(drop, Key.Enter);
        Same("Enter on the current value just closes", (drop.IsOpen, changed), (false, 1));
        drop.SelectedIndex = 2;
        Same("set by code: shown, not reported", (drop.Value, changed), ("HDR PNG", 1));
        drop.IsOpen = true;
        drop.IsEnabled = false;
        Drive.Pump();
        Paints("disabled: the title is text-disabled", drop.TitleElement.Foreground, "text-disabled");
        drop.IsOpen = false;
        window.Close();
    }

    private static void SliderRules()
    {
        var slider = new Slider { Minimum = 1, Maximum = 16, Step = 0.25, SafeMaximum = 8, Value = 4.25, Width = 200 };
        var window = Drive.Host(new Border { Padding = new Thickness(24), Child = slider }, 300, 100);
        Same("slider: 20 high", slider.ActualHeight, Metrics.SliderHeight);
        Check("inside the safe zone: neutral fill, white thumb", !slider.IsPastSafe && slider.FillToken == "text-muted" && slider.ThumbToken == "text");
        Check("the safe limit has a tick between the ends", slider.MarkX is > 0 and < 200, slider.MarkX);
        foreach (var theme in BothThemes)
        {
            Theme.Apply(theme, Theme.DefaultAccent);
            slider.Value = 4.25;
            Drive.Pump();
            var picture = Drive.Shot(slider);
            int thumb = (int)slider.ThumbX, mark = (int)slider.MarkX!.Value;
            Same($"{Id(theme)}: track before the thumb is text-muted", Drive.Pixel(picture, thumb / 2, 10), Name(Theme.Color("text-muted")));
            Same($"{Id(theme)}: track after it is track", Drive.Pixel(picture, (thumb + mark) / 2 + 6, 10), Name(Theme.Color("track")));
            Same($"{Id(theme)}: the thumb is text", Drive.Pixel(picture, thumb, 10), Name(Theme.Color("text")));
            var wash = Hex(Drive.Pixel(picture, (mark + 200) / 2, 10));
            var mixed = Over(Theme.Color("danger-tint"), Theme.Color("track"));
            Check($"{Id(theme)}: past the safe limit the track carries a danger wash", Math.Abs(wash.R - mixed.R) <= 2 && Math.Abs(wash.G - mixed.G) <= 2 && Math.Abs(wash.B - mixed.B) <= 2 && wash != Theme.Color("track"), $"{wash} {mixed}");
            slider.Value = 12;
            Drive.Pump();
            picture = Drive.Shot(slider);
            thumb = (int)slider.ThumbX;
            Same($"{Id(theme)}: beyond it: the fill up to the tick stays text-muted", Drive.Pixel(picture, mark / 2, 10), Name(Theme.Color("text-muted")));
            Same($"{Id(theme)}: from the tick to the thumb it is danger", Drive.Pixel(picture, (mark + thumb) / 2, 10), Name(Theme.Color("danger")));
            Same($"{Id(theme)}: and so is the thumb", Drive.Pixel(picture, thumb, 10), Name(Theme.Color("danger")));
        }
        Theme.Apply(ThemeKind.Dark, Theme.DefaultAccent);
        Check("beyond the safe limit it says so", slider.IsPastSafe && slider.FillToken == "danger" && slider.ThumbToken == "danger");

        var changing = new List<double>();
        var chosen = new List<double>();
        slider.ValueChanging += (_, value) => changing.Add(value);
        slider.ValueChosen += (_, value) => chosen.Add(value);
        slider.Value = 4;
        Check("set by code: nothing is reported", changing.Count == 0 && chosen.Count == 0);
        slider.Focus();
        Drive.Key(slider, Key.Right);
        Same("Right: one step", (slider.Value, chosen.LastOrDefault()), (4.25, 4.25));
        Drive.Key(slider, Key.Left);
        Drive.Key(slider, Key.Left);
        Same("Left: one step back each", slider.Value, 3.75);
        Drive.Key(slider, Key.End);
        Same("End: the maximum, past the safe limit: the tick does not stop the thumb", (slider.Value, slider.IsPastSafe), (16.0, true));
        Drive.Key(slider, Key.Home);
        Same("Home: the minimum", slider.Value, 1.0);
        slider.PointerDown(slider.MarkX!.Value);
        Check("pressing on the track moves the thumb there", Math.Abs(slider.Value - 8) <= 0.25 && changing.Count > 0, slider.Value);
        int before = chosen.Count;
        slider.PointerMove(200);
        Check("dragging reports the value while it changes, and chooses nothing yet", slider.Value == 16 && chosen.Count == before);
        slider.PointerUp();
        Same("letting go chooses", (chosen.Count, chosen[^1]), (before + 1, 16.0));
        slider.Value = 3.1;
        Same("values snap to the step", slider.Value, 3.0);
        var range = (IRangeValueProvider)UIElementAutomationPeer.CreatePeerForElement(slider).GetPattern(PatternInterface.RangeValue);
        Same("screen reader: a slider with its range", (range.Minimum, range.Maximum, range.Value, range.SmallChange), (1.0, 16.0, 3.0, 0.25));
        slider.IsEnabled = false;
        Same("disabled: 45 %", slider.Opacity, 0.45);
        window.Close();

        // Progress bar (2.24).
        var progress = new ProgressLine { Value = 0.25, Width = 200 };
        window = Drive.Host(new Border { Padding = new Thickness(24), Child = progress }, 300, 100);
        Same("progress bar: 4 high", progress.ActualHeight, 4.0);
        var bar = Drive.Shot(progress);
        Same("progress bar: the done part is text, the rest track", (Drive.Pixel(bar, 25, 2), Drive.Pixel(bar, 120, 2)), (Name(Theme.Color("text")), Name(Theme.Color("track"))));
        progress.Value = 0.75;
        Drive.Pump();
        bar = Drive.Shot(progress);
        Same("progress bar: follows its value at once", (progress.DoneWidth, Drive.Pixel(bar, 120, 2)), (150.0, Name(Theme.Color("text"))));
        progress.Value = 7;
        Same("progress bar: never more than all", progress.Value, 1.0);
        var read = (IRangeValueProvider)UIElementAutomationPeer.CreatePeerForElement(progress).GetPattern(PatternInterface.RangeValue);
        Same("progress bar: a screen reader reads per cent", (read.Value, read.IsReadOnly, UIElementAutomationPeer.CreatePeerForElement(progress).GetAutomationControlType()), (100.0, true, AutomationControlType.ProgressBar));
        window.Close();
    }

    private static async Task TabRules()
    {
        var tabs = Pages.LikedTabs();
        var window = await Drive.HostActive(new Border { Padding = new Thickness(24), Child = tabs }, 400, 300);
        var buttons = tabs.TabButtons;
        Same("two tabs, the first chosen", (tabs.Count, tabs.SelectedIndex), (2, 0));
        Same("tab: 32 high, at least 88 wide", (buttons[0].ActualHeight, buttons[0].ActualWidth >= 88, buttons[1].ActualWidth >= 88), (32.0, true, true));
        var label = Part<TextBlock>(buttons[0], "Label");
        Same("tab: label in section style, centred", (label.FontSize, label.FontWeight, Math.Round(label.TranslatePoint(new Point(label.ActualWidth / 2, 0), buttons[0]).X)), (13.0, FontWeights.Medium, Math.Round(buttons[0].ActualWidth / 2)));
        Same("tab: only the top corners are round", FillOf(buttons[0]).CornerRadius, new CornerRadius(8, 8, 0, 0));
        foreach (var theme in BothThemes)
        {
            Theme.Apply(theme, Theme.DefaultAccent);
            Drive.Pump();
            Paints($"{Id(theme)}: the chosen tab is block, like the pane", FillOf(buttons[0]).Background, "block");
            Paints($"{Id(theme)}: the pane", tabs.Pane.Background, "block");
            Paints($"{Id(theme)}: the chosen tab's label", Part<TextBlock>(buttons[0], "Label").Foreground, "text");
            Same($"{Id(theme)}: the other tab has no fill", Shown(FillOf(buttons[1]).Background), "none");
            Paints($"{Id(theme)}: the other tab's label is muted", Part<TextBlock>(buttons[1], "Label").Foreground, "text-muted");
        }
        Theme.Apply(ThemeKind.Dark, Theme.DefaultAccent);
        Same("the pane's corner under the first tab is square", tabs.Pane.CornerRadius, new CornerRadius(0, 12, 12, 12));
        Same("rows in the pane hover as in a block", Surface.GetOn(tabs.Pane), SurfaceKind.Block);

        int changed = 0;
        tabs.SelectionChanged += (_, _) => changed++;
        Check("the strip is one stop: only the chosen tab", buttons[0].IsTabStop && !buttons[1].IsTabStop);
        buttons[0].Focus();
        Drive.Key(buttons[0], Key.Right);
        Check("Right chooses the next tab and moves the focus", tabs.SelectedIndex == 1 && changed == 1 && buttons[1].IsKeyboardFocused && buttons[1].IsTabStop && !buttons[0].IsTabStop);
        Same("the pane shows its content", Drive.Find<Row>(tabs.Pane).Single().Title, "Slow motion");
        Same("the pane's corner is round again", tabs.Pane.CornerRadius, new CornerRadius(12));
        Drive.Key(buttons[1], Key.Right);
        Same("Right at the end stays", (tabs.SelectedIndex, changed), (1, 1));
        Drive.Key(buttons[1], Key.Home);
        Same("Home: the first", (tabs.SelectedIndex, changed), (0, 2));
        Drive.Key(buttons[0], Key.End);
        Drive.Key(buttons[1], Key.Left);
        Same("End and Left", (tabs.SelectedIndex, changed), (0, 4));
        Drive.Click(buttons[1]);
        Same("a click chooses", (tabs.SelectedIndex, changed), (1, 5));
        Drive.Click(buttons[1]);
        Same("a click on the chosen tab reports nothing", changed, 5);
        tabs.SelectedIndex = 0;
        Same("set by code: shown, not reported", (tabs.SelectedIndex, changed, AutomationProperties.GetItemStatus(buttons[0])), (0, 5, "Selected"));
        window.Close();
    }

    /// <summary>Enter on a menu item: what a click does too.</summary>
    private static void PressItem(MenuItem item)
    {
        item.Focus();
        Drive.Key(item, Key.Enter);
        Drive.Pump();
    }

    private static async Task MenuRules()
    {
        var log = new List<string>();
        var owner = new Border { Width = 100, Height = 40 };
        var window = await Drive.HostActive(owner, 300, 200);
        var menu = Pages.ExampleMenu(log.Add);
        menu.PlacementTarget = owner;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        menu.IsOpen = true;
        menu.UpdateLayout();
        Drive.Pump();
        double openMs = clock.Elapsed.TotalMilliseconds;
        await Task.Delay(150);
        Check("the menu opens without making the interface wait", openMs < 250, openMs);

        var frame = Drive.Find<PopupFrame>(menu).First();
        Same("menu: popup panel with radius-lg and the shadow", (frame.CornerRadius, frame.Effect is null), (Metrics.RadiusLg, true));
        Same("menu: marked as a popup surface", Surface.GetOn(frame), SurfaceKind.Popup);
        double width = menu.ActualWidth - Metrics.ShadowRoom.Left - Metrics.ShadowRoom.Right;
        Check("menu: at least 200 and at most 360 wide", width is >= 200 and <= 360, width);
        var items = menu.Items.OfType<MenuItem>().ToList();
        MenuItem Named(string text) => items.First(i => i.Header as string == text);
        var show = Named("Show in File Explorer");
        Same("menu item: 36 high", show.ActualHeight, 36.0);
        var text = Drive.Find<TextBlock>(show).First();
        Same("menu item: body text 16 from the edge", (text.FontSize, text.TranslatePoint(new Point(0, 0), show).X), (15.0, 16.0));
        Same("separator: 13 high in all", menu.Items.OfType<Separator>().First(s => s is not MenuTitle).ActualHeight, 13.0);
        var title = menu.Items.OfType<MenuTitle>().Single();
        var titleText = Drive.Find<TextBlock>(title).First();
        Same("section title: section style, muted", (titleText.Text, titleText.FontSize, Shown(titleText.Foreground)), ("Subtitles", 13.0, Argb(Theme.Color("text-muted"))));
        foreach (var theme in BothThemes)
        {
            Theme.Apply(theme, Theme.DefaultAccent);
            Drive.Pump();
            Ladder($"{Id(theme)}: menu item", show, null, "popup-hover", "popup-pressed");
            Paints($"{Id(theme)}: menu item text", Drive.Find<TextBlock>(show).First().Foreground, "text");
            Paints($"{Id(theme)}: an item that removes is danger", Drive.Find<TextBlock>(Named("Remove from playlist")).First().Foreground, "danger");
            Paints($"{Id(theme)}: the panel is popup", Part<Border>(frame, "Edge").Background, "popup");
        }
        Theme.Apply(ThemeKind.Dark, Theme.DefaultAccent);

        var slow = Named("Slow motion");
        var flag = Drive.Find<TagFlag>(slow).Single();
        Same("a tag item: its flag before the text, 12 x 12 in a 20 slot", (flag.Color, flag.ActualWidth, flag.ActualHeight), ("sandstone", 12.0, 12.0));
        Paints("the flag is the tag's colour", flag.Fill, "accent-sandstone");
        Check("a tag item that is on has a tick at the right", Part<Icon>(slow, "Tick").IsVisible && !Part<Icon>(Named("To cut"), "Tick").IsVisible);
        PressItem(Named("To cut"));
        Check("ticking keeps the menu open", menu.IsOpen && Named("To cut").IsChecked && log.SequenceEqual(["cut True"]), string.Join(",", log));
        var subtitles = Named("Show subtitles");
        var toggle = Part<Switch>(subtitles, "Toggle");
        Check("a switch item shows a switch, not a tick", toggle.IsVisible && toggle.IsOn && !Part<Icon>(subtitles, "Tick").IsVisible);
        PressItem(subtitles);
        Check("a click anywhere on the item flips the switch; the menu stays", menu.IsOpen && !subtitles.IsChecked && !toggle.IsOn && log[^1] == "subtitles False", log[^1]);
        var custom = items.First(i => i.Header is Stepper);
        Check("a custom part has no hover fill of its own", !Drive.Find<StateFill>(custom).Any(fill => fill.Name == "Back"));
        Named("Rename…").IsEnabled = false;
        Drive.Pump();
        Paints("a disabled item is text-disabled", Drive.Find<TextBlock>(Named("Rename…")).First().Foreground, "text-disabled");

        // Keys: Down moves over titles and separators and disabled items; Enter runs and closes; Esc closes.
        show.Focus();
        Drive.Key(show, Key.Down);
        Check("Down skips the disabled item and the separator", slow.IsKeyboardFocused, Keyboard.FocusedElement);
        Drive.Key(slow, Key.Up);
        Check("Up goes back", show.IsKeyboardFocused);
        Drive.Key(show, Key.Up);
        Check("Up from the first wraps to the last", Named("Remove from playlist").IsKeyboardFocused, Keyboard.FocusedElement);
        Drive.Key(Named("Remove from playlist"), Key.Enter);
        Drive.Pump();
        Check("Enter runs the item and closes the menu", !menu.IsOpen && log[^1] == "remove", log[^1]);
        menu = Pages.ExampleMenu(log.Add);
        menu.PlacementTarget = owner;
        menu.IsOpen = true;
        Drive.Pump();
        Drive.Key((MenuItem)menu.Items[0], Key.Escape);
        Drive.Pump();
        Check("Esc closes the menu", !menu.IsOpen);
        window.Close();
    }

    private static async Task SmallRules()
    {
        // Links (2.14).
        var opened = new List<string>();
        var before = Link.OpenUrl;
        Link.OpenUrl = opened.Add;
        var inApp = new Link { Text = "Keyboard shortcuts" };
        var outside = new Link { Kind = LinkKind.External, Text = "github.com/ceki404", Url = "https://github.com/ceki404" };
        var unsafeLink = new Link { Kind = LinkKind.External, Text = "A file", Url = "file:///C:/Windows/notepad.exe" };
        var flag = new TagFlag { Color = "mint" };
        var picker = new AccentPicker();
        var pickerBlock = new Block { Rows = { picker } };
        var prose = new ProseBlock { Title = "Why", Paragraphs = ["One.", "Two."] };
        var stepper = new Stepper { Value = "+150 ms" };
        var narrow = new Stepper { Value = "3", ValueWidth = 28, CanStepDown = false };
        var stack = new StackPanel { Margin = new Thickness(24), Children = { inApp, outside, unsafeLink, flag, pickerBlock, prose, stepper, narrow } };
        foreach (FrameworkElement child in stack.Children) child.HorizontalAlignment = child is Block ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        var window = await Drive.HostActive(stack, 488, 600);

        Paints("link: accent", inApp.TextElement.Foreground, "accent");
        Check("a link inside the app: body size, no arrow", inApp.TextElement.FontSize == 15 && !inApp.ArrowElement.IsVisible);
        Check("a link that leaves the app: note size and an arrow of 16", outside.TextElement.FontSize == 13 && outside.ArrowElement.IsVisible && outside.ArrowElement.ActualWidth == 16 && outside.ArrowElement.Kind == "external");
        Paints("the arrow is accent too", outside.ArrowElement.Foreground, "accent");
        Same("a screen reader hears that it leaves the app", (AutomationProperties.GetHelpText(outside), UIElementAutomationPeer.CreatePeerForElement(outside).GetAutomationControlType()), ("Opens outside Scrubby", AutomationControlType.Hyperlink));
        int clicked = 0;
        inApp.Click += (_, _) => clicked++;
        inApp.Focus();
        Drive.Key(inApp, Key.Enter);
        Check("Enter follows a link; one inside the app opens nothing outside", clicked == 1 && opened.Count == 0);
        Drive.Click(outside);
        SameList("an outside link opens its address", opened, "https://github.com/ceki404");
        Drive.Click(unsafeLink);
        Same("only web addresses are opened", opened.Count, 1);
        Link.OpenUrl = before;
        Check("link: the ring is 2 px, 2 away", RingOf(inApp) is { Thickness: 2 } ring && ring.Margin == new Thickness(-4));

        // Tag flag (2.20).
        Same("tag flag: 12 x 12", (flag.ActualWidth, flag.ActualHeight), (12.0, 12.0));
        Paints("tag flag: the tag's accent", flag.Fill, "accent-mint");
        Theme.Apply(ThemeKind.Light, Theme.DefaultAccent);
        Paints("tag flag: follows the theme", flag.Fill, "accent-mint");
        Theme.Apply(ThemeKind.Dark, Theme.DefaultAccent);

        // Accent picker (6.5).
        var swatches = picker.Swatches.ToList();
        SameList("sixteen swatches in the order of the design system", swatches.Select(s => s.Accent), [.. Theme.AccentNames]);
        Near("eight to a line: 40.5 wide in a 440 block", swatches[0].ActualWidth, 40.5);
        Near("12 apart", swatches[1].TranslatePoint(new Point(0, 0), picker).X - swatches[0].ActualWidth, 12, 0.8);
        Near("the second line 12 below the first", swatches[8].TranslatePoint(new Point(0, 0), picker).Y - swatches[0].ActualHeight, 12, 0.8);
        Check("the last swatch of a line ends where the block's padding begins", Math.Abs(swatches[7].TranslatePoint(new Point(swatches[7].ActualWidth, 0), pickerBlock.RowsPanel).X - (440 - 16)) <= 0.8);
        Same("the grid's margin in its block", picker.Margin, new Thickness(16, 12, 16, 16));
        Check("each swatch is its accent", swatches.All(s => Shown(s.Fill) == Argb(Theme.Color("accent-" + s.Accent))));
        Check("the chosen one is marked, and is the only Tab stop", swatches.Single(s => s.IsSelected).Accent == Theme.DefaultAccent && swatches.Count(s => s.IsTabStop) == 1 && swatches.Single(s => s.IsTabStop).IsSelected);
        Check("each has its name for a screen reader", swatches.All(s => AutomationProperties.GetName(s) == Theme.AccentLabel(s.Accent)), AutomationProperties.GetName(swatches[0]));
        int chosen = 0;
        picker.SelectionChanged += (_, _) => chosen++;
        swatches[0].Focus();
        Drive.Key(swatches[0], Key.Right);
        Check("Right moves to the next swatch and chooses it at once", picker.Selected == swatches[1].Accent && chosen == 1 && swatches[1].IsKeyboardFocused && swatches[1].IsTabStop && !swatches[0].IsTabStop);
        Drive.Key(swatches[1], Key.Down);
        Same("Down: the one below", (picker.Selected, chosen), (swatches[9].Accent, 2));
        Drive.Key(swatches[9], Key.Down);
        Same("Down at the bottom stays", (picker.Selected, chosen), (swatches[9].Accent, 2));
        Drive.Key(swatches[9], Key.Home);
        Drive.Key(swatches[0], Key.Left);
        Same("Home, and Left at the start stays", (picker.Selected, chosen), (swatches[0].Accent, 3));
        Drive.Key(swatches[0], Key.End);
        Same("End: the last", (picker.Selected, chosen), (swatches[15].Accent, 4));
        Drive.Click(swatches[4]);
        Same("a click chooses", (picker.Selected, chosen), (swatches[4].Accent, 5));
        Drive.Click(swatches[4]);
        Same("the chosen one again: nothing", chosen, 5);
        picker.Selected = "no such colour";
        Same("an unknown name is the default; set by code, not reported", (picker.Selected, chosen), (Theme.DefaultAccent, 5));
        var radio = UIElementAutomationPeer.CreatePeerForElement(swatches[2]);
        ((ISelectionItemProvider)radio.GetPattern(PatternInterface.SelectionItem)).Select();
        Same("a screen reader sees radio buttons and can choose", (radio.GetAutomationControlType(), picker.Selected), (AutomationControlType.RadioButton, swatches[2].Accent));
        picker.IsEnabled = false;
        Same("disabled: 45 %", picker.Opacity, 0.45);

        // Prose block.
        var paragraphs = Drive.Find<TextBlock>(prose.RowsPanel).ToList();
        Same("prose: paragraphs of body text, 8 apart", (paragraphs.Count, paragraphs[0].FontSize, paragraphs[1].Margin.Top), (2, 15.0, 8.0));

        // Stepper (2.12).
        Same("stepper: compact buttons around a value box of 72", (stepper.Minus.ActualWidth, stepper.Plus.ActualHeight, stepper.ValueElement.ActualWidth, stepper.ActualWidth), (28.0, 28.0, 72.0, 28.0 + 4 + 72 + 4 + 28));
        Same("stepper: its icons", (stepper.Minus.Icon, stepper.Plus.Icon), ("minus", "plus"));
        Same("stepper: the value in readout style, centred", (stepper.ValueElement.FontWeight, stepper.ValueElement.TextAlignment, ((FontFamily)stepper.ValueElement.FontFamily).Source == ((FontFamily)Theme.Resource("font-mono")).Source), (FontWeights.Medium, TextAlignment.Center, true));
        Same("stepper: a narrow value box", narrow.ValueElement.ActualWidth, 28.0);
        stepper.Value = "+1500 ms";
        Drive.Pump();
        Same("stepper: the box keeps its width when the value changes", (stepper.ValueElement.ActualWidth, stepper.ActualWidth), (72.0, 136.0));
        var steps = new List<int>();
        stepper.Stepped += (_, direction) => steps.Add(direction);
        narrow.Stepped += (_, direction) => steps.Add(direction * 10);
        Drive.Click(stepper.Plus);
        Drive.Click(stepper.Minus);
        SameList("stepper: a click is one step", steps.Select(s => s.ToString()), "1", "-1");
        Check("stepper: at a limit the button is disabled", !narrow.CanStepDown && !Drive.Click(narrow.Minus) && steps.Count == 2);
        narrow.Step(-1);
        narrow.Step(1);
        SameList("stepper: nor does the keyboard step past it", steps.Select(s => s.ToString()), "1", "-1", "10");
        await Task.Delay(600);
        Same("stepper: nothing repeats after a click", steps.Count, 3);
        window.Close();

        // Question (2.23).
        var behind = new KitButton { Content = "Behind" };
        var host = new Grid { Children = { behind } };
        window = await Drive.HostActive(host, 600, 400);
        behind.Focus();
        var answers = new List<QuestionAnswer>();
        Motion.Override = true;
        var question = Question.Ask(host, "Save your changes?", "You changed 2 keyboard shortcuts.", "Save", "Discard", answers.Add);
        Check("question: fades in", question.Opacity < 1, question.Opacity);
        Check("question: there within 120 ms or so", await Drive.Until(() => question.Opacity == 1, 1000));
        Motion.Override = false;
        Drive.Pump();
        Check("question: it covers its window", question.ActualWidth == host.ActualWidth && question.ActualHeight == host.ActualHeight);
        Paints("question: the scrim", Drive.Find<Border>(question).First().Background, "scrim");
        Same("question: a panel 360 wide in the middle, padding 24", (question.Frame.ActualWidth - Metrics.ShadowRoom.Left - Metrics.ShadowRoom.Right, question.Frame.Padding, question.Frame.HorizontalAlignment, question.Frame.VerticalAlignment),
            (360.0, new Thickness(24), HorizontalAlignment.Center, VerticalAlignment.Center));
        var texts = Drive.Find<TextBlock>(question.Frame).ToList();
        Same("question: title style, then a muted sentence", (texts[0].Text, texts[0].FontSize, texts[1].FontSize, Shown(texts[1].Foreground)), ("Save your changes?", 20.0, 15.0, Argb(Theme.Color("text-muted"))));
        Check("question: the primary button at the right, the other left of it, 12 apart",
            Math.Abs(question.PrimaryButton.TranslatePoint(new Point(0, 0), question.OtherButton).X - question.OtherButton.ActualWidth - 12) <= 0.5 && Shown(question.PrimaryButton.Background) == Argb(Theme.Color("accent")),
            question.PrimaryButton.TranslatePoint(new Point(0, 0), question.OtherButton).X - question.OtherButton.ActualWidth);
        Check("question: the focus starts on the primary button", question.PrimaryButton.IsKeyboardFocused, Keyboard.FocusedElement);
        question.PrimaryButton.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        Check("question: Tab goes to the other button", question.OtherButton.IsKeyboardFocused, Keyboard.FocusedElement);
        question.OtherButton.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
        Check("question: and back; never to what is behind", question.PrimaryButton.IsKeyboardFocused, Keyboard.FocusedElement);
        Drive.Key(question.PrimaryButton, Key.Escape);
        Drive.Pump();
        SameList("question: Esc means stay", answers.Select(a => a.ToString()), "Stay");
        Check("question: gone, and the focus is back where it was", !host.Children.Contains(question) && behind.IsKeyboardFocused, Keyboard.FocusedElement);
        question = Question.Ask(host, "Save your changes?", "…", "Save", "Discard", answers.Add);
        Drive.Pump();
        Drive.Key(question.PrimaryButton, Key.Enter);
        question = Question.Ask(host, "Save your changes?", "…", "Save", "Discard", answers.Add);
        Drive.Pump();
        Drive.Click(question.OtherButton);
        Drive.Click(question.OtherButton);
        SameList("question: Enter presses the focused button; each question answers once", answers.Select(a => a.ToString()), "Stay", "Primary", "Other");
        window.Close();
    }

    /// <summary>
    /// Text and icons take their colour from a token. What was forgotten shows in WPF's own black, which nobody sees in
    /// the light theme and nobody can read in the dark one: so everything is looked at in the dark theme.
    /// </summary>
    private static async Task NoForgottenColour()
    {
        Theme.Apply(ThemeKind.Dark, Theme.DefaultAccent);
        int seen = 0;
        void Look(string where, DependencyObject root)
        {
            foreach (var element in Drive.Find<FrameworkElement>(root).Where(e => e.IsVisible))
            {
                Brush? brush = element switch
                {
                    TextBlock text when text.Text.Length > 0 => text.Foreground,
                    MonoText or EllipsisText => System.Windows.Documents.TextElement.GetForeground(element),
                    Icon { Kind: not null } icon => icon.Foreground,
                    _ => null,
                };
                if (brush is null) continue;
                seen++;
                if (brush is SolidColorBrush { Color: var color } && color == Colors.Black)
                    Check($"{where}: {element.GetType().Name} '{(element as TextBlock)?.Text ?? (element as Icon)?.Kind ?? (element as MonoText)?.Text}' has a colour", false);
            }
        }
        foreach (var page in Pages.All)
        {
            var window = Drive.Host(page.Make().Content, page.Width, 900);
            Look(page.Name, window);
            window.Close();
        }
        var bar = Shots.Bar(b => { b.IsLiked = true; b.SetFrame(8317); });
        var top = new TopBar { FileName = "4K120HDR.MOV" };
        var message = new PaneMessage();
        var parts = Drive.Host(new DockPanel { Children = { Docked(top, Dock.Top), Docked(bar, Dock.Bottom), message } }, 1000, 500);
        bar.Readout.OpenJumpBox();
        Drive.Pump();
        Look("bar, top bar and pane", parts);
        parts.Close();

        using (var rig = new SideRig("colours"))
        {
            for (int i = 0; i < 4; i++) Dummy.Make(rig.Folder, $"IMG_{i}.MOV");
            rig.List.SetOpenVideo(Path.Combine(rig.Folder, "IMG_1.MOV"));
            rig.Shelf.Like(Path.Combine(rig.Folder, "IMG_2.MOV"));
            await Drive.Until(() => rig.Menu.FolderRows.Count == 4 && rig.Menu.LikedRows.Count == 1);
            Drive.Pump();
            Look("side menu", rig.Window);
        }

        SettingsColours(Look);
        Check("looked at the text and icons of every page and every part", seen > 500, seen);

        static FrameworkElement Docked(FrameworkElement element, Dock dock)
        {
            DockPanel.SetDock(element, dock);
            return element;
        }
    }

    /// <summary>Every page builds in both themes, has something on it, and names every control a screen reader meets.</summary>
    private static async Task PagesRules()
    {
        Same("a page for every kind of base control", Pages.All.Length, 15);
        Check("page names are unique", Pages.All.Select(p => p.Name).Distinct().Count() == Pages.All.Length);
        foreach (var theme in BothThemes)
        {
            Theme.Apply(theme, Theme.DefaultAccent);
            foreach (var page in Pages.All)
            {
                var (content, height) = page.Make();
                var picture = Drive.Picture(content, page.Width, height);
                Check($"{Id(theme)}: {page.Name} has a height", height is > 100 and < 2000, height);
                Same($"{Id(theme)}: {page.Name} stands on bg", Drive.Pixel(picture, 2, 2), Name(Theme.Color("bg")));
                int marks = 0;
                for (int y = 30; y < height; y += 7)
                    for (int x = 30; x < page.Width; x += 11)
                        if (Drive.Pixel(picture, x, y) != Name(Theme.Color("bg"))) marks++;
                Check($"{Id(theme)}: {page.Name} shows something", marks > 40, marks);
            }
        }
        Theme.Apply(ThemeKind.Dark, Theme.DefaultAccent);
        await Task.CompletedTask;
    }
}
