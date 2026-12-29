using System.IO;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace FramePlayer.Ui.Gallery;

/// <summary>Tokens, themes, fonts, contrast, and the ban on WPF animations.</summary>
internal static partial class Checks
{
    private static readonly ThemeKind[] BothThemes = [ThemeKind.Dark, ThemeKind.Light];

    private static string Repo(params string[] parts) => Path.GetFullPath(Path.Combine([Program.ProjectFolder(), "..", .. parts]));

    private static JsonElement DesignTokens() => JsonDocument.Parse(File.ReadAllText(Repo("design-system", "tokens.json"))).RootElement;

    private static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    private static string Name(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    private static string Id(ThemeKind theme) => theme.ToString().ToLowerInvariant();
    private static double Px(JsonElement token) => double.Parse(token.GetProperty("value").GetString()!.Replace("px", ""), System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The design system's colours for one theme, references like {border} followed.</summary>
    private static Dictionary<string, Color> DesignColors(ThemeKind theme)
    {
        var raw = new Dictionary<string, string>();
        foreach (var token in DesignTokens().GetProperty("color").GetProperty("tokens").EnumerateArray())
        {
            var value = token.GetProperty("value");
            raw[token.GetProperty("name").GetString()!] = (value.ValueKind == JsonValueKind.String ? value : value.GetProperty(Id(theme))).GetString()!;
        }
        string Resolve(string value) => value.StartsWith('{') ? Resolve(raw[value.Trim('{', '}')]) : value;
        return raw.ToDictionary(pair => pair.Key, pair => Hex(Resolve(pair.Value)));
    }

    private static string Design() => File.ReadAllText(Repo("DESIGN.md"));

    private static string DesignSection(string from, string to)
    {
        string all = Design();
        int start = all.IndexOf(from, StringComparison.Ordinal);
        return all[start..all.IndexOf(to, start + from.Length, StringComparison.Ordinal)];
    }

    /// <summary>The icons of DESIGN.md section 8: name, how it is drawn (S, FS, F), path.</summary>
    internal static List<(string Name, string Mode, string Path)> DesignIcons()
    {
        var icons = new List<(string Name, string Mode, string Path)>();
        foreach (Match row in Regex.Matches(DesignSection("## 8. Icons", "### 8.4"), @"^\| `([a-z0-9-]+)` \| ([A-Z]+)[^|]*\| [^|]*\| (.+?) \|\r?$", RegexOptions.Multiline))
            icons.Add((row.Groups[1].Value, row.Groups[2].Value, row.Groups[3].Value.Trim('`')));
        string open = icons.First(i => i.Name == "folder-open").Path;
        return [.. icons.Select(i => i.Path.StartsWith("see") ? (i.Name, i.Mode, open) : i)];
    }

    private static void TokensMatchDesign()
    {
        string tokens = DesignSection("## 1. Tokens", "## 2. Base controls");
        var derived = Regex.Matches(DesignSection("### 1.5", "### 1.6"), @"^\| `([a-z-]+)` \| (\S+) \| (\S+) \|", RegexOptions.Multiline);
        SameList("the derived tokens are those of DESIGN.md 1.5, in its order", Theme.DerivedTokens, [.. derived.Select(m => m.Groups[1].Value)]);
        Same("twelve derived tokens", Theme.DerivedTokens.Count, 12);

        foreach (var theme in BothThemes)
        {
            Theme.Apply(theme, Theme.DefaultAccent);
            var design = DesignColors(theme);
            Same($"{Id(theme)}: number of colour tokens in tokens.json", design.Count, 42);
            foreach (var (name, color) in design)
            {
                Same($"{Id(theme)}: {name}", Theme.Color(name), color);
                Check($"{Id(theme)}: {name} is a frozen brush under its own name", Application.Current.TryFindResource(name) is SolidColorBrush { IsFrozen: true } brush && brush.Color == color);
            }
            // DESIGN.md's own tables say the same: 1.2 and 1.5 (key, dark, light), 1.3 (accents), 1.4 (tiles).
            int column = theme == ThemeKind.Dark ? 2 : 3, rows = 0;
            foreach (Match row in Regex.Matches(tokens, @"^\| `([a-z-]+)` \| `(#[0-9a-f]{6,8})` \| `(#[0-9a-f]{6,8})` \|", RegexOptions.Multiline))
            {
                rows++;
                Same($"{Id(theme)}: {row.Groups[1].Value} as in DESIGN.md", Theme.Color(row.Groups[1].Value), Hex(row.Groups[column].Value));
            }
            Check($"{Id(theme)}: read the token tables of DESIGN.md", rows >= 25, rows);
            foreach (Match row in Regex.Matches(tokens, @"^\| \d+ \| `accent-([a-z]+)` \| `([A-Za-z ]+)`[^|]*\| `(#[0-9a-f]{6})` \| `(#[0-9a-f]{6})` \|", RegexOptions.Multiline))
            {
                Same($"{Id(theme)}: accent-{row.Groups[1].Value} as in DESIGN.md", Theme.Color("accent-" + row.Groups[1].Value), Hex(row.Groups[column + 1].Value));
                Same($"name shown for {row.Groups[1].Value}", Theme.AccentLabel(row.Groups[1].Value), row.Groups[2].Value);
            }
            foreach (Match row in Regex.Matches(tokens, @"^\| `(tile-[a-z]+)` \| `(#[0-9a-f]{6})` \|", RegexOptions.Multiline))
                Same($"{Id(theme)}: {row.Groups[1].Value} as in DESIGN.md", Theme.Color(row.Groups[1].Value), Hex(row.Groups[2].Value));

            // The computed ones, for every accent.
            foreach (string accent in Theme.AccentNames)
            {
                var c = Theme.Colors(theme, accent);
                var chosen = design["accent-" + accent];
                byte Scaled(byte part, double by) => (byte)Math.Min(255, Math.Round(part * by));
                Same($"{Id(theme)}/{accent}: accent-hover = each channel x 1.07", c["accent-hover"], Color.FromRgb(Scaled(chosen.R, 1.07), Scaled(chosen.G, 1.07), Scaled(chosen.B, 1.07)));
                Same($"{Id(theme)}/{accent}: accent-pressed = each channel x 0.93", c["accent-pressed"], Color.FromRgb(Scaled(chosen.R, 0.93), Scaled(chosen.G, 0.93), Scaled(chosen.B, 0.93)));
                Same($"{Id(theme)}/{accent}: accent-tint = accent at 35 %", c["accent-tint"], Color.FromArgb(0x59, chosen.R, chosen.G, chosen.B));
            }
            Same($"{Id(theme)}: like = accent-rose", Theme.Color("like"), design["accent-rose"]);
            Same($"{Id(theme)}: video is black", Theme.Color("video"), Colors.Black);
            Check($"{Id(theme)}: nothing but tokens and derived tokens",
                Theme.Colors(theme, Theme.DefaultAccent).Keys.Except(design.Keys).Except(Theme.DerivedTokens).SequenceEqual(["shadow"]),
                string.Join(" ", Theme.Colors(theme, Theme.DefaultAccent).Keys.Except(design.Keys).Except(Theme.DerivedTokens)));

            string shadow = DesignTokens().GetProperty("shadow").GetProperty("tokens")[0].GetProperty("value").GetProperty(Id(theme)).GetString()!;
            var effect = (DropShadowEffect)Theme.Resource("shadow-popup");
            Same($"{Id(theme)}: shadow-popup", FormattableString.Invariant($"0 {effect.ShadowDepth}px {effect.BlurRadius}px rgba(0,0,0,{Math.Round(effect.Opacity, 2)})"), shadow);
            Same($"{Id(theme)}: the shadow falls straight down", effect.Direction, 270.0);
        }
        Theme.Apply(ThemeKind.Dark, Theme.DefaultAccent);
        foreach (string key in Theme.Colors(ThemeKind.Dark, Theme.DefaultAccent).Keys.Append("shadow-popup").Where(k => k != "shadow"))
            Check($"token name {key}: lower case with hyphens", Regex.IsMatch(key, "^[a-z]+(-[a-z0-9]+)*$"));
        Same("the eight tag colours", string.Join(", ", Theme.TagColors), Regex.Match(tokens, @"in this fixed order: ([a-z, ]+)\.").Groups[1].Value);

        // Sizes: tokens.json, as Metrics and as resources under the token's name.
        var sizes = new Dictionary<string, double>
        {
            ["space-1"] = Metrics.Space1, ["space-2"] = Metrics.Space2, ["space-3"] = Metrics.Space3, ["space-4"] = Metrics.Space4, ["space-5"] = Metrics.Space5,
            ["space-6"] = Metrics.Space6, ["space-7"] = Metrics.Space7, ["radius-sm"] = Metrics.RadiusSm.TopLeft, ["radius-md"] = Metrics.RadiusMd.TopLeft,
            ["radius-lg"] = Metrics.RadiusLg.TopLeft, ["row-h"] = Metrics.RowH, ["row-h-dense"] = Metrics.RowHDense, ["control-h"] = Metrics.ControlH, ["control-h-touch"] = 44,
            ["icon-size"] = Metrics.IconSize, ["tile-size"] = Metrics.TileSize, ["switch-w"] = Metrics.SwitchW, ["switch-h"] = Metrics.SwitchH,
        };
        int seen = 0;
        foreach (string group in new[] { "spacing", "radius", "size" })
            foreach (var token in DesignTokens().GetProperty(group).GetProperty("tokens").EnumerateArray())
            {
                string name = token.GetProperty("name").GetString()!;
                seen++;
                Check($"metric {name}", sizes.TryGetValue(name, out double value) && value == Px(token), Px(token));
                object? resource = Application.Current.TryFindResource(name);
                Check($"{name} is a resource under its own name", resource is double number ? number == Px(token) : resource is CornerRadius radius && radius.TopLeft == Px(token), resource);
            }
        Same("number of size tokens", seen, sizes.Count);
        // DESIGN.md 1.11.
        Same("app sizes", (Metrics.WindowWidth, Metrics.WindowHeight, Metrics.WindowMinWidth, Metrics.WindowMinHeight, Metrics.TopBarHeight, Metrics.ControlsBarHeight, Metrics.CaptionButtonsWidth),
            (1280.0, 800.0, 640.0, 480.0, 44.0, 96.0, 138.0));
        Same("side menu and pane sizes", (Metrics.SideMenuWidth, Metrics.SideMenuMinWidth, Metrics.SideMenuMaxWidth, Metrics.HalfMinHeight, Metrics.PaneMinWidth), (300.0, 240.0, 480.0, 120.0, 624.0));
        Same("button and settings sizes", (Metrics.IconButton, Metrics.CompactButton, Metrics.SmallButtonHeight, Metrics.SettingsWidth, Metrics.SettingsHeight), (32.0, 28.0, 28.0, 752.0, 720.0));

        // Icons: all of DESIGN.md section 8, path for path, and nothing else.
        var icons = DesignIcons();
        SameList("the icons are those of DESIGN.md section 8", IconNames, [.. icons.Select(i => i.Name)]);
        var inFile = Regex.Matches(File.ReadAllText(Repo("ui", "Theme", "Icons.xaml")), "x:Key=\"icon\\.([a-z-]+)\"").Select(m => m.Groups[1].Value).ToList();
        SameList("Icons.xaml holds them and no other", inFile, IconNames);
        foreach (var (name, mode, path) in icons)
        {
            Same($"icon {name}: its path", Theme.Icon(name).ToString(System.Globalization.CultureInfo.InvariantCulture), Geometry.Parse(path).ToString(System.Globalization.CultureInfo.InvariantCulture));
            Same($"icon {name}: how it is drawn", Icon.ModeOf(name), mode switch { "S" => IconMode.Stroke, "FS" => IconMode.FillAndStroke, _ => IconMode.Fill });
            double grid = name == "marker" ? 8 : 20;
            Check($"icon {name}: inside its grid", Theme.Icon(name).Bounds is { Left: >= 0, Top: >= 0 } bounds && bounds.Right <= grid && bounds.Bottom <= grid, Theme.Icon(name).Bounds);
        }

        // Literal colours outside Tokens.xaml? Token names that are retired?
        foreach (string file in Directory.EnumerateFiles(Repo("ui"), "*.*", SearchOption.AllDirectories))
        {
            if (file.Contains(@"\obj\") || file.Contains(@"\bin\") || Path.GetFileName(file) == "Tokens.xaml" || Path.GetExtension(file) is not (".cs" or ".xaml")) continue;
            string source = File.ReadAllText(file);
            Check($"no literal colour in {Path.GetFileName(file)}", !Regex.IsMatch(source, "\"#[0-9A-Fa-f]{6,8}\""));
            var retired = Regex.Match(source, "\"(bg|text|fill|track|border|selected|focus|type|button|font|accent|shadow|scrollbar)\\.[a-zA-Z.]+\"|Resource (bg|text|fill|type|button|accent)\\.|video-bg|contrast-border|on-selected|\"(hover|pressed|selected)\"|Resource (hover|pressed|selected)}");
            Check($"no retired token name in {Path.GetFileName(file)}", !retired.Success, retired.Value);
            var cached = Regex.Match(source, "StaticResource (" + string.Join("|", Theme.Colors(ThemeKind.Dark, Theme.DefaultAccent).Keys.Select(Regex.Escape)) + ")}");
            Check($"colours are looked up dynamically in {Path.GetFileName(file)}", !cached.Success, cached.Value);
        }
    }

    /// <summary>Theme and accent switch while windows are open, and everything in them follows.</summary>
    private static void Themes()
    {
        Theme.Apply(ThemeKind.Dark, Theme.DefaultAccent);
        var primary = new KitButton { Content = "x", Style = Theme.Style("button-primary") };
        var row = new Row { Title = "Row", Value = "Value", Tone = RowTone.Accent };
        var toggle = new Switch { IsOn = true };
        var slider = new Slider { Value = 100 };
        var pane = new PaneMessage();
        var flag = new TagFlag { Color = "mint" };
        var block = new Block { Title = "Title", Rows = { row, new Row { Title = "Second", Trailing = toggle } } };
        var window = Drive.Host(new StackPanel { Children = { primary, block, slider, flag, pane } }, 500, 600);
        var second = Drive.Host(new KitButton { Content = "second window" }, 200, 80);
        var knob = Theme.Brush("knob");
        int changes = 0;
        void Count() => changes++;
        Theme.Changed += Count;

        Color Shown(Control control) => ((SolidColorBrush)control.Background).Color;
        string Fill(Brush? brush) => brush is SolidColorBrush solid ? Name(solid.Color) : "none";
        foreach (var (theme, accent) in new[] { (ThemeKind.Light, "sandstone"), (ThemeKind.Light, "sky"), (ThemeKind.Dark, "sky"), (ThemeKind.Dark, "sandstone") })
        {
            string at = $"{Id(theme)}/{accent}";
            int before = changes;
            Theme.Apply(theme, accent);
            Drive.Pump();
            var design = DesignColors(theme);
            Same($"{at}: Current and Accent", (Theme.Current, Theme.Accent, Theme.IsDark), (theme, accent, theme == ThemeKind.Dark));
            Same($"{at}: Changed raised once", changes - before, 1);
            Same($"{at}: accent is the chosen accent of this theme", Theme.Color("accent"), design["accent-" + accent]);
            Same($"{at}: on-accent of this theme", Theme.Color("on-accent"), design["on-accent"]);
            Same($"{at}: a living primary button follows", (Shown(primary), ((SolidColorBrush)primary.Foreground).Color), (design["accent-" + accent], design["on-accent"]));
            Same($"{at}: window background follows", ((SolidColorBrush)window.Background).Color, design["bg"]);
            Same($"{at}: block fill follows", ((SolidColorBrush)block.RowsPanel.Background).Color, design["block"]);
            Same($"{at}: accent row text follows", ((SolidColorBrush)row.TitleElement.Foreground).Color, design["accent-" + accent]);
            Same($"{at}: muted value text follows", ((SolidColorBrush)row.ValueElement.Foreground).Color, design["text-muted"]);
            Same($"{at}: section title follows", ((SolidColorBrush)block.TitleElement.Foreground).Color, design["text-muted"]);
            Same($"{at}: the hand-drawn switch follows", PixelLeft(window, toggle), Name(design["accent-" + accent]));
            Same($"{at}: the hand-drawn slider follows", PixelLeft(window, slider), Name(design["text-muted"]));
            Same($"{at}: the primary button's own hover fill", Fill(Surface.GetHoverFill(primary)), Name(Theme.Color("accent-hover")));
            Same($"{at}: hover and pressed fills inside a block", (Fill(Surface.GetHoverFill(row)), Fill(Surface.GetPressedFill(row))), (Name(design["block-hover"]), Name(Theme.Color("block-pressed"))));
            Same($"{at}: hover fill on the video area is the dark theme's", Fill(Surface.GetHoverFill((DependencyObject)pane.Content)), Name(DesignColors(ThemeKind.Dark)["block"]));
            Same($"{at}: tag flag keeps its own colour of this theme", ((SolidColorBrush)flag.Fill!).Color, design["accent-mint"]);
            Same($"{at}: video area stays black", ((SolidColorBrush)((Panel)pane.Content).Background).Color, Colors.Black);
            Same($"{at}: text on the video area stays light", ((SolidColorBrush)Drive.Find<TextBlock>(pane).First().Foreground).Color, DesignColors(ThemeKind.Dark)["text"]);
            Same($"{at}: title bar of every open window", (Theme.TitleBarIsDark(window), Theme.TitleBarIsDark(second)), ((bool?)(theme == ThemeKind.Dark), (bool?)(theme == ThemeKind.Dark)));
            Check($"{at}: a colour that stays keeps its brush", ReferenceEquals(Theme.Brush("knob"), knob));
        }
        int quiet = changes;
        Theme.Apply(ThemeKind.Dark, "sandstone");
        Theme.Apply(ThemeKind.Dark);
        Same("the same theme again: nothing happens", changes, quiet);
        Theme.Apply(ThemeKind.Dark, "no such accent");
        Same("an unknown accent gives sandstone", Theme.Accent, "sandstone");
        foreach (var theme in BothThemes)
            foreach (string accent in Theme.AccentNames)
            {
                Theme.Apply(theme, accent);
                Same($"{Id(theme)}: accent {accent}", Theme.Color("accent"), DesignColors(theme)["accent-" + accent]);
            }
        Same("sixteen accents, in the design system's order", string.Join(" ", Theme.AccentNames),
            string.Join(" ", DesignColors(ThemeKind.Dark).Keys.Where(k => k.StartsWith("accent-")).Select(k => k["accent-".Length..])));
        Same("label of steel", Theme.AccentLabel("steel"), "Steel blue");
        Theme.Changed -= Count;
        Theme.Apply(ThemeKind.Light, "sky");
        Check("the dark scope holds the dark values with the dark value of the chosen accent",
            Theme.DarkResources["bg"] is SolidColorBrush bg && bg.Color == DesignColors(ThemeKind.Dark)["bg"]
            && Theme.DarkResources["accent"] is SolidColorBrush sky && sky.Color == DesignColors(ThemeKind.Dark)["accent-sky"]
            && Theme.DerivedTokens.All(Theme.DarkResources.Contains));
        var island = new KitButton { Content = "x", Style = Theme.Style("button-primary") };
        var host = new Border { Child = island };
        var third = Drive.Host(host, 100, 60);
        Theme.KeepDark(host);
        Drive.Pump();
        Same("KeepDark: a primary button inside is the dark accent", Shown(island), DesignColors(ThemeKind.Dark)["accent-sky"]);
        Theme.FollowTheme(host);
        Drive.Pump();
        Same("FollowTheme: and the light one again", Shown(island), DesignColors(ThemeKind.Light)["accent-sky"]);
        third.Close();
        Theme.Apply(ThemeKind.Dark, Theme.DefaultAccent);
        Same("ColorRef for Windows", Theme.ColorRef(Hex("#102030")), 0x302010);
        window.Close();
        second.Close();
    }

    /// <summary>The colour a little right of the element's left end, at half its height: the switch's fill, the slider's filled track.</summary>
    private static string PixelLeft(Window window, FrameworkElement element)
    {
        double scale = VisualTreeHelper.GetDpi(window).DpiScaleX;
        var at = element.TranslatePoint(new Point(13, element.ActualHeight / 2 - (element is Switch ? 11 : 0)), window);
        var content = (FrameworkElement)window.Content;
        return Drive.Pixel(Drive.Photo(window, content.ActualWidth, content.ActualHeight, scale), (int)Math.Round(at.X * scale), (int)Math.Round(at.Y * scale));
    }

    private static void Fonts()
    {
        string folder = Path.Combine(AppContext.BaseDirectory, "fonts");
        SameList("the fonts folder holds Roboto and nothing else", Directory.GetFiles(folder).Select(Path.GetFileName).Order()!, "Roboto-Bold.ttf", "Roboto-Medium.ttf", "Roboto-Regular.ttf");
        Check("no .otf anywhere in the program's folder", !Directory.EnumerateFiles(AppContext.BaseDirectory, "*.otf", SearchOption.AllDirectories).Any());
        foreach (string project in new[] { Repo("ui", "FramePlayer.Ui.csproj"), Repo("app", "FramePlayer.csproj"), Repo("ui.gallery", "FramePlayer.Ui.Gallery.csproj") })
            Check($"{Path.GetFileName(project)} packs no .otf", !File.ReadAllText(project).Contains("otf", StringComparison.OrdinalIgnoreCase));
        foreach (string file in Directory.EnumerateFiles(Repo("ui"), "*.*", SearchOption.AllDirectories).Where(f => !f.Contains(@"\obj\") && !f.Contains(@"\bin\") && Path.GetExtension(f) is ".cs" or ".xaml"))
            Check($"no SF font named in {Path.GetFileName(file)}", !Regex.IsMatch(File.ReadAllText(file), @"SF[ -](Pro|Mono)|\.otf"));

        int styles = 0;
        foreach (var group in DesignTokens().GetProperty("type").GetProperty("groups").EnumerateArray())
            foreach (var style in group.GetProperty("styles").EnumerateArray())
            {
                string name = style.GetProperty("name").GetString()!;
                if (name.EndsWith("-touch")) continue; // phone apps only
                styles++;
                var weight = FontWeight.FromOpenTypeWeight(style.GetProperty("fontWeight").GetInt32());
                var text = new TextBlock { Text = "x", Style = Theme.Style(name) };
                Color shown = default;
                Drive.Picture(text, 100, 40, prepare: () => shown = ((SolidColorBrush)text.Foreground).Color);
                Same($"{name}: size", text.FontSize, double.Parse(style.GetProperty("fontSize").GetString()!.Replace("px", "")));
                Same($"{name}: line height", text.LineHeight, double.Parse(style.GetProperty("lineHeight").GetString()!.Replace("px", "")));
                Same($"{name}: weight", text.FontWeight, weight);
                bool colour = false;
                for (var part = Theme.Style(name); part != null; part = part.BasedOn)
                    colour |= part.Setters.OfType<Setter>().Any(setter => setter.Property == System.Windows.Documents.TextElement.ForegroundProperty);
                Check($"{name}: the style sets no colour", !colour);
                Same($"{name}: so it is the surface's text colour", shown, Theme.Color("text"));
                string file = weight == FontWeights.Bold ? "Roboto-Bold.ttf" : weight == FontWeights.Medium ? "Roboto-Medium.ttf" : "Roboto-Regular.ttf";
                var face = Theme.Face(text.FontFamily, text.FontWeight);
                Check($"{name}: {file} from the program's own folder", string.Equals(face?.FontUri.LocalPath, Path.Combine(folder, file), StringComparison.OrdinalIgnoreCase), face?.FontUri);
            }
        SameList("the text styles are the design system's", Pages.TextStyles, [.. Pages.TextStyles.Where(s => Application.Current.TryFindResource(s) is Style)]);
        Same("number of text styles", styles, Pages.TextStyles.Length);

        // No Roboto Mono: numbers stand still because Roboto's digits are all equally wide.
        foreach (var weight in new[] { FontWeights.Regular, FontWeights.Medium, FontWeights.Bold })
        {
            var face = Theme.Face((FontFamily)Theme.Resource("font-mono"), weight)!;
            var widths = "0123456789".Select(c => face.AdvanceWidths[face.CharacterToGlyphMap[c]]).Distinct().ToList();
            Same($"weight {weight}: all ten digits are equally wide", widths.Count, 1);
            Check($"weight {weight}: it is Roboto", face.FontUri.LocalPath.Contains("Roboto-", StringComparison.OrdinalIgnoreCase), face.FontUri);
        }
        // DESIGN.md 1.9: the measured widths of the two forms of the stamp, and of a digit.
        foreach (var (reserve, wide) in new[] { ("m00s00f000", 85.6), ("h00m00s00f000", 111.1) })
        {
            var stamp = new MonoText { Style = Theme.Style("readout"), Reserve = reserve, Text = reserve };
            Drive.Picture(stamp, 300, 40);
            Check($"the stamp {reserve} is {wide} wide", Math.Abs(stamp.TextWidth - wide) < 0.06, stamp.TextWidth);
        }
        var plain = Drive.Host(new Border(), 10, 10);
        Same("the surface style: Roboto, body size, text colour, sharp text", (((FontFamily)plain.FontFamily).Source == ((FontFamily)Theme.Resource("font-sans")).Source, plain.FontSize, ((SolidColorBrush)plain.Foreground).Color, TextOptions.GetTextFormattingMode(plain), plain.UseLayoutRounding),
            (true, 15.0, Theme.Color("text"), TextFormattingMode.Ideal, true));
        plain.Close();
        var mono = new MonoText { Style = Theme.Style("readout"), Reserve = "m00s00f000", HorizontalAlignment = HorizontalAlignment.Left };
        var monoWindow = Drive.Host(mono, 300, 40);
        var seen = new HashSet<double>();
        var random = new Random(7);
        for (int i = 0; i < 2000; i++)
        {
            mono.Text = $"m{random.Next(100):00}s{random.Next(60):00}f{random.Next(1000):000}";
            seen.Add(mono.TextWidth);
        }
        Check("2,000 positions: the read-out text is always equally wide", seen.Count == 1 && mono.DesiredSize.Width >= seen.First() && mono.DesiredSize.Width < seen.First() + 1, string.Join(" ", seen.Take(5)));
        mono.Text = "h01m02s03f004";
        Drive.Pump();
        Check("a text wider than the reserve gets its room", mono.DesiredSize.Width >= mono.TextWidth && mono.DesiredSize.Width < mono.TextWidth + 1 && mono.TextWidth > seen.First(), $"{mono.DesiredSize.Width} {mono.TextWidth}");
        monoWindow.Close();

        // No fonts folder, and a folder without fonts: Segoe UI, quietly.
        string empty = Dummy.FreshFolder(_temp, "no fonts here");
        foreach (string missing in new[] { Path.Combine(_temp, "absent"), empty })
        {
            var text = Theme.Face(Theme.Family(missing, "Roboto", "Segoe UI"), FontWeights.Regular);
            Check("falls back to Segoe UI", text?.FamilyNames.Values.Any(n => n.StartsWith("Segoe UI")) == true, text?.FontUri);
        }
    }

    private static double Luminance(Color c)
    {
        static double Linear(byte part)
        {
            double v = part / 255.0;
            return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
    }

    /// <summary>The WCAG contrast ratio of two opaque colours.</summary>
    internal static double Ratio(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    /// <summary>A translucent colour laid over an opaque one.</summary>
    internal static Color Over(Color top, Color below)
    {
        byte Part(byte t, byte b) => (byte)Math.Round(b + (t - b) * (top.A / 255.0));
        return Color.FromRgb(Part(top.R, below.R), Part(top.G, below.G), Part(top.B, below.B));
    }

    /// <summary>
    /// Every text colour on every surface it is read on: at least 4.5 to 1 in both themes, for all sixteen accents.
    /// DESIGN.md's fills for a pressed control, and its dark hover fill on pop-ups, are too light for the muted and the
    /// accent text: those pairs are listed apart and held to 3 to 1, so that they cannot get worse unnoticed.
    /// </summary>
    private static void TextContrast()
    {
        foreach (var theme in BothThemes)
        {
            var c = Theme.Colors(theme, Theme.DefaultAccent);
            void Text(string text, string surface, double atLeast = 4.5)
            {
                double ratio = Ratio(c[text], c[surface]);
                Check($"{Id(theme)}: {text} on {surface} is at least {atLeast}:1", ratio >= atLeast, ratio.ToString("0.00"));
            }
            string[] rest = ["bg", "block", "block-hover", "popup", "field"], weak = ["block-pressed", "popup-hover", "popup-pressed"];
            foreach (string surface in rest.Concat(weak)) Text("text", surface);
            foreach (string surface in rest)
            {
                foreach (string text in new[] { "text-muted", "danger", "success", "warning" }) Text(text, surface);
                foreach (string accent in Theme.AccentNames) Text("accent-" + accent, surface);
            }
            foreach (string surface in weak)
            {
                Text("text-muted", surface, 3);
                foreach (string accent in Theme.AccentNames) Text("accent-" + accent, surface, 3);
            }
            foreach (string surface in new[] { "bg", "block", "field" }) Text("border", surface, 3);
            foreach (string accent in Theme.AccentNames)
            {
                var own = Theme.Colors(theme, accent);
                foreach (string fill in new[] { "accent", "accent-hover", "accent-pressed" })
                {
                    double ratio = Ratio(own["on-accent"], own[fill]);
                    Check($"{Id(theme)}/{accent}: on-accent on {fill} is at least 4.5:1", ratio >= 4.5, ratio.ToString("0.00"));
                }
            }
            foreach (string tile in Theme.TileNames) Text("on-tile", "tile-" + tile);
            Text("like", "bg", 3); // an icon
            Text("knob", "switch-off", 3);
            Text("text", "track", 3); // thumbs and the done part of a progress bar
            Text("text-muted", "track", 3); // the played part
            Text("track", "bg", 1.5); // an empty track can still be seen
            Text("track", "block", 1.2);
            // Tinted buttons of the bar preview: the icon carries the meaning.
            foreach (string state in new[] { "danger", "success" })
                foreach (string surface in new[] { "bg", "block" })
                {
                    double ratio = Ratio(c[state], Over(c[state + "-tint"], c[surface]));
                    Check($"{Id(theme)}: {state} on {state}-tint over {surface} is at least 3:1", ratio >= 3, ratio.ToString("0.00"));
                }
        }
        // What stands on the black video area keeps the dark theme's colours.
        var dark = Theme.Colors(ThemeKind.Dark, Theme.DefaultAccent);
        foreach (string text in new[] { "text", "text-muted", "accent" })
            Check($"{text} of the dark theme on video", Ratio(dark[text], dark["video"]) >= 4.5);
    }

    private static void ContrastTheme()
    {
        var button = new KitButton { Content = "x", Style = Theme.Style("button-quiet") };
        var window = Drive.Host(button, 100, 40);
        Check("Contrast can be bound to, and is off", !Theme.Contrast);
        int told = 0;
        void Told(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => told++;
        Theme.StaticPropertyChanged += Told;
        Theme.OverrideContrast(true);
        Same("Contrast is on, and said so once", (Theme.Contrast, told), (true, 1));
        foreach (string token in new[] { "bg", "block", "popup", "field", "video", "block-hover", "block-pressed", "popup-hover", "popup-pressed", "accent-tint", "danger-tint", "success-tint", "tile-sand" })
            Same($"{token} is the window colour", Theme.Color(token), SystemColors.WindowColor);
        foreach (string token in new[] { "text", "text-muted", "separator", "border", "switch-off", "track", "like", "danger", "success", "warning", "on-tile", "accent-mint" })
            Same($"{token} is the window text colour", Theme.Color(token), SystemColors.WindowTextColor);
        foreach (string token in new[] { "accent", "accent-hover", "accent-pressed", "focus" })
            Same($"{token} is the highlight colour", Theme.Color(token), SystemColors.HighlightColor);
        Same("text on accent", Theme.Color("on-accent"), SystemColors.HighlightTextColor);
        Same("disabled", Theme.Color("text-disabled"), SystemColors.GrayTextColor);
        Same("the switch's knob can be seen on its track", Theme.Color("knob"), SystemColors.WindowColor);
        Same("no shadow", ((DropShadowEffect)Theme.Resource("shadow-popup")).Opacity, 0.0);
        Drive.Pump();
        var edge = Drive.Find<Border>(button).First(b => b.Name == "Edge");
        Same("a button without an edge gets one", (((SolidColorBrush)edge.BorderBrush).Color, edge.BorderThickness.Left), (SystemColors.WindowTextColor, 1.0));
        Theme.OverrideContrast(null);
        Same("back to normal", (Theme.Color("bg"), told), (DesignColors(ThemeKind.Dark)["bg"], 2));
        Drive.Pump();
        Same("the button has no edge again", edge.BorderThickness.Left, 0.0);
        Theme.StaticPropertyChanged -= Told;
        window.Close();
    }

    /// <summary>
    /// WPF's own animations made step keys wait, so the kit has none: not in its source, not in its compiled code. All
    /// movement goes through Motion.
    /// </summary>
    private static void NoAnimation()
    {
        var banned = new Regex(@"BeginAnimation|Storyboard|\w+Animation(UsingKeyFrames)?\b(?<!PopupAnimation)(?<!ClientAreaAnimation)(?<!NoAnimation)|EventTrigger|VisualState|System\.Windows\.Media\.Animation");
        int files = 0;
        foreach (string folder in new[] { "ui", "app" })
            foreach (string file in Directory.EnumerateFiles(Repo(folder), "*.*", SearchOption.AllDirectories))
            {
                if (file.Contains(@"\obj\") || file.Contains(@"\bin\") || file.Contains(@"\out\") || Path.GetExtension(file) is not (".cs" or ".xaml")) continue;
                files++;
                // Comments may speak of animations; code may not use them.
                string code = Regex.Replace(File.ReadAllText(file), @"//.*|<!--[\s\S]*?-->", "");
                var match = banned.Match(code);
                if (folder == "ui" || match.Success) Check($"no WPF animation in {folder}/{Path.GetFileName(file)}", !match.Success, match.Value);
            }
        Check("looked at the kit's source", files > 40, files);

        foreach (string name in new[] { "FramePlayer.Ui.dll", "FramePlayer.Ui.Gallery.dll" })
        {
            using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, name));
            using var pe = new PEReader(file);
            var metadata = pe.GetMetadataReader();
            var types = metadata.TypeReferences.Select(metadata.GetTypeReference)
                .Where(t => metadata.GetString(t.Namespace) == "System.Windows.Media.Animation").Select(t => metadata.GetString(t.Name)).ToList();
            var members = metadata.MemberReferences.Select(metadata.GetMemberReference).Select(m => metadata.GetString(m.Name))
                .Where(n => n is "BeginAnimation" or "BeginStoryboard" or "ApplyAnimationClock").ToList();
            Check($"{name} uses no type of System.Windows.Media.Animation", types.Count == 0, string.Join(" ", types));
            Check($"{name} calls no animation method", members.Count == 0, string.Join(" ", members));
        }
        Same("Windows' own pop-up animations are off", (Application.Current.TryFindResource(SystemParameters.MenuPopupAnimationKey), Application.Current.TryFindResource(SystemParameters.ToolTipPopupAnimationKey)),
            ((object?)System.Windows.Controls.Primitives.PopupAnimation.None, (object?)System.Windows.Controls.Primitives.PopupAnimation.None));
    }
}
