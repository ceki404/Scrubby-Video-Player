using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Media;

namespace FramePlayer.Ui;

/// <summary>
/// The design system's switch (DESIGN.md 2.5), 46 x 26: "switch-off" when off, "accent" when on, a 20 knob in "knob".
/// A click, Space or Enter flips it, and it acts at once. Knob and colour take 120 ms on the Motion timer, never as a
/// WPF animation.
/// </summary>
public sealed class Switch : KitButton
{
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.Register(nameof(IsOn), typeof(bool), typeof(Switch),
        new PropertyMetadata(false, (d, e) => ((Switch)d).OnIsOnChanged((bool)e.OldValue, (bool)e.NewValue)));
    /// <summary>Where the knob is: 0 = off, 1 = on.</summary>
    internal static readonly DependencyProperty PositionProperty = Paint("Position", typeof(double), 0.0);
    private static readonly DependencyProperty OffFillProperty = Paint("OffFill", typeof(Brush), null);
    private static readonly DependencyProperty OnFillProperty = Paint("OnFill", typeof(Brush), null);
    private static readonly DependencyProperty KnobFillProperty = Paint("KnobFill", typeof(Brush), null);

    private static readonly Brush KnobShadow = Frozen(Color.FromArgb(0x59, 0, 0, 0));

    public Switch()
    {
        Template = null; // drawn by hand
        Width = Metrics.SwitchW;
        Height = Metrics.SwitchH;
        SetResourceReference(FocusVisualStyleProperty, "focus-ring-round");
        SetResourceReference(OffFillProperty, "switch-off");
        SetResourceReference(OnFillProperty, "accent");
        SetResourceReference(KnobFillProperty, "knob");
        IsEnabledChanged += (_, _) => Opacity = IsEnabled ? 1 : 0.45;
    }

    /// <summary>The user flipped the switch; IsOn has its new value. Not raised when IsOn is set by code.</summary>
    public event EventHandler? Toggled;

    public bool IsOn { get => (bool)GetValue(IsOnProperty); set => SetValue(IsOnProperty, value); }

    internal double Position => (double)GetValue(PositionProperty);

    /// <summary>What a click does.</summary>
    internal void Flip()
    {
        IsOn = !IsOn;
        Toggled?.Invoke(this, EventArgs.Empty);
    }

    protected override void OnClick()
    {
        Flip();
        base.OnClick();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double share = Position, height = Metrics.SwitchH, radius = height / 2, knob = radius - 3;
        if (GetValue(OffFillProperty) is not SolidColorBrush off || GetValue(OnFillProperty) is not SolidColorBrush on) return;
        var fill = share <= 0 ? off : share >= 1 ? on : Frozen(Mix(off.Color, on.Color, share));
        dc.DrawRoundedRectangle(fill, null, new Rect(0, 0, Metrics.SwitchW, height), radius, radius);
        var centre = new Point(radius + share * (Metrics.SwitchW - height), radius);
        dc.DrawEllipse(KnobShadow, null, new Point(centre.X, centre.Y + 1), knob, knob);
        dc.DrawEllipse((Brush)GetValue(KnobFillProperty), null, centre, knob, knob);
    }

    private void OnIsOnChanged(bool old, bool now)
    {
        Motion.To(this, PositionProperty, now ? 1.0 : 0.0, IsLoaded ? 120 : 0);
        UIElementAutomationPeer.FromElement(this)?.RaisePropertyChangedEvent(TogglePatternIdentifiers.ToggleStateProperty, State(old), State(now));
    }

    private static ToggleState State(bool on) => on ? ToggleState.On : ToggleState.Off;

    private static Color Mix(Color from, Color to, double share)
    {
        return Color.FromArgb(Part(from.A, to.A), Part(from.R, to.R), Part(from.G, to.G), Part(from.B, to.B));
        byte Part(byte a, byte b) => (byte)Math.Round(a + (b - a) * share);
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static DependencyProperty Paint(string name, Type type, object? value) =>
        DependencyProperty.Register(name, type, typeof(Switch), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender));

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(Switch owner) : ButtonAutomationPeer(owner), IToggleProvider
    {
        public ToggleState ToggleState => State(((Switch)Owner).IsOn);
        public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.Toggle ? this : base.GetPattern(pattern);

        public void Toggle()
        {
            if (!IsEnabled()) throw new ElementNotEnabledException();
            ((Switch)Owner).OnClick();
        }
    }
}
