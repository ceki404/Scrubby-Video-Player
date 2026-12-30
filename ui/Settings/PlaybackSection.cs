using System.Windows;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>Settings → Playback (DESIGN.md 6.4).</summary>
internal sealed class PlaybackSection : SectionView
{
    private readonly SettingsContext _context;
    private readonly Row _monitor = new() { Title = "This monitor", Value = "" };

    public PlaybackSection(SettingsContext context) : base(SettingsSection.Playback)
    {
        _context = context;
        var settings = context.Settings;
        var skips = AppSettings.SkipChoices.Select(seconds => (SettingsText.Seconds(seconds), seconds)).ToList();
        SkipBack = SettingsParts.Choice("Skip back", skips, seconds => settings.Update(s => s with { SkipBackSeconds = seconds }));
        SkipForward = SettingsParts.Choice("Skip forward", skips, seconds => settings.Update(s => s with { SkipForwardSeconds = seconds }));
        Subtitles.Toggled += (_, _) => settings.Update(s => s with { SubtitlesByDefault = Subtitles.IsOn });
        SmartReset.Toggled += (_, _) => settings.Update(s => s with { SmartReset = SmartReset.IsOn });
        ViewInHdr.Toggled += (_, _) => settings.Update(s => s with { ViewInHdr = ViewInHdr.IsOn });

        BarSetup.Click += (_, _) => context.OpenBarSetup();
        Add(new Block { Title = "Skipping", Rows = { SkipBack, SkipForward, BarSetup }, Note = "How far the skip keys jump. A playing video keeps playing." });
        Add(new Block
        {
            Title = "Subtitles", Rows = { SettingsParts.SwitchRow("Show subtitles when a video has them", Subtitles) },
            Note = "Subtitles come from the video file or from a subtitle file with the same name next to it. You can switch them for each video in the … menu.",
        });
        Add(new Block
        {
            Title = "Resetting the view", Rows = { SettingsParts.SwitchRow("Smart reset", SmartReset) },
            Note = "With this on, pressing a reset key a second time brings the previous view back, as long as you did not move the picture in between.",
        });
        Add(new Block
        {
            Title = "HDR", Rows = { SettingsParts.SwitchRow("View in HDR", ViewInHdr), _monitor },
            Note = "HDR videos are shown in HDR when the monitor is in HDR mode. With this off, they are shown in standard colours.",
        });
        Refresh();
    }

    public DropDown SkipBack { get; }
    public DropDown SkipForward { get; }
    /// <summary>The way to Control bar setup from here: the same row as in Appearance.</summary>
    public Row BarSetup { get; } = new() { Title = SettingsIndex.BarSetupTitle, Value = "", ShowsChevron = true, IsClickable = true };
    public Switch Subtitles { get; } = new();
    public Switch SmartReset { get; } = new();
    public Switch ViewInHdr { get; } = new();
    public string MonitorText => _monitor.Value ?? "";

    public override void Refresh()
    {
        var s = _context.Settings.Current;
        SkipBack.SelectedValue = s.SkipBackSeconds;
        SkipForward.SelectedValue = s.SkipForwardSeconds;
        BarSetup.Value = SettingsText.BarCount(s.Bar);
        Subtitles.IsOn = s.SubtitlesByDefault;
        SmartReset.IsOn = s.SmartReset;
        ViewInHdr.IsOn = s.ViewInHdr;
        _monitor.Value = _context.MonitorHdr switch { MonitorHdr.On => "HDR is on", MonitorHdr.Off => "HDR is off", _ => "No HDR" };
    }

    public override RevealTarget? Target(SettingLine line) => line.Id switch
    {
        SettingId.SkipBack => new(SkipBack, Inside: true),
        SettingId.SkipForward => new(SkipForward, Inside: true),
        SettingId.BarSetupLink => new(BarSetup, Inside: true),
        SettingId.SubtitlesByDefault => new(Subtitles, Radius: -1),
        SettingId.SmartReset => new(SmartReset, Radius: -1),
        SettingId.ViewInHdr => new(ViewInHdr, Radius: -1),
        _ => null,
    };
}

/// <summary>Settings → About (DESIGN.md 6.12, text from SPEC V14).</summary>
internal sealed class AboutSection : SectionView
{
    public const string Why = "I made this app because I needed a tool to pull single frames out of videos. Everything else I tried worked, "
        + "but it lagged and was awkward to use and set up. This app lets me put as much of my PC's power into it as I like, so it runs as fast as I want.";
    public const string Ai = "This app was coded entirely with AI. I am not a software engineer. I made it for my own use, and that is all there is to it. "
        + "If you have a suggestion or find a bug, please let me know on GitHub. If you would rather not use AI-made apps, feel free to explore software from other makers.";
    public const string BuiltOn = "Built on FFmpeg (LGPL) and Roboto (Apache 2.0).";

    public AboutSection() : base(SettingsSection.About)
    {
        GitHub = new Link { Text = AppInfo.Author + " on GitHub", Kind = LinkKind.External, Url = AppInfo.GitHubUrl };
        Facts = Add(new Block
        {
            Title = "About", Link = GitHub,
            Rows =
            {
                new Row { Title = AppInfo.Name, Value = "Version " + AppInfo.Version }, new Row { Title = "Made by", Value = AppInfo.Author },
                new Row { Title = "Coded with AI", Value = "Yes" }, new Row { Title = "Uses AI to run", Value = "No" },
            },
        });
        Add(new ProseBlock { Title = "Why I made this", Paragraphs = [Why] });
        Add(new ProseBlock { Paragraphs = [Ai] });
        var built = SettingsParts.Text(BuiltOn, "caption", "text-muted");
        built.Margin = new Thickness(Metrics.Space4, Metrics.Space2, Metrics.Space4, 0);
        built.TextWrapping = TextWrapping.Wrap;
        Children.Add(built);
    }

    public Block Facts { get; }
    public Link GitHub { get; }

    public override RevealTarget? Target(SettingLine line) => new(Facts.RowsPanel, Focus: false, Inside: true, Radius: Metrics.RadiusLg.TopLeft);
}
