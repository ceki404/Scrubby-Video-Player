using System.Text.Json.Nodes;

namespace FramePlayer.Core;

/// <summary>"Save frames as": a standard picture, an HDR picture, or both. A video that is not HDR always gives a standard picture.</summary>
public enum SaveMode { Standard, Hdr, Both }

/// <summary>Colour depth of the standard picture, also in "Both".</summary>
public enum StandardDepth { Bits8 = 8, Bits16 = 16 }

public enum AppTheme { Dark, Light }

/// <summary>The design system's sixteen accents. Lower-cased, each is its name in design-system/tokens.json (accent-sandstone …).</summary>
public enum Accent
{
    Sandstone, Dune, Mint, Sage, Teal, Sky, Steel, Lavender,
    Mauve, Rose, Terracotta, Apricot, Honey, Olive, Savanna, Sagebrush,
}

/// <summary>What the label at the timeline handle shows while dragging. See PositionLabel.ForTimeline.</summary>
public enum TimelineLabel { FrameStamp, Time, Both }

/// <summary>The sections of the settings window, in the order of its list.</summary>
public enum SettingsSection { Playback, Appearance, Performance, Saving, KeyboardShortcuts, About }

/// <summary>The two tabs of the side menu's bottom half.</summary>
public enum SideMenuTab { Liked, Playlists }

public sealed record WindowBounds(double Left, double Top, double Width, double Height);

public sealed record WindowPoint(double Left, double Top);

/// <summary>Everything the app remembers. Change it through SettingsStore.Update.</summary>
public sealed partial record AppSettings
{
    /// <summary>The amounts the two skip settings offer, in seconds.</summary>
    public static IReadOnlyList<int> SkipChoices { get; } = [3, 5, 10, 15, 30, 45, 60];

    /// <summary>The steps of the text size, in percent.</summary>
    public static IReadOnlyList<int> TextSizes { get; } = [85, 100, 115, 130, 150];

    /// <summary>The limits of the control bar size, in percent.</summary>
    public const double MinBarSize = 80, MaxBarSize = 160;

    // Playback
    /// <summary>One of SkipChoices.</summary>
    public int SkipBackSeconds { get; init; } = 10;
    /// <summary>One of SkipChoices.</summary>
    public int SkipForwardSeconds { get; init; } = 10;
    /// <summary>"Show subtitles when a video has them".</summary>
    public bool SubtitlesByDefault { get; init; }
    public bool SmartReset { get; init; }
    /// <summary>Off = HDR videos are shown converted to standard colours.</summary>
    public bool ViewInHdr { get; init; } = true;
    public RepeatMode Repeat { get; init; } = RepeatMode.Off;

    // Appearance
    public AppTheme Theme { get; init; } = AppTheme.Dark;
    public Accent Accent { get; init; } = Accent.Sandstone;
    public BarParts Bar { get; init; } = BarParts.Default;
    public TagSet Tags { get; init; } = TagSet.Default;
    /// <summary>One of TextSizes, in percent.</summary>
    public int TextSize { get; init; } = 100;
    /// <summary>MinBarSize to MaxBarSize, in percent, without steps.</summary>
    public double BarSize { get; init; } = 100;
    /// <summary>The bar's times and frame stamp follow BarSize only; off = they follow TextSize like all other text.</summary>
    public bool ReadoutsFollowBar { get; init; } = true;
    public TimelineLabel TimelineLabel { get; init; } = TimelineLabel.FrameStamp;

    // Performance
    /// <summary>Frame buffer size in GB of graphics memory; null = automatic, worked out from the card.</summary>
    public double? BufferGb { get; init; }

    // Workspaces
    public bool WorkspacesOn { get; init; }
    /// <summary>The ID of the workspace used last; kept while workspaces are off. See WorkspaceStore.Active.</summary>
    public string LastWorkspace { get; init; } = Workspace.DefaultId;

    // Saving; the three folders are the default workspace's (see WorkspaceStore.ActiveFolders)
    public SaveMode SaveMode { get; init; } = SaveMode.Standard;
    public StandardDepth StandardDepth { get; init; } = StandardDepth.Bits8;
    /// <summary>Where standard pictures go.</summary>
    public required string PicturesFolder { get; init; }
    /// <summary>Where HDR pictures go.</summary>
    public required string HdrFolder { get; init; }
    /// <summary>Where saved clips go.</summary>
    public required string ClipsFolder { get; init; }

    // Windows
    /// <summary>Position and size when not maximised; null until first remembered (use the default window).</summary>
    public WindowBounds? Window { get; init; }
    public bool WindowMaximised { get; init; }
    /// <summary>240 to 480 (DESIGN.md 1.11).</summary>
    public double SideMenuWidth { get; init; } = 300;
    /// <summary>The user's own choice, not the automatic hiding in narrow windows.</summary>
    public bool SideMenuShown { get; init; } = true;
    /// <summary>Share of the height that the folder list gets, 0 to 1.</summary>
    public double SplitRatio { get; init; } = 0.5;
    public SideMenuTab SideMenuTab { get; init; } = SideMenuTab.Liked;
    /// <summary>The IDs of the playlists that show their videos in the Playlists tab.</summary>
    public IReadOnlyList<string> OpenPlaylists { get; init; } = [];
    /// <summary>0 to 1.</summary>
    public double Volume { get; init; } = 1;
    public bool Muted { get; init; }
    public bool FullscreenControls { get; init; }
    public SettingsSection LastSettingsSection { get; init; } = SettingsSection.Playback;
    /// <summary>Null until the settings window has been moved (centre it on the main window).</summary>
    public WindowPoint? SettingsWindow { get; init; }

    /// <summary>Every action, with its key or null; never with a clash. Change it through KeyBindings.</summary>
    public IReadOnlyDictionary<PlayerAction, KeyCombo?> Keys { get; init; } = KeyRules.Defaults();
}

/// <summary>Holds the settings and keeps them in settings.json. Changes are written about 0.3 s after the last one.</summary>
public sealed partial class SettingsStore : IDisposable
{
    // Written by 0.9.0 only: read where it says so below, and taken out of the file with the next change.
    private static readonly string[] OldNames = ["saveFolder", "saveFormat", "lastSettingsPane", "keys"];

    private readonly DefaultFolders _defaults;
    private readonly object _gate = new();
    private readonly JsonObject _file; // as loaded, so that fields of a newer version survive
    private readonly DelayedSave _save;
    private AppSettings _current;

    /// <param name="dataFolder">Where settings.json lives; created when needed.</param>
    /// <param name="defaults">Used until the user chooses folders; see AppFolders.Defaults.</param>
    public SettingsStore(string dataFolder, DefaultFolders defaults)
    {
        _defaults = defaults;
        string path = Path.Combine(dataFolder, "settings.json");
        _file = SafeFile.Read(path) ?? [];
        _current = FromJson(_file);
        _save = new DelayedSave(path, 300, ToJson);
    }

    /// <summary>The settings right now. An unchanging snapshot, safe to read from any thread.</summary>
    public AppSettings Current { get { lock (_gate) return _current; } }

    /// <summary>Raised on the thread that called Update, after a real change.</summary>
    public event EventHandler? Changed;

    /// <summary>The last error while writing the file, or null. Writing is tried again by itself.</summary>
    public Exception? LastSaveError => _save.LastError;

    /// <summary>Example: store.Update(s => s with { Muted = true }). Values that are not allowed become the default.</summary>
    public void Update(Func<AppSettings, AppSettings> change)
    {
        lock (_gate)
        {
            var next = InRange(change(_current), _current.Keys);
            if (next == _current) return;
            _current = next;
        }
        _save.Schedule();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Writes unsaved changes now. False when that failed.</summary>
    public bool Flush() => _save.Flush();

    public void Dispose() => _save.Dispose();

    /// <param name="checkedKeys">Keys that are known to be complete and free of clashes.</param>
    private AppSettings InRange(AppSettings s, IReadOnlyDictionary<PlayerAction, KeyCombo?>? checkedKeys)
    {
        var d = Defaults;
        return s with
        {
            SkipBackSeconds = AppSettings.SkipChoices.Contains(s.SkipBackSeconds) ? s.SkipBackSeconds : d.SkipBackSeconds,
            SkipForwardSeconds = AppSettings.SkipChoices.Contains(s.SkipForwardSeconds) ? s.SkipForwardSeconds : d.SkipForwardSeconds,
            Repeat = Known(s.Repeat, d.Repeat),
            Theme = Known(s.Theme, d.Theme),
            Accent = Known(s.Accent, d.Accent),
            Tags = s.Tags ?? d.Tags,
            TextSize = AppSettings.TextSizes.Contains(s.TextSize) ? s.TextSize : d.TextSize,
            BarSize = Clamp(s.BarSize, AppSettings.MinBarSize, AppSettings.MaxBarSize, d.BarSize),
            TimelineLabel = Known(s.TimelineLabel, d.TimelineLabel),
            LastWorkspace = s.LastWorkspace is { Length: > 0 } ? s.LastWorkspace : d.LastWorkspace,
            BufferGb = s.BufferGb is double gb && double.IsFinite(gb) && gb > 0 ? gb : null,
            SaveMode = Known(s.SaveMode, d.SaveMode),
            StandardDepth = Known(s.StandardDepth, d.StandardDepth),
            PicturesFolder = s.PicturesFolder is { Length: > 0 } ? s.PicturesFolder : d.PicturesFolder,
            HdrFolder = s.HdrFolder is { Length: > 0 } ? s.HdrFolder : d.HdrFolder,
            ClipsFolder = s.ClipsFolder is { Length: > 0 } ? s.ClipsFolder : d.ClipsFolder,
            SideMenuWidth = Clamp(s.SideMenuWidth, 240, 480, 300),
            SplitRatio = Clamp(s.SplitRatio, 0, 1, 0.5),
            SideMenuTab = Known(s.SideMenuTab, d.SideMenuTab),
            OpenPlaylists = s.OpenPlaylists ?? [],
            Volume = Clamp(s.Volume, 0, 1, 1),
            LastSettingsSection = Known(s.LastSettingsSection, d.LastSettingsSection),
            Window = s.Window is { } w && AllFinite(w.Left, w.Top, w.Width, w.Height) && w.Width > 0 && w.Height > 0 ? w : null,
            SettingsWindow = s.SettingsWindow is { } p && AllFinite(p.Left, p.Top) ? p : null,
            Keys = ReferenceEquals(s.Keys, checkedKeys) ? s.Keys : KeyRules.Complete(s.Keys ?? KeyRules.Defaults()),
        };
    }

    private AppSettings Defaults => new()
        { PicturesFolder = _defaults.Pictures, HdrFolder = _defaults.Hdr, ClipsFolder = _defaults.Clips };

    private static T Known<T>(T value, T fallback) where T : struct, Enum => Enum.IsDefined(value) ? value : fallback;

    private static double Clamp(double value, double min, double max, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, min, max) : fallback;

    private static bool AllFinite(params double[] values) => values.All(double.IsFinite);

    // Each field is read on its own: one bad value costs only that field.
    private AppSettings FromJson(JsonObject file)
    {
        var d = Defaults;
        var bar = file["bar"] as JsonObject ?? [];
        string? oldFormat = Get<string>(file, "saveFormat"); // 0.9.0: Sdr8, Sdr16 or HdrPng
        return InRange(d with
        {
            SkipBackSeconds = Get<int?>(file, "skipBackSeconds") ?? d.SkipBackSeconds,
            SkipForwardSeconds = Get<int?>(file, "skipForwardSeconds") ?? d.SkipForwardSeconds,
            SubtitlesByDefault = Get<bool?>(file, "subtitlesByDefault") ?? d.SubtitlesByDefault,
            SmartReset = Get<bool?>(file, "smartReset") ?? d.SmartReset,
            ViewInHdr = Get<bool?>(file, "viewInHdr") ?? d.ViewInHdr,
            Repeat = GetEnum(file, "repeat", d.Repeat),
            Theme = GetEnum(file, "theme", d.Theme),
            Accent = GetEnum(file, "accent", d.Accent),
            Bar = new BarParts(
                Get<bool?>(bar, "frameScrubbing") ?? d.Bar.FrameScrubbing, Get<bool?>(bar, "frameStamp") ?? d.Bar.FrameStamp,
                Get<bool?>(bar, "panAndZoom") ?? d.Bar.PanAndZoom, Get<bool?>(bar, "clipOptions") ?? d.Bar.ClipOptions),
            Tags = TagSet.FromJson(file["tags"] as JsonObject),
            TextSize = Get<int?>(file, "textSize") ?? d.TextSize,
            BarSize = Get<double?>(file, "barSize") ?? d.BarSize,
            ReadoutsFollowBar = Get<bool?>(file, "readoutsFollowBar") ?? d.ReadoutsFollowBar,
            TimelineLabel = GetEnum(file, "timelineLabel", d.TimelineLabel),
            WorkspacesOn = Get<bool?>(file, "workspacesOn") ?? d.WorkspacesOn,
            LastWorkspace = Get<string>(file, "lastWorkspace") ?? d.LastWorkspace,
            BufferGb = Get<double?>(file, "bufferGb"),
            SaveMode = GetEnum(file, "saveMode", oldFormat == "HdrPng" ? SaveMode.Hdr : d.SaveMode),
            StandardDepth = (StandardDepth)(Get<int?>(file, "standardDepth") ?? (oldFormat == "Sdr16" ? 16 : 8)),
            PicturesFolder = Get<string>(file, "picturesFolder") ?? Get<string>(file, "saveFolder") ?? "",
            HdrFolder = Get<string>(file, "hdrFolder") ?? "",
            ClipsFolder = Get<string>(file, "clipsFolder") ?? "",
            Window = file["window"] is JsonObject w
                ? new WindowBounds(GetNumber(w, "left"), GetNumber(w, "top"), GetNumber(w, "width"), GetNumber(w, "height"))
                : null,
            WindowMaximised = Get<bool?>(file, "windowMaximised") ?? d.WindowMaximised,
            SideMenuWidth = Get<double?>(file, "sideMenuWidth") ?? d.SideMenuWidth,
            SideMenuShown = Get<bool?>(file, "sideMenuShown") ?? d.SideMenuShown,
            SplitRatio = Get<double?>(file, "splitRatio") ?? d.SplitRatio,
            SideMenuTab = GetEnum(file, "sideMenuTab", d.SideMenuTab),
            OpenPlaylists = GetTexts(file, "openPlaylists"),
            Volume = Get<double?>(file, "volume") ?? d.Volume,
            Muted = Get<bool?>(file, "muted") ?? d.Muted,
            FullscreenControls = Get<bool?>(file, "fullscreenControls") ?? d.FullscreenControls,
            LastSettingsSection = GetEnum(file, "lastSettingsSection", d.LastSettingsSection),
            SettingsWindow = file["settingsWindow"] is JsonObject p
                ? new WindowPoint(GetNumber(p, "left"), GetNumber(p, "top"))
                : null,
            // The keys of 0.9.0 ("keys") are not carried over: the new defaults apply.
            Keys = ReadKeys(file["shortcuts"] as JsonObject ?? []),
        }, null);
    }

    private JsonObject ToJson()
    {
        var s = Current;
        foreach (string name in OldNames) _file.Remove(name);
        _file["version"] = 2;
        _file["skipBackSeconds"] = s.SkipBackSeconds;
        _file["skipForwardSeconds"] = s.SkipForwardSeconds;
        _file["subtitlesByDefault"] = s.SubtitlesByDefault;
        _file["smartReset"] = s.SmartReset;
        _file["viewInHdr"] = s.ViewInHdr;
        _file["repeat"] = s.Repeat.ToString();
        _file["theme"] = s.Theme.ToString();
        _file["accent"] = s.Accent.ToString();
        _file["bar"] = new JsonObject
        {
            ["frameScrubbing"] = s.Bar.FrameScrubbing, ["frameStamp"] = s.Bar.FrameStamp,
            ["panAndZoom"] = s.Bar.PanAndZoom, ["clipOptions"] = s.Bar.ClipOptions,
        };
        _file["tags"] = s.Tags.ToJson();
        _file["textSize"] = s.TextSize;
        _file["barSize"] = s.BarSize;
        _file["readoutsFollowBar"] = s.ReadoutsFollowBar;
        _file["timelineLabel"] = s.TimelineLabel.ToString();
        _file["workspacesOn"] = s.WorkspacesOn;
        _file["lastWorkspace"] = s.LastWorkspace;
        _file["bufferGb"] = s.BufferGb;
        _file["saveMode"] = s.SaveMode.ToString();
        _file["standardDepth"] = (int)s.StandardDepth;
        // A folder that is still the default is not stored, so it follows the PC it runs on.
        _file["picturesFolder"] = s.PicturesFolder == _defaults.Pictures ? null : s.PicturesFolder;
        _file["hdrFolder"] = s.HdrFolder == _defaults.Hdr ? null : s.HdrFolder;
        _file["clipsFolder"] = s.ClipsFolder == _defaults.Clips ? null : s.ClipsFolder;
        _file["window"] = s.Window is { } w
            ? new JsonObject { ["left"] = w.Left, ["top"] = w.Top, ["width"] = w.Width, ["height"] = w.Height }
            : null;
        _file["windowMaximised"] = s.WindowMaximised;
        _file["sideMenuWidth"] = s.SideMenuWidth;
        _file["sideMenuShown"] = s.SideMenuShown;
        _file["splitRatio"] = s.SplitRatio;
        _file["sideMenuTab"] = s.SideMenuTab.ToString();
        var open = new JsonArray();
        foreach (string id in s.OpenPlaylists) open.Add((JsonNode?)id);
        _file["openPlaylists"] = open;
        _file["volume"] = s.Volume;
        _file["muted"] = s.Muted;
        _file["fullscreenControls"] = s.FullscreenControls;
        _file["lastSettingsSection"] = s.LastSettingsSection.ToString();
        _file["settingsWindow"] = s.SettingsWindow is { } p ? new JsonObject { ["left"] = p.Left, ["top"] = p.Top } : null;

        if (_file["shortcuts"] is not JsonObject keys) _file["shortcuts"] = keys = [];
        foreach (var (action, combo) in s.Keys)
            keys[action.ToString()] = combo is KeyCombo key
                ? new JsonObject { ["vk"] = key.Vk, ["modifiers"] = key.Modifiers.ToString() }
                : null;
        return _file;
    }

    private static Dictionary<PlayerAction, KeyCombo?> ReadKeys(JsonObject keys)
    {
        var stored = new Dictionary<PlayerAction, KeyCombo?>();
        foreach (var info in PlayerActions.All)
        {
            if (!keys.TryGetPropertyValue(info.Action.ToString(), out var node)) continue;
            if (node is null) stored[info.Action] = null; // the user chose "None"
            else if (node is JsonObject o && Get<int?>(o, "vk") is int vk
                     && Enum.TryParse(Get<string>(o, "modifiers") ?? "None", out KeyModifiers modifiers))
                stored[info.Action] = new KeyCombo(vk, modifiers);
        }
        return stored;
    }

    private static T? Get<T>(JsonObject from, string name) =>
        from[name] is JsonValue value && value.TryGetValue(out T? result) ? result : default;

    private static IReadOnlyList<string> GetTexts(JsonObject from, string name)
    {
        string[] texts = from[name] is JsonArray array ? [.. array.Select(n => n is JsonValue v && v.TryGetValue(out string? text) ? text : null).OfType<string>()] : [];
        return texts.Length == 0 ? [] : texts;
    }

    private static double GetNumber(JsonObject from, string name) => Get<double?>(from, name) ?? double.NaN;

    private static T GetEnum<T>(JsonObject from, string name, T fallback) where T : struct, Enum =>
        Enum.TryParse(Get<string>(from, name), out T value) && Enum.IsDefined(value) ? value : fallback;
}
