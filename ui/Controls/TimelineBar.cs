using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>One of the two ends of the loop range on the timeline.</summary>
public enum LoopHandle { None, Start, End }

/// <summary>
/// The timeline (DESIGN.md 4.2 and 4.4), 44 high: 20 for the hover label, 24 for the track. The value is a frame
/// number. On it lies the loop range: a band with a handle at each end that can be dragged. Setting Value from
/// outside only moves two drawings; nothing is measured or laid out.
/// </summary>
public sealed class TimelineBar : SliderBase
{
    private const double Inset = 3, LabelTop = 2, BandHeight = 12;
    /// <summary>How far a handle's hit zone reaches away from the range, and into it.</summary>
    private const double ZoneOut = 10, ZoneIn = 4;

    // DESIGN.md 4.4, on their own 7 x 16 grid: the upright's inner edge is the frame.
    private static readonly Geometry StartBracket = Bracket("M0,0 H7 V3 H4 V13 H7 V16 H0 Z"), EndBracket = Bracket("M7,0 H0 V3 H3 V13 H0 V16 H7 Z");

    private readonly DrawingVisual _track, _band, _filled, _pointer, _handles, _thumb, _label;
    private int _frameCount, _value, _dragStart;
    private double _thumbX = double.NaN, _trackHeight = 4, _labelWidth, _labelLeft, _grab;
    private double _labelScale = 1;
    private double? _pointerX;
    private LoopRange? _loop, _loopAtDragStart;
    private LoopHandle _handle;
    private ButtonTint _loopTint;
    private string? _labelText;
    private Func<int, string>? _textOf;
    private GlyphTypeface? _face;
    private bool _ring;

    public TimelineBar()
    {
        (_track, _band, _filled, _pointer, _handles, _thumb, _label) = (AddLayer(), AddLayer(), AddLayer(), AddLayer(), AddLayer(), AddLayer(), AddLayer());
        Height = LabelZone + Metrics.TimelineHeight;
    }

    /// <summary>Raised when a drag of the thumb or of a loop handle begins (pause playback here).</summary>
    public event EventHandler? DragStarted;
    /// <summary>
    /// The user moved to another frame: during a drag of the thumb, during a drag of a loop handle (the frame under
    /// the handle), or with Home, End, Page Up, Page Down.
    /// </summary>
    public event EventHandler<int>? ValueChanging;
    /// <summary>The drag ended at this frame.</summary>
    public event EventHandler<int>? DragCompleted;
    /// <summary>The drag was cancelled; the frame is the one it started from.</summary>
    public event EventHandler<int>? DragCancelled;
    /// <summary>The user dragged a loop handle to another frame, or Esc put it back: the range as it is now.</summary>
    public event EventHandler<LoopRange>? LoopChanged;

    /// <summary>Text for the hover label, e.g. frame => PositionLabel.Format(timeline, frame).</summary>
    public Func<int, string>? LabelText
    {
        get => _textOf;
        set
        {
            _textOf = value;
            ShowPointer();
        }
    }

    /// <summary>0 = no video.</summary>
    public int FrameCount
    {
        get => _frameCount;
        set
        {
            if (IsDragging) Release();
            _handle = LoopHandle.None;
            _frameCount = Math.Max(value, 0);
            _value = Math.Clamp(_value, 0, LastFrame);
            Redraw();
        }
    }

    /// <summary>The frame shown. Ignored during a drag: then the thumb belongs to the user.</summary>
    public int Value
    {
        get => _value;
        set
        {
            if (!IsDragging) Set(value);
        }
    }

    /// <summary>
    /// The loop range of the open video, or null to draw none. On: band and handles in "accent", and the handles can
    /// be dragged. Remembered but off: grey handles only, and a click there seeks. Ignored while a handle is dragged.
    /// </summary>
    public LoopRange? Loop
    {
        get => _loop;
        set
        {
            if (_handle != LoopHandle.None || value == _loop) return;
            _loop = value;
            DrawLoop();
            ShowPointer();
        }
    }

    /// <summary>Band and handles in danger or success: only for the bar preview in the settings.</summary>
    public ButtonTint LoopTint
    {
        get => _loopTint;
        set
        {
            if (_loopTint == value) return;
            _loopTint = value;
            DrawLoop();
        }
    }

    /// <summary>Another size for the label's text; the zone above the track grows with it, and is never lower than 20.</summary>
    internal double LabelScale
    {
        get => _labelScale;
        set
        {
            if (value == _labelScale) return;
            _labelScale = value;
            Height = LabelZone + Metrics.TimelineHeight;
            Redraw();
        }
    }

    /// <summary>The middle of the track, from the top.</summary>
    internal double Middle => LabelZone + Metrics.TimelineHeight / 2;
    private double LabelZone => Math.Max(20, LabelTop + LabelHeight);
    private double LabelHeight => 18 * _labelScale;
    private double LabelSize => 13 * _labelScale;

    /// <summary>The handle being dragged.</summary>
    public LoopHandle DraggedHandle => _handle;

    /// <summary>How far the hover label may reach past the left and right end: up to the bar's inner edges.</summary>
    internal double LabelRoomLeft { get; set; }
    internal double LabelRoomRight { get; set; }

    /// <summary>The hover label's text and where it stands now; null when it is hidden.</summary>
    internal string? ShownLabel => string.IsNullOrEmpty(_labelText) ? null : _labelText;
    internal double LabelLeft => _labelLeft;
    internal double LabelWidth => _labelWidth;
    /// <summary>For the tests: what is drawn of the loop range, and how thick the track is.</summary>
    internal Rect BandBounds => _band.ContentBounds;
    internal Rect HandleBounds => _handles.ContentBounds;
    internal double TrackHeight => _trackHeight;

    /// <summary>Esc during a drag: back to where it started, the handle too. False when nothing is being dragged.</summary>
    public bool CancelDrag()
    {
        if (!IsDragging) return false;
        bool wasHandle = _handle != LoopHandle.None;
        Release();
        _handle = LoopHandle.None;
        if (wasHandle && _loop != _loopAtDragStart)
        {
            _loop = _loopAtDragStart;
            if (_loop != null) LoopChanged?.Invoke(this, _loop);
        }
        Set(_dragStart);
        Redraw();
        DragCancelled?.Invoke(this, _dragStart);
        return true;
    }

    /// <summary>The frame under an x position inside the control.</summary>
    public int FrameAt(double x)
    {
        double travel = ActualWidth - 2 * Inset;
        if (_frameCount < 2 || travel <= 0) return 0;
        return (int)Math.Round(Math.Clamp((x - Inset) / travel, 0, 1) * LastFrame, MidpointRounding.AwayFromZero);
    }

    /// <summary>The x position of a frame: where the thumb's centre stands for it.</summary>
    public double PositionOf(int frame) => Inset + (LastFrame == 0 ? 0 : (double)frame / LastFrame) * Math.Max(ActualWidth - 2 * Inset, 0);

    /// <summary>The handle whose hit zone holds this x; None where a press moves the thumb.</summary>
    public LoopHandle HandleAt(double x)
    {
        if (!Live || _loop is not { IsOn: true }) return LoopHandle.None;
        var (from, to) = ZoneOf(LoopHandle.Start);
        if (x >= from && x <= to) return LoopHandle.Start;
        (from, to) = ZoneOf(LoopHandle.End);
        return x >= from && x <= to ? LoopHandle.End : LoopHandle.None;
    }

    /// <summary>
    /// A handle's hit zone, 24 high: 10 outside the range and 4 inside it. Zones that would overlap are split at their
    /// midpoint. Only a range that is on has zones.
    /// </summary>
    internal (double From, double To) ZoneOf(LoopHandle handle)
    {
        if (_loop is not { IsOn: true } loop || handle == LoopHandle.None) return (double.NaN, double.NaN);
        double start = PositionOf(loop.Start), end = PositionOf(loop.End);
        double startTo = start + ZoneIn, endFrom = end - ZoneIn;
        if (startTo > endFrom) startTo = endFrom = (start + end) / 2;
        return handle == LoopHandle.Start ? (start - ZoneOut, startTo) : (endFrom, end + ZoneOut);
    }

    private int LastFrame => Math.Max(_frameCount - 1, 0);
    private bool Live => IsEnabled && _frameCount > 0;
    private int FrameOf(LoopHandle handle) => _loop is null ? _value : handle == LoopHandle.Start ? _loop.Start : _loop.End;

    /// <summary>An x position in frames, not rounded and not limited: the loop range does both.</summary>
    private double PlaceOf(double x)
    {
        double travel = ActualWidth - 2 * Inset;
        return _frameCount < 2 || travel <= 0 ? 0 : (x - Inset) / travel * LastFrame;
    }

    private void Set(int frame)
    {
        _value = Math.Clamp(frame, 0, LastFrame);
        if (_ring && _pointerX is null && !IsDragging) ShowLabel(LabelText?.Invoke(_value), PositionOf(_value)); // the ring is on it: the label follows
        double x = Snap(PositionOf(_value));
        if (x == _thumbX) return;
        _thumbX = x;
        _thumb.Offset = new Vector(x, Middle);
        DrawFilled();
    }

    protected override void OnPointerDown(double x)
    {
        _dragStart = _value;
        _handle = HandleAt(x);
        if (_handle != LoopHandle.None)
        {
            _loopAtDragStart = _loop;
            _grab = x - PositionOf(FrameOf(_handle)); // the handle does not jump to the pointer
        }
        DragStarted?.Invoke(this, EventArgs.Empty);
        DragTo(x);
        Redraw();
    }

    protected override void OnPointerMove(double? x)
    {
        _pointerX = x;
        if (IsDragging && x is { } at) DragTo(at);
        else ShowPointer();
        if (TrackNow == _trackHeight) return;
        _trackHeight = TrackNow;
        DrawTrack();
    }

    /// <summary>6 under the pointer, during a drag and with the keyboard's ring on it; at once: the timeline is never animated.</summary>
    private double TrackNow => _pointerX is null && !IsDragging && !_ring ? 4 : 6;

    protected override void OnPointerUp()
    {
        _handle = LoopHandle.None;
        Redraw();
        DragCompleted?.Invoke(this, _value);
        if (!IsMouseOver) OnPointerMove(null);
    }

    private void DragTo(double x)
    {
        _pointerX = x;
        int frame;
        if (_handle == LoopHandle.None || _loop is null) frame = FrameAt(x);
        else
        {
            double place = PlaceOf(x - _grab);
            var next = _handle == LoopHandle.Start ? _loop.DragStart(place) : _loop.DragEnd(place);
            if (next != _loop)
            {
                _loop = next;
                DrawLoop();
                LoopChanged?.Invoke(this, next);
            }
            frame = FrameOf(_handle); // the picture shows the frame under the handle
        }
        bool moved = frame != _value;
        Set(frame);
        ShowPointer();
        if (moved) ValueChanging?.Invoke(this, frame);
    }

    /// <summary>
    /// The hover label, the line at the pointer and the cursor. The label tells the frame under the pointer; over a
    /// handle's zone or while one is dragged, that handle's frame, centred over the handle; while the thumb is
    /// dragged or has the ring, the frame shown.
    /// </summary>
    private void ShowPointer()
    {
        bool live = Live;
        var over = live && !IsDragging && _pointerX is { } px ? HandleAt(px) : LoopHandle.None;
        var cursor = live && (_handle != LoopHandle.None || over != LoopHandle.None) ? Cursors.SizeWE : null;
        if (!ReferenceEquals(Cursor, cursor)) Cursor = cursor;
        using (var dc = _pointer.RenderOpen())
        {
            if (live && !IsDragging && over == LoopHandle.None && _pointerX is { } at)
            {
                double left = Math.Min(Snap(Math.Clamp(at, 0, ActualWidth)), ActualWidth - 1);
                dc.DrawRectangle(Paint("text-muted"), null, new Rect(left, Middle - 6, Snap(1), 12));
            }
        }
        if (!live) ShowLabel(null, 0);
        else if (_handle != LoopHandle.None) LabelFor(FrameOf(_handle));
        else if (IsDragging) LabelFor(_value);
        else if (over != LoopHandle.None) LabelFor(FrameOf(over));
        else if (_pointerX is { } x) ShowLabel(LabelText?.Invoke(FrameAt(x)), Math.Clamp(x, 0, ActualWidth));
        else if (_ring) LabelFor(_value);
        else ShowLabel(null, 0);

        void LabelFor(int frame) => ShowLabel(LabelText?.Invoke(frame), PositionOf(frame));
    }

    /// <summary>Plain text in "code" style, centred on a place and kept inside the bar's inner edges. Only glyphs are drawn.</summary>
    private void ShowLabel(string? text, double centre)
    {
        text ??= "";
        if (text != _labelText)
        {
            _labelText = text;
            _labelWidth = 0;
            using var dc = _label.RenderOpen();
            _face ??= Theme.Face(TryFindResource("font-mono") as FontFamily ?? SystemFonts.MessageFontFamily, FontWeights.Regular);
            if (text.Length > 0 && _face != null && Paint("text") is { } brush)
            {
                _labelWidth = Glyphs.Width(_face, LabelSize, text);
                Glyphs.Draw(dc, _face, LabelSize, text, brush, LabelHeight, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            }
        }
        if (text.Length == 0) return;
        double least = -LabelRoomLeft, most = Math.Max(ActualWidth + LabelRoomRight - _labelWidth, least);
        _labelLeft = Snap(Math.Clamp(centre - _labelWidth / 2, least, most));
        _label.Offset = new Vector(_labelLeft, LabelTop);
    }

    protected override void Redraw()
    {
        _thumbX = double.NaN;
        _ring = ShowsRing;
        _trackHeight = TrackNow;
        using (var dc = _thumb.RenderOpen())
        {
            if (Live)
            {
                var box = new Rect(-3, -8, 6, 16); // the same size while dragging
                dc.DrawRoundedRectangle(Paint("text"), null, box, 3, 3);
                if (_ring)
                {
                    box.Inflate(3, 3);
                    dc.DrawRoundedRectangle(null, new Pen(Paint("focus"), Metrics.FocusRing), box, 6, 6);
                }
            }
        }
        Set(_value);
        DrawTrack();
        DrawLoop();
        _labelText = null; // its colour may have changed
        ShowPointer();
    }

    private void DrawTrack()
    {
        using (var dc = _track.RenderOpen()) Bar(dc, "track", 0, ActualWidth, Middle, _trackHeight);
        DrawFilled();
    }

    private void DrawFilled()
    {
        using var dc = _filled.RenderOpen();
        if (Live) Bar(dc, "text-muted", 0, _thumbX, Middle, _trackHeight);
    }

    /// <summary>The band of a range that is on, and the two brackets of a range that was set: grey while it is off.</summary>
    private void DrawLoop()
    {
        string? tint = _loopTint switch { ButtonTint.Danger => "danger", ButtonTint.Success => "success", _ => null };
        using (var dc = _band.RenderOpen())
        {
            if (Live && _loop is { IsOn: true } on)
            {
                double from = Snap(PositionOf(on.Start)), to = Snap(PositionOf(on.End));
                dc.DrawRoundedRectangle(Paint(tint is null ? "accent-tint" : tint + "-tint"), null, new Rect(from, Middle - BandHeight / 2, Math.Max(to - from, 0), BandHeight), 2, 2);
            }
        }
        using (var dc = _handles.RenderOpen())
        {
            if (!Live || _loop is not { IsSet: true } set) return;
            var brush = Paint(tint ?? (set.IsOn ? "accent" : "text-disabled"));
            Draw(StartBracket, Snap(PositionOf(set.Start)) - 4);
            Draw(EndBracket, Snap(PositionOf(set.End)) - 3);

            void Draw(Geometry bracket, double left)
            {
                dc.PushTransform(new TranslateTransform(left, Middle - 8));
                dc.DrawGeometry(brush, null, bracket);
                dc.Pop();
            }
        }
    }

    private static Geometry Bracket(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_frameCount == 0 || IsDragging || Keyboard.Modifiers != ModifierKeys.None) return;
        int jump = Math.Max((int)Math.Round(_frameCount * 0.05), 1);
        int? target = e.Key switch
        {
            Key.PageUp => _value - jump,
            Key.PageDown => _value + jump,
            Key.Home => 0,
            Key.End => LastFrame,
            _ => null,
        };
        if (target is not { } frame) return;
        e.Handled = true;
        MoveTo(frame);
    }

    private void MoveTo(int frame)
    {
        int before = _value;
        Set(frame);
        if (_value != before) ValueChanging?.Invoke(this, _value);
    }

    protected override Size MeasureOverride(Size availableSize) => new(0, LabelZone + Metrics.TimelineHeight);

    /// <summary>Only the lower 24 react to the mouse.</summary>
    protected override HitTestResult? HitTestCore(PointHitTestParameters hit) =>
        hit.HitPoint.Y >= LabelZone && new Rect(RenderSize).Contains(hit.HitPoint) ? new PointHitTestResult(this, hit.HitPoint) : null;

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(TimelineBar owner) : FrameworkElementAutomationPeer(owner), IRangeValueProvider, IValueProvider
    {
        private TimelineBar Bar => (TimelineBar)Owner;
        protected override string GetNameCore() => "Timeline";
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
        public override object? GetPattern(PatternInterface pattern) => pattern is PatternInterface.RangeValue or PatternInterface.Value ? this : base.GetPattern(pattern);
        public bool IsReadOnly => !Bar.IsEnabled;
        public double Minimum => 0;
        public double Maximum => Bar.LastFrame;
        public double SmallChange => 1;
        public double LargeChange => Math.Max(Math.Round(Bar._frameCount * 0.05), 1);
        double IRangeValueProvider.Value => Bar._value;
        string IValueProvider.Value => Bar._frameCount == 0 ? "" : Bar.LabelText?.Invoke(Bar._value) ?? "";
        public void SetValue(double value) => Bar.MoveTo((int)Math.Round(value));
        public void SetValue(string value) { }
    }
}
