using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;

namespace FramePlayer.Ui;

/// <summary>
/// The plain slider for a number (DESIGN.md 2.11, "Buffer"), 20 high: track in "track", filled part in "text-muted",
/// a 16 thumb in "text". With SafeMaximum a small tick crosses the track where the safe zone ends and the track
/// beyond it is washed in "danger-tint"; past the tick the filled part and the thumb turn "danger".
/// Keyboard: arrows one Step, Page Up and Page Down a tenth of the range, Home and End the ends.
/// </summary>
public sealed class Slider : SliderBase
{
    private const double Middle = Metrics.SliderHeight / 2, Inset = 8, Thumb = 8;

    private readonly DrawingVisual _drawing;
    private double _minimum, _maximum = 100, _value, _step = 1;
    private double? _safe;

    public Slider()
    {
        _drawing = AddLayer();
        Height = 2 * Middle;
        MinWidth = 80;
        IsEnabledChanged += (_, _) => Opacity = IsEnabled ? 1 : 0.45;
    }

    /// <summary>The user chose this value, by mouse or keyboard. Value has it already.</summary>
    public event EventHandler<double>? ValueChanging;
    /// <summary>The drag ended, or a key was used: the moment to store the value.</summary>
    public event EventHandler<double>? ValueChosen;

    public double Minimum { get => _minimum; set { _minimum = value; Value = _value; } }
    public double Maximum { get => _maximum; set { _maximum = value; Value = _value; } }
    /// <summary>Values are whole multiples of this, counted from Minimum. Also what an arrow key moves by.</summary>
    public double Step { get => _step; set { _step = value > 0 ? value : 1; Value = _value; } }

    public double Value
    {
        get => _value;
        set
        {
            _value = Fit(value);
            Redraw();
        }
    }

    /// <summary>Where the safe zone ends; null = no zones.</summary>
    public double? SafeMaximum { get => _safe; set { _safe = value; Redraw(); } }

    /// <summary>Whether the value is past the safe zone.</summary>
    public bool IsPastSafe => _safe is { } safe && _value > safe;

    /// <summary>For the tests: the colour tokens of the filled part and thumb as drawn, and where the mark is.</summary>
    internal string FillToken => IsPastSafe ? "danger" : "text-muted";
    internal string ThumbToken => IsPastSafe ? "danger" : "text";
    internal double? MarkX => _safe is { } safe && safe > _minimum && safe < _maximum ? PositionOf(safe) : null;
    internal double ThumbX => PositionOf(_value);

    private double Fit(double value)
    {
        double max = Math.Max(_maximum, _minimum);
        return Math.Clamp(Math.Round(_minimum + Math.Round((value - _minimum) / _step) * _step, 6), _minimum, max);
    }

    private double PositionOf(double value) =>
        Snap(Inset + (_maximum > _minimum ? (value - _minimum) / (_maximum - _minimum) : 0) * Math.Max(ActualWidth - 2 * Inset, 0));

    private void Choose(double value, bool done)
    {
        double before = _value;
        Value = value;
        if (_value != before) ValueChanging?.Invoke(this, _value);
        if (done) ValueChosen?.Invoke(this, _value);
    }

    private void DragTo(double x) => Choose(_minimum + (x - Inset) / Math.Max(ActualWidth - 2 * Inset, 1) * (_maximum - _minimum), done: false);

    protected override void OnPointerDown(double x)
    {
        Focus();
        DragTo(x);
    }

    protected override void OnPointerMove(double? x)
    {
        if (IsDragging && x is { } at) DragTo(at);
    }

    protected override void OnPointerUp()
    {
        Redraw();
        ValueChosen?.Invoke(this, _value);
    }

    protected override void Redraw()
    {
        using var dc = _drawing.RenderOpen();
        double x = ThumbX;
        Bar(dc, "track", 0, ActualWidth, Middle, 4);
        if (MarkX is { } mark)
        {
            Bar(dc, "danger-tint", mark, ActualWidth, Middle, 4);
            Bar(dc, "text-muted", 0, Math.Min(x, mark), Middle, 4);
            Bar(dc, "danger", mark, x, Middle, 4);
            dc.DrawRectangle(Paint("text-muted"), null, new Rect(Snap(mark), Middle - 6, 1, 12));
        }
        else Bar(dc, FillToken, 0, x, Middle, 4);
        dc.DrawEllipse(Paint(ThumbToken), null, new Point(x, Middle), Thumb, Thumb);
        if (ShowsRing) dc.DrawEllipse(null, new Pen(Paint("focus"), Metrics.FocusRing), new Point(x, Middle), Thumb + 3, Thumb + 3);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        double page = Math.Max((_maximum - _minimum) / 10, _step);
        double? target = e.Key switch
        {
            Key.Left or Key.Down => _value - _step,
            Key.Right or Key.Up => _value + _step,
            Key.PageDown => _value - page,
            Key.PageUp => _value + page,
            Key.Home => _minimum,
            Key.End => _maximum,
            _ => null,
        };
        if (target is not { } value) return;
        e.Handled = true;
        Choose(value, done: true);
    }

    protected override Size MeasureOverride(Size availableSize) => new(0, 2 * Middle);

    protected override HitTestResult HitTestCore(PointHitTestParameters hit) => new PointHitTestResult(this, hit.HitPoint);

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(Slider owner) : FrameworkElementAutomationPeer(owner), IRangeValueProvider
    {
        private Slider Slider => (Slider)Owner;
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
        public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.RangeValue ? this : base.GetPattern(pattern);
        public bool IsReadOnly => !Slider.IsEnabled;
        public double Minimum => Slider._minimum;
        public double Maximum => Slider._maximum;
        public double SmallChange => Slider._step;
        public double LargeChange => Math.Max((Slider._maximum - Slider._minimum) / 10, Slider._step);
        public double Value => Slider._value;
        public void SetValue(double value) => Slider.Choose(value, done: true);
    }
}
