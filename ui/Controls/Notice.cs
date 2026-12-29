using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Threading;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>One notice. Use the factory methods for the texts and times of DESIGN.md 3.14 (N1 to N20).</summary>
/// <param name="Icon">"check-circle" for good news, "error" for a problem; plain information has none.</param>
/// <param name="Time">Null = stays until dismissed or replaced.</param>
/// <param name="Detail">Shown after the text in "code" style and "text-muted": a file name, a stamp, a value. It is shortened first.</param>
public sealed record Notice(string Text, string? Icon = null, bool IsError = false, string? ButtonText = null, Action? ButtonAction = null, TimeSpan? Time = null, string? Detail = null)
{
    private static readonly TimeSpan Brief = TimeSpan.FromSeconds(1.5), Short = TimeSpan.FromSeconds(2.5), Medium = TimeSpan.FromSeconds(4), Long = TimeSpan.FromSeconds(6);

    /// <summary>N1 and N2. With format Both the file named is the standard one.</summary>
    public static Notice Saved(string fileName, Action show, bool standardAndHdr = false) =>
        new(standardAndHdr ? "Frame saved, standard and HDR" : "Frame saved", "check-circle", false, "Show", show, Short, fileName);

    /// <summary>N3. Show it only when a save takes longer than 300 ms.</summary>
    public static Notice Saving() => new("Saving…");

    /// <summary>N4. Stays until closed.</summary>
    /// <param name="reason">One sentence; Reason makes it from a SaveProblem.</param>
    /// <param name="openSettings">Only when choosing another folder would help (SaveProblem.FolderIsTheCause).</param>
    public static Notice SaveFailed(string reason, Action? openSettings) => Failed("The frame could not be saved. ", reason, openSettings);

    public static Notice RemovedFromLiked(Action undo) => new("Removed from Liked", ButtonText: "Undo", ButtonAction: undo, Time: Long);
    public static Notice RemovedFromPlaylist(Action undo) => new("Removed from playlist", ButtonText: "Undo", ButtonAction: undo, Time: Long);
    public static Notice PlaylistDeleted(string name, Action undo) => new("Playlist deleted", ButtonText: "Undo", ButtonAction: undo, Time: Long, Detail: name);

    /// <param name="controlsKey">The current key of Controls in fullscreen as text, or null when it has none.</param>
    public static Notice LeaveFullscreen(string? controlsKey) =>
        new("Press Esc to leave fullscreen" + (controlsKey is null ? "" : $", {controlsKey} for controls"), Time: Short);

    public static Notice Subtitles(bool on) => new(on ? "Subtitles on" : "Subtitles off", Time: Brief);
    public static Notice NoSubtitles() => new("This video has no subtitles", Time: Short);
    /// <summary>N11: +150 ms, −50 ms, 0 ms.</summary>
    public static Notice SubtitleDelay(int milliseconds) => new("Subtitle delay", Time: Brief, Detail: Signed(milliseconds) + "\u00A0ms");

    public static Notice Repeat(RepeatMode mode) =>
        new(mode switch { RepeatMode.One => "Repeat one video", RepeatMode.All => "Repeat whole list", _ => "Repeat off" }, Time: Brief);

    /// <summary>N13: the loop range's start or end was set with its key; the detail is that frame's stamp.</summary>
    public static Notice LoopStart(string stamp) => new("Loop start", Time: Brief, Detail: stamp);
    public static Notice LoopEnd(string stamp) => new("Loop end", Time: Brief, Detail: stamp);
    public static Notice LoopRange(bool on) => new(on ? "Loop range on" : "Loop range off", Time: Brief);

    /// <summary>N15, the progress notice: give it to NoticeView.ShowBase, again whenever the share changes.</summary>
    /// <param name="share">0 to 1.</param>
    public static Notice SavingClip(double share, Action cancel) =>
        new("Saving clip", ButtonText: "Cancel", ButtonAction: cancel, Detail: $"{(int)Math.Floor(Math.Clamp(share, 0, 1) * 100)}\u00A0%");

    public static Notice ClipSaved(string fileName, Action show) => new("Clip saved", "check-circle", false, "Show", show, Medium, fileName);
    public static Notice ClipNotSaved() => new("Clip not saved", Time: Short);
    /// <summary>N18. Stays until closed.</summary>
    public static Notice ClipFailed(string reason, Action? openSettings) => Failed("The clip could not be saved. ", reason, openSettings);
    public static Notice SetLoopRangeFirst() => new("Set a loop range first", Time: Short);
    public static Notice NoEncoder() => new("Clips cannot be saved on this PC. No video encoder was found.", "error", true);

    /// <summary>The one sentence that ends N4 and N18.</summary>
    public static string Reason(SaveProblem problem) => problem.Failure switch
    {
        SaveFailure.FolderUnreachable => "The folder is missing.",
        SaveFailure.DiskFull => "The disk is full.",
        SaveFailure.NoPermission => "Windows refused to write the file.",
        _ => Sentence(problem.Reason),
    };

    private static Notice Failed(string text, string reason, Action? openSettings) =>
        new(text + Sentence(reason), "error", true, openSettings is null ? null : "Settings…", openSettings);

    private static string Sentence(string reason)
    {
        reason = reason.Trim();
        if (reason.Length == 0) return "";
        return char.ToUpperInvariant(reason[0]) + reason[1..] + (reason[^1] is '.' or '!' or '?' ? "" : ".");
    }

    private static string Signed(int value) => value > 0 ? $"+{value}" : value < 0 ? $"{ClockText.Minus}{-value}" : "0";
}

/// <summary>
/// Shows one notice at a time (DESIGN.md 2.15) and takes it away after its time. The time stands still while the
/// pointer is on it. In the title slot it is its own panel, 32 high on "block"; in the fullscreen notice window the
/// window's frame is the panel (IsPanel = false). A problem notice ends with a small close button. Under the notices
/// there can be a base notice, the progress of a clip being saved (ShowBase): others cover it for their time.
/// </summary>
public sealed class NoticeView : Grid
{
    private readonly Border _panel = new() { CornerRadius = Metrics.RadiusMd };
    private readonly Icon _icon = new() { Margin = new Thickness(0, 0, Metrics.Space2, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly EllipsisText _text = new() { AtEnd = true, VerticalAlignment = VerticalAlignment.Center };
    private readonly EllipsisText _detail = new() { Margin = new Thickness(Metrics.Space2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly KitButton _button = new() { Margin = new Thickness(Metrics.Space3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly IconButton _close = new() { Icon = "close", Label = "Close", Focusable = false, Margin = new Thickness(Metrics.Space2, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _line = new();
    private readonly DispatcherTimer _timer = new(), _later = new();
    private TimeSpan _left;
    private long _startedAt, _baseShownAt;
    private Notice? _base;
    private bool _baseOnShow;

    public NoticeView()
    {
        Visibility = Visibility.Collapsed;
        HorizontalAlignment = HorizontalAlignment.Left;
        Background = System.Windows.Media.Brushes.Transparent; // hovering the gaps counts too
        MinHeight = 32;
        // Text, then detail in what is left: so the detail is shortened first, then the text.
        DockPanel.SetDock(_text, Dock.Left);
        var words = new DockPanel { Children = { _text, _detail } };
        var parts = new FrameworkElement[] { _icon, words, _button, _close };
        for (int i = 0; i < parts.Length; i++)
        {
            _line.ColumnDefinitions.Add(new ColumnDefinition { Width = i == 1 ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            SetColumn(parts[i], i);
            _line.Children.Add(parts[i]);
        }
        Children.Add(_panel);
        Children.Add(_line);
        IsPanel = true;
        _text.SetResourceReference(StyleProperty, "body");
        _detail.SetResourceReference(StyleProperty, "code");
        _detail.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "text-muted");
        _button.SetResourceReference(StyleProperty, "button-small-quiet");
        _close.SetResourceReference(StyleProperty, "icon-button-compact");
        _close.Click += (_, _) => Dismiss();
        AutomationProperties.SetLiveSetting(_text, AutomationLiveSetting.Polite);
        _button.Click += (_, _) =>
        {
            var action = Current?.ButtonAction;
            Dismiss();
            action?.Invoke();
        };
        _timer.Tick += (_, _) => Dismiss();
        _later.Tick += (_, _) =>
        {
            _later.Stop();
            BaseLater();
        };
        MouseEnter += (_, _) => PauseTimer();
        MouseLeave += (_, _) => ResumeTimer();
    }

    /// <summary>A notice appeared, was replaced or is gone (Current is null; it may still be fading).</summary>
    public event EventHandler? CurrentChanged;
    /// <summary>The last notice has completely faded out.</summary>
    public event EventHandler? Hidden;

    public Notice? Current { get; private set; }

    /// <summary>The progress notice, whether it is on show or covered by another; null when there is none.</summary>
    public Notice? Base => _base;

    /// <summary>True (the default): the view draws its own panel, "block" with radius 8 and 12 at the sides. False inside another panel.</summary>
    public bool IsPanel
    {
        get => _panel.Visibility == Visibility.Visible;
        set
        {
            _panel.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
            if (value) _panel.SetResourceReference(Border.BackgroundProperty, "block");
            _line.Margin = new Thickness(value ? Metrics.Space3 : 0, 0, value ? Metrics.Space3 : 0, 0);
            Surface.SetOn(this, value ? SurfaceKind.Block : null);
        }
    }

    internal KitButton Button => _button;
    internal IconButton CloseButton => _close;
    internal EllipsisText DetailElement => _detail;
    internal EllipsisText TextElement => _text;
    internal TimeSpan TimeLeft => _timer.IsEnabled ? _left - Elapsed : _left;

    /// <summary>Shows a notice in place of the one there now. It covers the progress notice, if there is one.</summary>
    public void Show(Notice notice)
    {
        _baseOnShow = false;
        Put(notice);
    }

    /// <summary>
    /// The progress notice (DESIGN.md 2.15, N15): shown whenever no other notice is, until null takes it away. Give it
    /// again with every new value: the text on show changes at most four times a second. A timed notice may cover it;
    /// when that one ends, this one shows again with its newest value.
    /// </summary>
    public void ShowBase(Notice? notice)
    {
        _base = notice;
        if (notice is null)
        {
            _later.Stop();
            if (_baseOnShow) Dismiss();
        }
        else if (Motion.PutOff(BaseLater)) { } // nothing of it is drawn while a step key is held: it waits for the release
        else if (Current is null) PutBase();
        else if (_baseOnShow && !_later.IsEnabled)
        {
            long wait = 250 - (Environment.TickCount64 - _baseShownAt);
            if (wait <= 0) PutBase();
            else
            {
                _later.Interval = TimeSpan.FromMilliseconds(wait);
                _later.Start();
            }
        }
    }

    /// <summary>The progress notice goes on show, or shows its newest value, unless another notice covers it.</summary>
    private void BaseLater()
    {
        if (_base != null && (Current is null || _baseOnShow) && !Motion.PutOff(BaseLater)) PutBase();
    }

    private void PutBase()
    {
        _later.Stop();
        if (_base is null) return;
        _baseShownAt = Environment.TickCount64;
        if (_baseOnShow && Current is { } shown && shown.Text == _base.Text && shown.ButtonText == _base.ButtonText)
        {
            // Only the value changed: no fade, and screen readers are not told four times a second.
            Current = _base;
            _detail.Text = _base.Detail ?? "";
            return;
        }
        _baseOnShow = true;
        Put(_base);
    }

    private void Put(Notice notice)
    {
        _timer.Stop();
        Current = notice;
        _icon.Kind = notice.Icon;
        _icon.Visibility = notice.Icon is null ? Visibility.Collapsed : Visibility.Visible;
        _icon.SetResourceReference(Icon.ForegroundProperty, notice.IsError ? "danger" : "accent");
        _text.Text = notice.Text;
        _detail.Text = notice.Detail ?? "";
        _detail.Visibility = notice.Detail is null ? Visibility.Collapsed : Visibility.Visible;
        _close.Visibility = notice.IsError ? Visibility.Visible : Visibility.Collapsed;
        AutomationProperties.SetLiveSetting(_text, notice.IsError ? AutomationLiveSetting.Assertive : AutomationLiveSetting.Polite);
        _button.Content = notice.ButtonText;
        _button.Visibility = notice.ButtonText is null ? Visibility.Collapsed : Visibility.Visible;
        bool wasVisible = Visibility == Visibility.Visible;
        Visibility = Visibility.Visible;
        if (!wasVisible) Opacity = 0;
        Motion.To(this, OpacityProperty, 1.0, Motion.FadeMs);
        _left = notice.Time ?? TimeSpan.Zero;
        if (!IsMouseOver) ResumeTimer();
        CurrentChanged?.Invoke(this, EventArgs.Empty);
        UIElementAutomationPeer.CreatePeerForElement(_text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>
    /// Takes the notice away now, e.g. "Saving…" when nothing follows it. If it covered the progress notice, that one
    /// shows again; the progress notice itself goes for good.
    /// </summary>
    public void Dismiss()
    {
        if (Current is null) return;
        _timer.Stop();
        if (_baseOnShow) (_base, _baseOnShow) = (null, false);
        else if (_base != null && !Motion.PutOff(BaseLater))
        {
            PutBase();
            return;
        }
        _later.Stop();
        Current = null;
        CurrentChanged?.Invoke(this, EventArgs.Empty);
        Motion.To(this, OpacityProperty, 0.0, Motion.FadeMs, done: () =>
        {
            if (Current != null) return; // a new one came while this one faded
            Visibility = Visibility.Collapsed;
            Hidden?.Invoke(this, EventArgs.Empty);
        });
    }

    /// <summary>
    /// For the fullscreen notice window when a step key goes down: what is on show goes at once. A progress notice is
    /// not forgotten: it shows again with its next value, after the step.
    /// </summary>
    internal void DropNow()
    {
        var kept = _base;
        (_base, _baseOnShow) = (null, false);
        Dismiss();
        _base = kept;
    }

    internal void PauseTimer()
    {
        if (!_timer.IsEnabled) return;
        _left -= Elapsed;
        _timer.Stop();
    }

    internal void ResumeTimer()
    {
        if (Current?.Time is null || _timer.IsEnabled) return;
        _startedAt = Environment.TickCount64;
        _timer.Interval = _left > TimeSpan.Zero ? _left : TimeSpan.FromMilliseconds(1);
        _timer.Start();
    }

    private TimeSpan Elapsed => TimeSpan.FromMilliseconds(Environment.TickCount64 - _startedAt);
}
