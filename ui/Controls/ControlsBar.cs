using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>
/// The bar below the video (DESIGN.md section 4), 96 high at its normal size: the timeline with its two clocks, and the button row laid
/// out by the one rule of 4.6 (BarLayout.Place in core). Buttons only raise events; the window sets the states.
/// CreatePreview makes the same bar as a picture for Settings → Control bar setup.
/// </summary>
public sealed class ControlsBar : UserControl
{
    /// <summary>The width the preview in the settings is laid out at (DESIGN.md 6.6).</summary>
    public const double PreviewWidth = 880;

    private const double SavedSeconds = 1.2;
    // DESIGN.md 4.1, at 100 %: label zone 20, timeline row 24, then 8 above the 32 high controls and 12 below them.
    private const double AboveControls = 8, BelowControls = 12, ControlHeight = 32, ClockHeight = 18, ClockGap = 8;
    /// <summary>The least height of the stamp's box for its text at 100 %.</summary>
    private const double LeastStampHeight = 24;
    /// <summary>What stands beside the stamp in the left half of the narrowest bar: the edge, Mute, Repeat, half of the three play buttons and the gaps.</summary>
    private const double BesideStamp = BarMetrics.Padding + 2 * BarMetrics.Button + 3 * BarMetrics.BetweenGroups + (3 * BarMetrics.Button + 2 * BarMetrics.InGroup) / 2;

    private static readonly DependencyProperty TextScaleProperty = DependencyProperty.Register("TextScale", typeof(double), typeof(ControlsBar),
        new PropertyMetadata(1.0, (d, _) => ((ControlsBar)d)._row.InvalidateMeasure()));

    private readonly Dictionary<BarItem, FrameworkElement> _items;
    private readonly Dictionary<IconButton, string> _colours = [];
    private readonly Row _row;
    private IFrameTimeline? _video;
    private BarParts _parts = BarParts.Default;
    private BarLayout _layout = BarLayout.For(BarParts.Default);
    private TimelineLabel _label;
    private LoopRange? _loop;
    private RepeatMode _repeat;
    private double _barSize = 100, _scale = 1, _readoutScale = 1;
    private bool _readoutsFollowBar = true;
    private bool _hasVideo, _playing, _liked, _canResetPan, _canResetZoom, _fullscreen, _canGoPrevious, _canGoNext, _canSaveClips = true, _moreOpen, _typing;

    public ControlsBar() : this(preview: false) { }

    private ControlsBar(bool preview)
    {
        IsPreview = preview;
        Focusable = false;
        RepeatButton = Button(new ValueButton(), "Repeat: off", PlayerAction.Repeat, () => RepeatClicked, "repeat");
        PreviousButton = Button("Previous video", PlayerAction.PreviousVideo, () => PreviousClicked, "previous");
        PlayPauseButton = Button("Play", PlayerAction.PlayPause, () => PlayPauseClicked, "play");
        NextButton = Button("Next video", PlayerAction.NextVideo, () => NextClicked, "next");
        LoopRangeButton = Button("Loop range", PlayerAction.LoopRange, () => LoopRangeClicked, "loop-range");
        SaveClipButton = new ClipButton { Label = "Save clip" };
        SaveClipButton.Click += (_, _) => (SaveClipButton.IsSaving ? CancelClipClicked : SaveClipClicked)?.Invoke(this, EventArgs.Empty);
        SaveClipButton.PercentShown += (_, _) => ShowClip();
        SaveFrameButton = Button("Save frame", PlayerAction.SaveFrame, () => SaveFrameClicked, "camera");
        LikeButton = Button("Like", PlayerAction.Like, () => LikeClicked, "heart");
        RotateButton = Button("Rotate", PlayerAction.Rotate, () => RotateClicked, "rotate");
        ResetPanButton = Button("Reset pan", PlayerAction.ResetPan, () => ResetPanClicked, "reset-pan");
        ResetZoomButton = Button("Reset zoom", PlayerAction.ResetZoom, () => ResetZoomClicked, "reset-zoom");
        FullscreenButton = Button("Fullscreen", PlayerAction.Fullscreen, () => FullscreenClicked, "fullscreen");
        MoreButton = new IconButton { Label = "More", Icon = "more" };
        MoreButton.Click += (_, _) => MoreClicked?.Invoke(this, MoreButton.TransformToAncestor(this).TransformBounds(new Rect(MoreButton.RenderSize)));

        _items = new()
        {
            [BarItem.Volume] = Volume, [BarItem.FrameStamp] = Readout, [BarItem.Repeat] = RepeatButton, [BarItem.Previous] = PreviousButton,
            [BarItem.PlayPause] = PlayPauseButton, [BarItem.Next] = NextButton, [BarItem.LoopRange] = LoopRangeButton, [BarItem.SaveClip] = SaveClipButton,
            [BarItem.SaveFrame] = SaveFrameButton, [BarItem.Like] = LikeButton, [BarItem.Rotate] = RotateButton, [BarItem.ResetPan] = ResetPanButton,
            [BarItem.ResetZoom] = ResetZoomButton, [BarItem.Fullscreen] = FullscreenButton, [BarItem.More] = MoreButton,
        };
        // In the order of the Tab key (DESIGN.md 13.2).
        _row = new Row(this);
        Theme.KeepTextSize(_row); // the bar scales its text itself, see Fit
        foreach (var part in new FrameworkElement[] { Timeline, RunningTime, TimeLeft }.Concat(Enum.GetValues<BarItem>().Select(i => _items[i]))) _row.Children.Add(part);
        _row.SetResourceReference(Panel.BackgroundProperty, "bg");
        _row.SetResourceReference(StyleProperty, "surface");
        Content = _row;

        Readout.JumpOpening += (_, _) => ShowStampForTyping(true);
        Readout.JumpClosed += (_, _) => ShowStampForTyping(false);
        Timeline.LoopChanged += (_, range) =>
        {
            _loop = range; // the handle belongs to the user while it is dragged
            ShowStates();
        };
        ShowStates();
        if (preview) BecomePreview();
        else SetResourceReference(TextScaleProperty, "text-scale");
    }

    /// <summary>
    /// The bar as a picture for Settings → Control bar setup (DESIGN.md 6.6): the same control, laid out at the given
    /// width in the current theme, showing the sample state; not clickable, not focusable, without tooltips and hidden
    /// from screen readers. ShowPreview tells it what to draw. The settings page scales it to fit its card.
    /// </summary>
    public static ControlsBar CreatePreview(double width = PreviewWidth) => new(preview: true) { Width = width };

    public event EventHandler? PlayPauseClicked, SaveFrameClicked, LikeClicked, RotateClicked, ResetPanClicked, ResetZoomClicked, FullscreenClicked;
    public event EventHandler? RepeatClicked, PreviousClicked, NextClicked, LoopRangeClicked;
    /// <summary>Save clip was clicked while no clip is being saved / while one is (the progress ring): start it / cancel it.</summary>
    public event EventHandler? SaveClipClicked, CancelClipClicked;
    /// <summary>The "…" button was clicked. The rectangle is the button's place inside the bar; MoreButton is the element itself.</summary>
    public event EventHandler<Rect>? MoreClicked;

    /// <summary>The timeline. Its events tell of drags of the thumb and of the loop handles; LoopChanged of a moved handle.</summary>
    public TimelineBar Timeline { get; } = new();
    /// <summary>The clock on either side of the timeline.</summary>
    public ClockText RunningTime { get; } = new(countsDown: false);
    public ClockText TimeLeft { get; } = new(countsDown: true);
    /// <summary>Mute button, slider and their rules; also ToggleMute and Step for the keys.</summary>
    public VolumeControl Volume { get; } = new();
    /// <summary>The stamp with its jump box.</summary>
    public PositionReadout Readout { get; } = new();
    public IconButton RepeatButton { get; }
    public IconButton PreviousButton { get; }
    public IconButton PlayPauseButton { get; }
    public IconButton NextButton { get; }
    public IconButton LoopRangeButton { get; }
    public ClipButton SaveClipButton { get; }
    public IconButton SaveFrameButton { get; }
    public IconButton LikeButton { get; }
    public IconButton RotateButton { get; }
    public IconButton ResetPanButton { get; }
    public IconButton ResetZoomButton { get; }
    public IconButton FullscreenButton { get; }
    public IconButton MoreButton { get; }

    public bool IsPreview { get; }
    public bool HasVideo => _hasVideo;
    public bool IsPlaying { get => _playing; set { _playing = value; ShowStates(); } }
    public bool IsLiked { get => _liked; set { _liked = value; ShowStates(); } }
    /// <summary>False while the pan is at its reset value and smart reset has nothing to bring back.</summary>
    public bool CanResetPan { get => _canResetPan; set { _canResetPan = value; ShowStates(); } }
    public bool CanResetZoom { get => _canResetZoom; set { _canResetZoom = value; ShowStates(); } }
    /// <summary>The Repeat button's look: off (greyed, but it works), one video, whole list.</summary>
    public RepeatMode Repeat { get => _repeat; set { _repeat = value; ShowStates(); } }
    /// <summary>False at the first video of the list being played, unless Repeat is "whole list".</summary>
    public bool CanGoPrevious { get => _canGoPrevious; set { _canGoPrevious = value; ShowStates(); } }
    public bool CanGoNext { get => _canGoNext; set { _canGoNext = value; ShowStates(); } }
    /// <summary>False when no video encoder was found on this PC: Save clip is disabled and says why.</summary>
    public bool CanSaveClips { get => _canSaveClips; set { _canSaveClips = value; ShowStates(); } }
    /// <summary>While the "…" menu is open the More button keeps its pressed fill.</summary>
    public bool IsMoreOpen { get => _moreOpen; set { _moreOpen = value; ShowMore(); } }

    /// <summary>In fullscreen the bar is always in the dark theme's colours (DESIGN.md 3.11); the button shows the way out.</summary>
    public bool IsFullscreen
    {
        get => _fullscreen;
        set
        {
            _fullscreen = value;
            if (!IsPreview)
            {
                if (value) Theme.KeepDark(this);
                else Theme.FollowTheme(this);
            }
            ShowStates();
        }
    }

    /// <summary>
    /// The loop range of the open video (null or LoopRange.None = none yet): the band and handles on the timeline, the
    /// Loop range button's look, and whether Save clip can be used. Forgotten when another video is set. While a
    /// handle is dragged the timeline holds the newest range (Timeline.LoopChanged).
    /// </summary>
    public LoopRange? Loop
    {
        get => _loop;
        set
        {
            _loop = value;
            ShowLoop();
            ShowStates();
        }
    }

    /// <summary>
    /// Null = no clip is being saved. Otherwise the share that is done, 0 to 1: Save clip shows the progress ring and a
    /// click on it raises CancelClipClicked. May be set as often as wanted; the ring is drawn at most four times a second.
    /// </summary>
    public double? ClipProgress { get => SaveClipButton.Progress; set => SaveClipButton.Progress = value; }

    /// <summary>The switches of Settings → Control bar setup: which parts are on the bar. The rest closes up at once.</summary>
    public BarParts Parts
    {
        get => _parts;
        set
        {
            _parts = value;
            ShowLabelText();
            ShowLayout(BarLayout.For(value), [], ButtonTint.None);
        }
    }

    /// <summary>
    /// The size of the buttons, icons and the timeline in per cent (AppSettings.BarSize). The bar's height follows:
    /// use its ActualHeight. On a bar too narrow for the size it is smaller, so that everything still fits.
    /// </summary>
    public double BarSize
    {
        get => _barSize;
        set
        {
            _barSize = value;
            _row.InvalidateMeasure();
        }
    }

    /// <summary>
    /// The two times, the frame stamp and the label at the timeline handle follow BarSize; false = they follow the
    /// text size (Theme.SetTextSize), like all other text.
    /// </summary>
    public bool ReadoutsFollowBar
    {
        get => _readoutsFollowBar;
        set
        {
            _readoutsFollowBar = value;
            _row.InvalidateMeasure();
        }
    }

    /// <summary>For the tests: the factors in use, of the buttons and of the read-outs.</summary>
    internal (double Bar, double Readouts) Scales => (_scale, _readoutScale);

    /// <summary>What the label at the timeline handle shows (Settings → Appearance). While the frame stamp is off it is always the time.</summary>
    public TimelineLabel TimelineLabel
    {
        get => _label;
        set
        {
            _label = value;
            ShowLabelText();
        }
    }

    /// <summary>The button row as it stands now: every item shown with its place, and what the narrow bar dropped.</summary>
    public BarPlacement Placement => Place(ActualWidth);

    /// <summary>The controls the Tab key stops at, in its order (DESIGN.md 13.2); those not on the bar now are left out.</summary>
    public IEnumerable<FrameworkElement> TabStops =>
        new FrameworkElement[]
        {
            Timeline, Volume.MuteButton, Volume.Slider, Readout.Button, RepeatButton, PreviousButton, PlayPauseButton, NextButton, LoopRangeButton,
            SaveClipButton, SaveFrameButton, LikeButton, RotateButton, ResetPanButton, ResetZoomButton, FullscreenButton, MoreButton,
        }.Where(e => e.IsVisible && e.IsEnabled);

    /// <summary>A video was opened, or null when none is open. Position goes to frame 0; the loop range is forgotten.</summary>
    public void SetVideo(IFrameTimeline? timeline, bool hasSound = true)
    {
        _hasVideo = timeline is { FrameCount: > 0 };
        Readout.Timeline = timeline;
        Timeline.FrameCount = _hasVideo ? timeline!.FrameCount : 0;
        Timeline.Value = 0;
        _video = _hasVideo ? timeline : null;
        RunningTime.Total = TimeLeft.Total = _video?.Locate(_video.FrameCount - 1).Second ?? 0;
        ShowClock(0);
        ShowLabelText();
        Volume.HasSound = !_hasVideo || hasSound;
        _playing = _liked = _canResetPan = _canResetZoom = false;
        _loop = null;
        ShowLoop();
        ShowStates();
        _row.InvalidateMeasure(); // the stamp of another video may be wider
    }

    /// <summary>The frame on screen; cheap enough to call for every frame.</summary>
    public void SetFrame(int frame)
    {
        Readout.Frame = frame;
        Timeline.Value = frame;
        ShowClock(frame);
    }

    /// <summary>The Jump key: the stamp becomes the jump box. A stamp that is switched off appears for the time of typing.</summary>
    public void OpenJumpBox() => Readout.OpenJumpBox();

    /// <summary>A frame was saved: the camera becomes a tick for 1.2 s.</summary>
    public void ShowSaved() => SaveFrameButton.Flash("check", TimeSpan.FromSeconds(SavedSeconds));

    /// <summary>A clip was saved: the progress ring goes and the scissors become a tick for 1.2 s.</summary>
    public void ShowClipSaved()
    {
        ClipProgress = null;
        SaveClipButton.Flash("check", TimeSpan.FromSeconds(SavedSeconds));
    }

    /// <summary>The user just liked the video: fills the heart, at once.</summary>
    public void ShowLiked() => IsLiked = true;

    /// <summary>
    /// What BarLayout.Preview says to draw: that layout, with its tinted items in danger (would be removed) or success
    /// (would be added): buttons, the stamp box, and with the Loop range button the band and its handles. At once.
    /// </summary>
    public void ShowPreview(BarPreview preview) =>
        ShowLayout(preview.Layout, preview.Tinted, preview.Tint switch { BarTint.Removed => ButtonTint.Danger, BarTint.Added => ButtonTint.Success, _ => ButtonTint.None });

    private void ShowLayout(BarLayout layout, IReadOnlyList<BarItem> tinted, ButtonTint tint)
    {
        _layout = layout;
        foreach (var (item, element) in _items)
        {
            var own = tinted.Contains(item) ? tint : ButtonTint.None;
            if (element is KitButton button) button.Tint = own;
            else if (element is PositionReadout stamp) stamp.Tint = own;
            if (item == BarItem.LoopRange) Timeline.LoopTint = own;
        }
        ShowLoop();
        ShowStates();
        _row.InvalidateMeasure();
    }

    /// <summary>With Clip options switched off the band and handles are never shown.</summary>
    private void ShowLoop() => Timeline.Loop = _layout.Has(BarItem.LoopRange) ? _loop : null;

    private void ShowStampForTyping(bool typing)
    {
        _typing = typing;
        if (_layout.Has(BarItem.FrameStamp)) return;
        _row.InvalidateMeasure();
        if (typing) UpdateLayout(); // the box must be there before it gets the focus
    }

    /// <summary>What the label at the timeline handle says; a label that shows now is drawn again.</summary>
    private void ShowLabelText() =>
        Timeline.LabelText = _video is { } video ? frame => PositionLabel.ForTimeline(video, frame, _label, _parts.ShowsFrameStamp) : null;

    private void ShowClock(int frame)
    {
        if (_video != null) RunningTime.Second = TimeLeft.Second = _video.Locate(Math.Clamp(frame, 0, _video.FrameCount - 1)).Second;
    }

    private void ShowStates()
    {
        PlayPauseButton.Icon = _playing ? "pause" : "play";
        PlayPauseButton.Label = _playing ? "Pause" : "Play";
        FullscreenButton.Icon = _fullscreen ? "fullscreen-exit" : "fullscreen";
        FullscreenButton.Label = _fullscreen ? "Leave fullscreen" : "Fullscreen";
        LikeButton.IsIconFilled = _liked;
        LikeButton.Label = _liked ? "Unlike" : "Like";
        LikeButton.Toggled = _liked;
        Colour(LikeButton, _liked ? "like" : "text");
        RepeatButton.Icon = _repeat == RepeatMode.One ? "repeat-one" : "repeat";
        string repeat = _repeat switch { RepeatMode.One => "one video", RepeatMode.All => "whole list", _ => "off" };
        RepeatButton.Label = "Repeat: " + repeat;
        ((ValueButton)RepeatButton).Value = repeat;
        Colour(RepeatButton, _repeat == RepeatMode.Off ? "text-disabled" : "text");
        bool looping = _loop is { IsOn: true } && _layout.Has(BarItem.LoopRange);
        LoopRangeButton.IsOn = looping;
        LoopRangeButton.Toggled = looping;

        Timeline.IsEnabled = PlayPauseButton.IsEnabled = LoopRangeButton.IsEnabled = SaveFrameButton.IsEnabled = LikeButton.IsEnabled = RotateButton.IsEnabled = MoreButton.IsEnabled = _hasVideo;
        PreviousButton.IsEnabled = _hasVideo && _canGoPrevious;
        NextButton.IsEnabled = _hasVideo && _canGoNext;
        ResetPanButton.IsEnabled = _hasVideo && _canResetPan;
        ResetZoomButton.IsEnabled = _hasVideo && _canResetZoom;
        var clocks = _hasVideo ? Visibility.Visible : Visibility.Collapsed;
        if (RunningTime.Visibility != clocks)
        {
            RunningTime.Visibility = TimeLeft.Visibility = clocks;
            _row.InvalidateMeasure();
        }
        ShowClip();
    }

    /// <summary>Save clip: ready, saving (a click cancels), or disabled with the reason as its tooltip.</summary>
    private void ShowClip()
    {
        var button = SaveClipButton;
        bool range = _loop is { IsOn: true };
        button.Label = button.IsSaving ? $"Cancel saving ({button.ShownPercent}\u00A0%)"
            : !_canSaveClips ? "Clips cannot be saved on this PC: no video encoder was found"
            : !range ? "Set a loop range to save a clip"
            : "Save clip";
        button.Action = button.IsSaving ? null : PlayerAction.SaveClip; // the key does nothing while a clip is being saved
        button.IsEnabled = button.IsSaving || (_hasVideo && range && _canSaveClips);
    }

    private void ShowMore()
    {
        if (_moreOpen)
        {
            MoreButton.SetResourceReference(KitButton.HoverFillProperty, Surface.PressedToken(SurfaceKind.Bg));
            if (Fill(MoreButton) is { } fill) fill.SetResourceReference(StateFill.RestFillProperty, Surface.PressedToken(SurfaceKind.Bg));
        }
        else
        {
            MoreButton.ClearValue(KitButton.HoverFillProperty);
            Fill(MoreButton)?.ClearValue(StateFill.RestFillProperty);
        }

        static StateFill? Fill(IconButton button)
        {
            button.ApplyTemplate();
            return button.Template?.FindName("Fill", button) as StateFill;
        }
    }

    /// <summary>The icon's colour, set only when it changes.</summary>
    private void Colour(IconButton button, string token)
    {
        if (_colours.TryGetValue(button, out string? now) && now == token) return;
        _colours[button] = token;
        button.SetResourceReference(ForegroundProperty, token);
    }

    private void BecomePreview()
    {
        IsHitTestVisible = false;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.None);
        foreach (var element in new FrameworkElement[] { Timeline, Volume.MuteButton, Volume.Slider, Readout.Button }.Concat(_items.Values)) element.Focusable = false;

        // The sample state of DESIGN.md 6.6.
        SetVideo(SampleVideo());
        SetFrame(SampleFrame);
        Volume.Volume = 0.65;
        (_repeat, _canGoPrevious, _canGoNext, _canResetPan, _canResetZoom) = (RepeatMode.All, true, true, true, true);
        Loop = LoopRange.None(_video!.FrameCount).SetStart(SampleFrames / 5).SetEnd(SampleFrames * 45 / 100);
    }

    private const int SampleFrames = 5000, SampleFrame = SampleFrames * 24 / 100;

    /// <summary>
    /// A made-up video of 42 seconds whose frame at 24 % of the timeline is m00s10f100: 110 frames in each of the first
    /// ten seconds, then about 122 a second, the last frame exactly at second 42.
    /// </summary>
    private static FrameTimeline SampleVideo()
    {
        var stamps = new long[SampleFrames + 1];
        for (int i = 0; i <= SampleFrames; i++) stamps[i] = i <= 1100 ? i * 10000L / 1100 : 10000 + (i - 1100) * 32000L / (SampleFrames - 1100);
        return new FrameTimeline(stamps, 1, 1000);
    }

    private IconButton Button(string label, PlayerAction action, Func<EventHandler?> clicked, string icon) => Button(new IconButton(), label, action, clicked, icon);

    private IconButton Button(IconButton button, string label, PlayerAction action, Func<EventHandler?> clicked, string icon)
    {
        (button.Label, button.Action, button.Icon) = (label, action, icon);
        button.Click += (_, _) => clicked()?.Invoke(this, EventArgs.Empty);
        return button;
    }

    /// <summary>The control that stands for an item of the button row.</summary>
    internal FrameworkElement Element(BarItem item) => _items[item];

    /// <summary>The rule of 4.6 knows only the sizes of 100 %: it gets the width and the stamp in those, and its places are scaled up again.</summary>
    private BarPlacement Place(double width)
    {
        double stamp = _readoutScale / _scale;
        return (_typing ? _layout.With(BarItem.FrameStamp) : _layout).Place(width / _scale, Readout.BoxWidth * stamp, Readout.TotalExtra * stamp);
    }

    /// <summary>
    /// The scales for a bar this wide. The bar never gets bigger than what leaves it its least width of 624, nor the
    /// read-outs bigger than their half of the bar has room for. Lines and letters are drawn at the size they get:
    /// nothing is a stretched picture.
    /// </summary>
    private void Fit(double width)
    {
        double scale = Math.Min(_barSize / 100, Math.Max(width / BarMetrics.MinWidth, 1));
        double readouts = scale;
        if (!_readoutsFollowBar)
            readouts = Math.Min((double)GetValue(TextScaleProperty), Math.Max(scale, (width / 2 - BesideStamp * scale) / Readout.BoxWidth));
        if (scale == _scale && readouts == _readoutScale) return;
        (_scale, _readoutScale) = (scale, readouts);
        var (bar, text) = (new ScaleTransform(scale, scale), new ScaleTransform(readouts, readouts));
        foreach (var element in _items.Values) element.LayoutTransform = element == Readout ? text : bar;
        Timeline.LayoutTransform = bar;
        RunningTime.LayoutTransform = TimeLeft.LayoutTransform = text;
        Timeline.LabelScale = readouts / scale;
        Readout.BoxHeight = StampHeight / readouts;
    }

    /// <summary>How high the stamp stands on the bar; the row of the buttons is as high.</summary>
    private double StampHeight => Math.Max(ControlHeight * _scale, LeastStampHeight * _readoutScale);
    private double ControlTop => (Timeline.Height + AboveControls) * _scale;

    protected override AutomationPeer OnCreateAutomationPeer() => IsPreview ? new HiddenPeer(this) : base.OnCreateAutomationPeer();

    /// <summary>The preview is a picture: screen readers do not find it or anything in it.</summary>
    private sealed class HiddenPeer(ControlsBar owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override List<AutomationPeer>? GetChildrenCore() => null;
        protected override bool IsControlElementCore() => false;
        protected override bool IsContentElementCore() => false;
    }

    /// <summary>An icon button that tells screen readers its state as a value: Repeat.</summary>
    private sealed class ValueButton : IconButton
    {
        public ValueButton() => SetResourceReference(StyleProperty, "icon-button"); // a derived class gets no style by itself

        public string Value { get; set; } = "";

        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        private sealed class Peer(ValueButton owner) : ButtonAutomationPeer(owner), IValueProvider
        {
            public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.Value ? this : base.GetPattern(pattern);
            public string Value => ((ValueButton)Owner).Value;
            public bool IsReadOnly => true;
            public void SetValue(string value) => throw new InvalidOperationException();
        }
    }

    /// <summary>
    /// Timeline row and button row. The places of the buttons come from BarLayout.Place, the same for the real bar and
    /// the preview; here they are only set on whole screen pixels. Nothing is ever animated.
    /// </summary>
    private sealed class Row(ControlsBar bar) : Panel
    {
        protected override Size MeasureOverride(Size available)
        {
            double width = double.IsInfinity(available.Width) ? Metrics.WindowWidth : available.Width;
            bar.Fit(width);
            var placement = bar.Place(width);
            foreach (var (item, element) in bar._items)
            {
                var visibility = placement[item] is null ? Visibility.Collapsed : Visibility.Visible;
                if (element.Visibility != visibility) element.Visibility = visibility;
            }
            if (bar.Volume.ShowsSlider != placement.ShowsVolumeSlider) bar.Volume.ShowsSlider = placement.ShowsVolumeSlider;
            if (bar.Readout.ShowsTotal != placement.ShowsTotal) bar.Readout.ShowsTotal = placement.ShowsTotal;
            foreach (var slot in placement.Slots) bar._items[slot.Item].Measure(new Size(slot.Width * bar._scale, bar.StampHeight));
            var any = new Size(double.PositiveInfinity, double.PositiveInfinity);
            bar.RunningTime.Measure(any);
            bar.TimeLeft.Measure(any);
            bar.Timeline.Measure(new Size(width, double.PositiveInfinity));
            return new Size(width, Math.Round(bar.ControlTop + bar.StampHeight + BelowControls * bar._scale));
        }

        protected override Size ArrangeOverride(Size size)
        {
            double pixels = VisualTreeHelper.GetDpi(this).DpiScaleX, scale = bar._scale;
            double Snap(double x) => Math.Round(x * pixels) / pixels;

            // Each zone is moved as a whole onto screen pixels (the centre zone by Play/Pause, the right zone by More),
            // so the gaps inside a zone stay exactly 4 and 12 at every scaling.
            var placement = bar.Place(size.Width);
            double Shift(BarItem anchor) => placement[anchor] is { } slot ? Snap(slot.X * scale) - slot.X * scale : 0;
            double centre = Shift(BarItem.PlayPause), end = Shift(BarItem.More);
            foreach (var slot in placement.Slots)
            {
                if (bar._items[slot.Item] is not { Visibility: Visibility.Visible } element) continue;
                var group = BarLayout.GroupOf(slot.Item);
                double shift = group <= BarGroup.Stamp ? 0 : group <= BarGroup.Clip ? centre : end;
                double height = slot.Item == BarItem.FrameStamp ? bar.StampHeight : ControlHeight * scale;
                element.Arrange(new Rect(slot.X * scale + shift, bar.ControlTop + (bar.StampHeight - height) / 2, slot.Width * scale, height));
            }

            // Left clock · 8 · timeline · 8 · right clock; with no video the timeline takes the full width.
            double edge = BarMetrics.Padding * scale, left = edge, right = size.Width - edge;
            if (bar.RunningTime.Visibility == Visibility.Visible)
            {
                double running = bar.RunningTime.DesiredSize.Width, remaining = bar.TimeLeft.DesiredSize.Width, height = ClockHeight * bar._readoutScale, top = bar.Timeline.Middle * scale - height / 2;
                bar.RunningTime.Arrange(new Rect(left, top, running, height));
                bar.TimeLeft.Arrange(new Rect(Math.Max(right - remaining, left), top, remaining, height));
                left = Snap(left + running + ClockGap * scale);
                right = Snap(right - remaining - ClockGap * scale);
            }
            bar.Timeline.Arrange(new Rect(left, 0, Math.Max(right - left, 0), bar.Timeline.Height * scale));
            // The hover label may stand over the clocks, up to the bar's inner edges.
            bar.Timeline.LabelRoomLeft = (left - edge) / scale;
            bar.Timeline.LabelRoomRight = (size.Width - edge - right) / scale;
            return size;
        }
    }
}
