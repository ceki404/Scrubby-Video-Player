using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Microsoft.Win32;

namespace FramePlayer.Ui;

public enum ThemeKind { Dark, Light }

/// <summary>
/// The look: the design system's tokens as resources. Every colour token is a brush whose resource key is the token's
/// name ("bg", "block", "text-muted", "accent", ...); controls look them up dynamically, so Apply changes theme and
/// accent for all open windows at once. Interface thread only.
/// </summary>
public static class Theme
{
    public const string DefaultAccent = "sandstone";

    /// <summary>The sixteen accents in the design system's order; the brush of each is "accent-" + name.</summary>
    public static readonly IReadOnlyList<string> AccentNames =
        ["sandstone", "dune", "mint", "sage", "teal", "sky", "steel", "lavender", "mauve", "rose", "terracotta", "apricot", "honey", "olive", "savanna", "sagebrush"];

    /// <summary>The eight colours a tag can have, in their fixed order: accents of the current theme, whatever the chosen accent.</summary>
    public static readonly IReadOnlyList<string> TagColors = ["sandstone", "mint", "sky", "lavender", "rose", "terracotta", "honey", "olive"];

    /// <summary>The six icon-tile colours; the brush of each is "tile-" + name.</summary>
    public static readonly IReadOnlyList<string> TileNames = ["sand", "sage", "sky", "lavender", "rose", "honey"];

    /// <summary>Colours the design system does not define, each made from its tokens: the list of DESIGN.md 1.5.</summary>
    public static readonly IReadOnlyList<string> DerivedTokens =
        ["video", "block-pressed", "popup-hover", "popup-pressed", "track", "like", "accent-hover", "accent-pressed", "accent-tint", "danger-tint", "success-tint", "scrim"];

    private static readonly string[] Surfaces = ["bg", "block", "popup", "field", "video", "block-hover", "block-pressed", "popup-hover", "popup-pressed", "knob"];
    private static readonly ConditionalWeakTable<Window, StrongBox<bool>> Fitted = [];

    private static ResourceDictionary? _all, _source, _tokens;
    private static bool? _contrastOverride;
    private static bool _wasContrast;

    /// <summary>After theme, accent or contrast colours changed. For things that are drawn by hand.</summary>
    public static event Action? Changed;

    /// <summary>So that XAML can bind to Contrast: {Binding Path=(ui:Theme.Contrast)}.</summary>
    public static event EventHandler<PropertyChangedEventArgs>? StaticPropertyChanged;

    /// <summary>
    /// The dark scope: always the dark theme's values, with the dark value of the chosen accent. Merged by KeepDark
    /// into what stands on the black video area, so everything below resolves to dark colours in both themes.
    /// </summary>
    public static ResourceDictionary DarkResources { get; } = [];

    public static ThemeKind Current { get; private set; } = ThemeKind.Dark;
    public static string Accent { get; private set; } = DefaultAccent;
    public static bool IsDark => Current == ThemeKind.Dark;

    /// <summary>Call once, before the first window. Starts dark with the sandstone accent; Apply changes that.</summary>
    /// <param name="fontFolder">Default: the "fonts" folder next to the program. Missing fonts fall back silently.</param>
    public static void Install(Application app, string? fontFolder = null)
    {
        _source = Load("Tokens");
        _all = new ResourceDictionary();
        _all.MergedDictionaries.Add(_tokens = []);
        _all.MergedDictionaries.Add(Metrics.TextTokens(TextScale));
        _all.MergedDictionaries.Add(Load("Icons"));

        fontFolder ??= Path.Combine(AppContext.BaseDirectory, "fonts");
        // There is no Roboto Mono on board: numbers use Roboto, whose digits are all equally wide.
        _all["font-sans"] = _all["font-mono"] = Family(fontFolder, "Roboto", "Segoe UI");
        foreach (var (key, size) in Metrics.Tokens) _all[key] = size;

        Fill();
        _all.MergedDictionaries.Add(Load("Styles"));
        app.Resources.MergedDictionaries.Add(_all);
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((sender, _) => FitWindow((Window)sender)));
        SystemParameters.StaticPropertyChanged += OnSystemParameter;
        SystemEvents.UserPreferenceChanged += OnUserPreference;
        app.Exit += (_, _) => SystemEvents.UserPreferenceChanged -= OnUserPreference;
    }

    /// <summary>Switches theme and accent while the app runs: all open windows follow, with their title bars.</summary>
    /// <param name="accent">One of AccentNames; null keeps the current one, an unknown name gives sandstone.</param>
    public static void Apply(ThemeKind theme, string? accent = null)
    {
        accent = accent is null ? Accent : AccentNames.Contains(accent) ? accent : DefaultAccent;
        if (theme == Current && accent == Accent) return;
        (Current, Accent) = (theme, accent);
        Refresh();
    }

    /// <summary>The text size as a factor: 1 = 100 %. As a resource: "text-scale".</summary>
    public static double TextScale { get; private set; } = 1;

    /// <summary>
    /// The size of all text of the interface (AppSettings.TextSize, in per cent): open windows follow at once. The
    /// controls bar has its own rule (ControlsBar.BarSize).
    /// </summary>
    public static void SetTextSize(int percent)
    {
        double scale = percent / 100.0;
        if (scale == TextScale) return;
        TextScale = scale;
        if (_all != null) _all.MergedDictionaries[1] = Metrics.TextTokens(scale);
    }

    /// <summary>Everything inside this element keeps the text sizes of 100 %: for what is scaled in another way.</summary>
    internal static void KeepTextSize(FrameworkElement element) => element.Resources.MergedDictionaries.Add(BaseSizes);

    private static readonly ResourceDictionary BaseSizes = Metrics.TextTokens(1);

    /// <summary>The name shown for an accent: "Steel blue".</summary>
    public static string AccentLabel(string accent) => accent == "steel" ? "Steel blue" : char.ToUpperInvariant(accent[0]) + accent[1..];

    /// <summary>True while a Windows contrast theme is on.</summary>
    public static bool Contrast => _contrastOverride ?? SystemParameters.HighContrast;

    /// <summary>For tests and the gallery: null = follow Windows.</summary>
    internal static void OverrideContrast(bool? contrast)
    {
        _contrastOverride = contrast;
        Refresh();
    }

    /// <summary>The brush of a colour token: "bg", "text-muted", "accent-sky".</summary>
    public static Brush Brush(string token) => (Brush)(_tokens?[token] ?? throw new InvalidOperationException($"No colour token {token}; was Theme.Install called?"));

    public static Color Color(string token) => ((SolidColorBrush)Brush(token)).Color;

    public static Geometry Icon(string name) => (Geometry)Resource("icon." + name);

    /// <summary>A text style of the design system, e.g. "body", or a control style of Styles.xaml.</summary>
    public static Style Style(string key) => (Style)Resource(key);

    internal static object Resource(string key) => _all?[key] ?? throw new InvalidOperationException($"No resource {key}; was Theme.Install called?");

    /// <summary>
    /// Everything inside this element keeps the dark theme's colours whatever the theme: for what stands on the black
    /// video area, the bar in fullscreen, the fullscreen notice.
    /// </summary>
    public static void KeepDark(FrameworkElement element)
    {
        if (element.Resources.MergedDictionaries.Contains(DarkResources)) return;
        element.Resources.MergedDictionaries.Add(DarkResources);
        // The fills under the pointer are looked up again from here, in the dark values.
        Surface.SetOn(element, null);
        Surface.SetOn(element, element is PopupFrame ? SurfaceKind.Popup : SurfaceKind.Bg);
    }

    /// <summary>Ends KeepDark for an element: it follows the theme again (the bar after fullscreen).</summary>
    public static void FollowTheme(FrameworkElement element)
    {
        if (!element.Resources.MergedDictionaries.Remove(DarkResources)) return;
        var kind = Surface.GetOn(element);
        Surface.SetOn(element, null);
        Surface.SetOn(element, kind);
    }

    /// <summary>
    /// Gives a window's Windows title bar the theme: dark or light caption buttons, the title bar in "bg". Called for
    /// every window when it loads and on every Apply; call it yourself from SourceInitialized to avoid a flash.
    /// </summary>
    public static void FitWindow(Window window)
    {
        nint handle = new WindowInteropHelper(window).Handle;
        if (handle == 0) return;
        const int immersiveDarkMode = 20, captionColour = 35, textColour = 36;
        const int systemDefault = unchecked((int)0xFFFFFFFF);
        int dark = IsDark ? 1 : 0;
        bool ok = DwmSetWindowAttribute(handle, immersiveDarkMode, ref dark, sizeof(int)) == 0;
        int caption = Contrast ? systemDefault : ColorRef(Color("bg")), text = Contrast ? systemDefault : ColorRef(Color("text"));
        _ = DwmSetWindowAttribute(handle, captionColour, ref caption, sizeof(int));
        _ = DwmSetWindowAttribute(handle, textColour, ref text, sizeof(int));
        if (ok) Fitted.GetOrCreateValue(window).Value = IsDark;
    }

    /// <summary>For the tests: whether Windows accepted the dark or light title bar for this window; null = never.</summary>
    internal static bool? TitleBarIsDark(Window window) => Fitted.TryGetValue(window, out var dark) ? dark.Value : null;

    /// <summary>A colour the way Windows wants it: 0x00BBGGRR.</summary>
    public static int ColorRef(Color color) => color.R | color.G << 8 | color.B << 16;

    /// <summary>The font file really used for a family list and weight.</summary>
    internal static GlyphTypeface? Face(FontFamily family, FontWeight weight)
    {
        var typeface = new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal);
        return typeface.TryGetGlyphTypeface(out var face) ? face : null;
    }

    internal static FontFamily Family(string folder, string own, params string[] fallbacks)
    {
        string names = string.Join(", ", fallbacks);
        return Directory.Exists(folder)
            ? new FontFamily(new Uri(Path.GetFullPath(folder) + "\\"), $"./#{own}, {names}")
            : new FontFamily(names);
    }

    /// <summary>The colours of a theme by token name, as they are without a contrast theme. Also for the tests.</summary>
    internal static Dictionary<string, Color> Colors(ThemeKind theme, string accent)
    {
        var colors = new Dictionary<string, Color>();
        foreach (string part in new[] { "shared", theme == ThemeKind.Dark ? "dark" : "light" })
        {
            var set = (ResourceDictionary)(_source ?? throw new InvalidOperationException("Theme.Install was not called."))[part];
            foreach (string key in set.Keys) colors[key] = (Color)set[key];
        }
        colors["switch-off"] = colors["border"];
        var chosen = colors["accent"] = colors["accent-" + accent];
        // Derived, DESIGN.md 1.5.
        colors["like"] = colors["accent-rose"];
        colors["accent-hover"] = Scaled(chosen, 1.07);
        colors["accent-pressed"] = Scaled(chosen, 0.93);
        colors["accent-tint"] = Faint(chosen, 0x59);
        colors["danger-tint"] = Faint(colors["danger"], 0x38);
        colors["success-tint"] = Faint(colors["success"], 0x38);
        return colors;
    }

    private static Color Faint(Color color, byte alpha) => System.Windows.Media.Color.FromArgb(alpha, color.R, color.G, color.B);

    private static Color Scaled(Color color, double by)
    {
        return System.Windows.Media.Color.FromRgb(Part(color.R), Part(color.G), Part(color.B));
        byte Part(byte value) => (byte)Math.Min(255, Math.Round(value * by));
    }

    private static ResourceDictionary Load(string name) =>
        new() { Source = new Uri($"pack://application:,,,/FramePlayer.Ui;component/Theme/{name}.xaml") };

    private static void Refresh()
    {
        if (_all is null) return;
        Fill();
        if (Application.Current is { } app)
            foreach (Window window in app.Windows) FitWindow(window);
        if (_wasContrast != Contrast)
        {
            _wasContrast = Contrast;
            StaticPropertyChanged?.Invoke(null, new PropertyChangedEventArgs(nameof(Contrast)));
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Builds the brushes of the current theme and swaps them in as one dictionary, so the windows look their colours
    /// up once, not once per colour. A brush whose colour stays is kept, so what shows it is not drawn anew.
    /// </summary>
    private static void Fill()
    {
        if (_all is null) return;
        var old = _tokens!;
        var tokens = new ResourceDictionary();
        foreach (var (key, normal) in Colors(Current, Accent))
        {
            var color = Contrast ? ContrastColor(key, normal) : normal;
            if (key == "shadow")
            {
                tokens["shadow-popup"] = old["shadow-popup"] is DropShadowEffect same && same.Opacity == color.A / 255.0 ? same : Shadow(color);
                continue;
            }
            tokens[key] = old[key] is SolidColorBrush kept && kept.Color == color ? kept : Frozen(color);
        }
        _tokens = tokens;
        _all.MergedDictionaries[0] = tokens;

        foreach (var (key, color) in Colors(ThemeKind.Dark, Accent))
        {
            if (key == "shadow") DarkResources["shadow-popup"] ??= Shadow(color);
            else if (DarkResources[key] is not SolidColorBrush kept || kept.Color != color) DarkResources[key] = Frozen(color);
        }
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    /// <summary>shadow-popup: 0 8px 24px black at the given strength.</summary>
    private static DropShadowEffect Shadow(Color color)
    {
        var effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 8, Direction = 270, Color = System.Windows.Media.Colors.Black, Opacity = color.A / 255.0 };
        effect.Freeze();
        return effect;
    }

    /// <summary>Windows contrast themes: only the system's own colours.</summary>
    private static Color ContrastColor(string token, Color normal) => token switch
    {
        // DESIGN.md 1.7, but for the switch's knob: in the text colour it would vanish on the track of a switch that is off.
        _ when Surfaces.Contains(token) || token.EndsWith("-tint", StringComparison.Ordinal) || token.StartsWith("tile-", StringComparison.Ordinal) => SystemColors.WindowColor,
        "accent" or "accent-hover" or "accent-pressed" or "focus" => SystemColors.HighlightColor,
        "on-accent" => SystemColors.HighlightTextColor,
        "text-disabled" => SystemColors.GrayTextColor,
        "shadow" => System.Windows.Media.Colors.Transparent,
        "scrim" or "sandstone-deep" => normal,
        _ => SystemColors.WindowTextColor, // text, icons, hairlines, edges, track, states, tag colours
    };

    private static void OnSystemParameter(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.HighContrast)) Refresh();
    }

    private static void OnUserPreference(object sender, UserPreferenceChangedEventArgs e)
    {
        if (Contrast) Application.Current?.Dispatcher.BeginInvoke(Refresh); // the contrast theme's colours changed
    }

    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
