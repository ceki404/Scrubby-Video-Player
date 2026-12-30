using System.Windows;

namespace FramePlayer.Ui;

/// <summary>The design system's sizes (design-system/tokens.json), then the measures of this app's own parts.</summary>
public static class Metrics
{
    // ---- design-system tokens ----
    public const double Space1 = 4, Space2 = 8, Space3 = 12, Space4 = 16, Space5 = 24, Space6 = 32, Space7 = 48;
    public const double RowH = 44, RowHDense = 36, ControlH = 36, IconSize = 20, TileSize = 28, SwitchW = 46, SwitchH = 26;
    /// <summary>radius-sm: icon tiles and key caps. radius-md: buttons and fields. radius-lg: blocks, menus, notices.</summary>
    public static readonly CornerRadius RadiusSm = new(6), RadiusMd = new(8), RadiusLg = new(12);
    /// <summary>A block is never wider than this.</summary>
    public const double BlockMaxWidth = 440;
    /// <summary>The focus ring: 2 thick, 2 away from the control.</summary>
    public const double FocusRing = 2, FocusGap = 2;

    /// <summary>The size tokens as resources, key = token name: "space-1", "radius-md", "row-h" (DESIGN.md 1.10).</summary>
    internal static readonly IReadOnlyDictionary<string, object> Tokens = new Dictionary<string, object>
    {
        ["space-1"] = Space1, ["space-2"] = Space2, ["space-3"] = Space3, ["space-4"] = Space4, ["space-5"] = Space5, ["space-6"] = Space6, ["space-7"] = Space7,
        ["radius-sm"] = RadiusSm, ["radius-md"] = RadiusMd, ["radius-lg"] = RadiusLg,
        ["control-h-touch"] = 44.0, // row-h, row-h-dense and control-h are in TextTokens
        ["icon-size"] = IconSize, ["tile-size"] = TileSize, ["switch-w"] = SwitchW, ["switch-h"] = SwitchH,
    };

    /// <summary>
    /// The sizes that follow the text size (Settings → Appearance), for a scale of 1 = 100 %. "font-15" and "line-22"
    /// are named after their value at 100 %. What holds text grows by what its lines grow and is never lower than at
    /// 100 %; widths grow with the text and never shrink.
    /// </summary>
    internal static ResourceDictionary TextTokens(double scale)
    {
        var tokens = new ResourceDictionary { ["text-scale"] = scale };
        foreach (int size in new[] { 12, 13, 15, 20, 28 }) tokens["font-" + size] = size * scale;
        foreach (int line in new[] { 16, 18, 22, 26, 32, 34 }) tokens["line-" + line] = Math.Round(line * scale);
        foreach (var (key, height, lines) in new[]
        {
            ("row-h", RowH, 22), ("row-h-dense", RowHDense, 22), ("control-h", ControlH, 22), ("small-button-h", SmallButtonHeight, 22), ("chart-row-h", 32.0, 22),
            ("title-row-h", MenuTitle, 18), ("tab-h", TabStrip, 18), ("key-cap-h", KeyCapHeight, 16), ("video-row-h", VideoRow, 22 + 18),
        })
            tokens[key] = height + Math.Max(Math.Round(lines * scale) - lines, 0);
        foreach (var (key, width) in new[] { ("block-w", BlockMaxWidth), ("menu-w", MenuMaxWidth), ("key-field-w", KeyFieldWidth) })
            tokens[key] = Math.Round(width * Math.Max(scale, 1));
        return tokens;
    }

    // ---- this app (DESIGN.md 1.11) ----
    public const double WindowWidth = 1280, WindowHeight = 800, WindowMinWidth = 640, WindowMinHeight = 480;
    public const double TopBarHeight = 44, ControlsBarHeight = 96, CaptionButtonsWidth = 138;
    public const double SideMenuWidth = 300, SideMenuMinWidth = 240, SideMenuMaxWidth = 480, HalfMinHeight = 120, PaneMinWidth = 624;
    public const double SettingsWidth = 752, SettingsHeight = 720;
    /// <summary>Icon button 32; compact 28 (clear button of the search field, stepper); round reset button 28.</summary>
    public const double IconButton = 32, CompactButton = 28, RoundButton = 28, SmallButtonHeight = 28, ButtonMinWidth = 72;
    public const double FieldHeight = ControlH, SectionHeader = 32, VideoRow = 52, KeyRow = RowH;
    public const double MenuItem = RowHDense, MenuSeparator = 13, MenuTitle = 28, MenuPadding = 6, MenuMinWidth = 200, MenuMaxWidth = 360, DropDownMinWidth = 160;
    public const double TabStrip = 32, TabMinWidth = 88;
    public const double KeyCapHeight = 22, KeyFieldWidth = 120;
    /// <summary>Slider hit areas: volume 88 x 20, timeline 24 high, the plain slider 20 high.</summary>
    public const double SliderHeight = 20, TimelineHeight = 24, VolumeWidth = 88;

    public static readonly Thickness TextButtonPadding = new(Space4, 0, Space4, 0), SmallButtonPadding = new(Space2, 0, Space2, 0);

    /// <summary>Transparent room around a pop-up for its shadow (shadow-popup: blur 24, 8 down).</summary>
    public static readonly Thickness ShadowRoom = new(24, 16, 24, 32);
}
