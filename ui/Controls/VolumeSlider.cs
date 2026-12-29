using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;

namespace FramePlayer.Ui;

/// <summary>The 88 x 20 volume slider. It only draws and reports; VolumeControl decides about muting.</summary>
public sealed class VolumeSlider : SliderBase
{
    private const double Middle = 10, Inset = 6;

    private readonly DrawingVisual _track, _thumb;
    private double _value = 1;
    private bool _muted;

    public VolumeSlider()
    {
        (_track, _thumb) = (AddLayer(), AddLayer());
        Width = Metrics.VolumeWidth;
        Height = Metrics.SliderHeight;
        UpdateTip();
    }

    /// <summary>The user chose this volume.</summary>
    public event EventHandler<double>? ValueChanging;

    /// <summary>0 to 1.</summary>
    public double Value
    {
        get => _value;
        set
        {
            value = Math.Clamp(value, 0, 1);
            if (value == _value) return;
            _value = value;
            UpdateTip();
            Redraw();
        }
    }

    /// <summary>Draws the filled part in the resting colour.</summary>
    public bool IsMuted
    {
        get => _muted;
        set
        {
            _muted = value;
            Redraw();
        }
    }

    protected override void OnPointerDown(double x)
    {
        DragTo(x);
        Tip.Show(this);
    }

    protected override void OnPointerMove(double? x)
    {
        if (IsDragging && x is { } at) DragTo(at);
    }

    protected override void OnPointerUp() => Tip.CloseOpen();

    private void DragTo(double x) => Choose((x - Inset) / Math.Max(ActualWidth - 2 * Inset, 1));

    /// <summary>In whole per cent, so the tooltip tells the exact value.</summary>
    private void Choose(double value) => ValueChanging?.Invoke(this, Math.Round(Math.Clamp(value, 0, 1), 2));

    private void UpdateTip() => Tip.SetText(this, $"Volume {Math.Round(_value * 100)}\u00A0%");

    protected override void Redraw()
    {
        double x = Snap(Inset + _value * Math.Max(ActualWidth - 2 * Inset, 0));
        using (var dc = _track.RenderOpen())
        {
            Bar(dc, "track", 0, ActualWidth, Middle, 4);
            if (IsEnabled && !_muted) Bar(dc, "text-muted", 0, x, Middle, 4);
        }
        using (var dc = _thumb.RenderOpen())
        {
            if (!IsEnabled) return;
            dc.DrawEllipse(Paint("text"), null, new Point(x, Middle), 6, 6);
            if (ShowsRing) dc.DrawEllipse(null, new Pen(Paint("focus"), Metrics.FocusRing), new Point(x, Middle), 9, 9);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key is not (Key.Home or Key.End) || Keyboard.Modifiers != ModifierKeys.None) return;
        Choose(e.Key == Key.Home ? 0 : 1);
        e.Handled = true;
    }

    protected override Size MeasureOverride(Size availableSize) => new(88, 20);

    protected override HitTestResult HitTestCore(PointHitTestParameters hit) => new PointHitTestResult(this, hit.HitPoint);

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(VolumeSlider owner) : FrameworkElementAutomationPeer(owner), IRangeValueProvider
    {
        private VolumeSlider Slider => (VolumeSlider)Owner;
        protected override string GetNameCore() => "Volume";
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
        public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.RangeValue ? this : base.GetPattern(pattern);
        public bool IsReadOnly => !Slider.IsEnabled;
        public double Minimum => 0;
        public double Maximum => 100;
        public double SmallChange => 5;
        public double LargeChange => 5;
        public double Value => Math.Round(Slider._value * 100);
        public void SetValue(double value) => Slider.Choose(value / 100);
    }
}
