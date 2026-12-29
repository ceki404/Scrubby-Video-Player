using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>How the bar preview of the settings marks a control: what would be removed, what would be added.</summary>
public enum ButtonTint { None, Danger, Success }

/// <summary>
/// A button that a mouse click does not give the keyboard focus. Content is its text; Icon comes before it, KeyCap
/// after it. Looks (DESIGN.md 2.6): styles "button" (the default: plain, outlined), "button-primary", "button-quiet",
/// "button-danger", and "button-small" / "button-small-quiet" for inside notices and rows. Its hover and pressed
/// fills are those of the surface it sits on (Surface).
/// </summary>
public class KitButton : Button
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.Register(nameof(Icon), typeof(string), typeof(KitButton));
    public static readonly DependencyProperty KeyCapProperty = DependencyProperty.Register(nameof(KeyCap), typeof(IReadOnlyList<string>), typeof(KitButton));
    public static readonly DependencyProperty TintProperty = DependencyProperty.Register(nameof(Tint), typeof(ButtonTint), typeof(KitButton));
    public static readonly DependencyProperty HoverFillProperty = Surface.HoverFillProperty.AddOwner(typeof(KitButton));
    public static readonly DependencyProperty PressedFillProperty = Surface.PressedFillProperty.AddOwner(typeof(KitButton));

    /// <summary>Name of an icon of Icons.xaml, e.g. "folder": drawn before the text. Null = none.</summary>
    public string? Icon { get => (string?)GetValue(IconProperty); set => SetValue(IconProperty, value); }
    /// <summary>The key that does the same, drawn as caps after the text: ["Ctrl", "O"]. Null = none.</summary>
    public IReadOnlyList<string>? KeyCap { get => (IReadOnlyList<string>?)GetValue(KeyCapProperty); set => SetValue(KeyCapProperty, value); }
    /// <summary>Fill and text in danger or success: only for the bar preview in the settings.</summary>
    public ButtonTint Tint { get => (ButtonTint)GetValue(TintProperty); set => SetValue(TintProperty, value); }
    /// <summary>The fill under the pointer. Normally that of the surface; the primary and danger styles set their own.</summary>
    public Brush? HoverFill { get => (Brush?)GetValue(HoverFillProperty); set => SetValue(HoverFillProperty, value); }
    /// <summary>The fill while pressed.</summary>
    public Brush? PressedFill { get => (Brush?)GetValue(PressedFillProperty); set => SetValue(PressedFillProperty, value); }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        // The base class focuses itself here if it can.
        bool focusable = Focusable;
        if (!IsKeyboardFocused) Focusable = false;
        base.OnMouseLeftButtonDown(e);
        Focusable = focusable;
    }
}

/// <summary>
/// The square icon button (DESIGN.md 2.7), 32 on each side; style "icon-button-compact" makes it 28. Label is its
/// tooltip and its name for screen readers.
/// </summary>
public class IconButton : KitButton
{
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.Register(nameof(IsOn), typeof(bool), typeof(IconButton));
    public static readonly DependencyProperty IsIconFilledProperty = DependencyProperty.Register(nameof(IsIconFilled), typeof(bool), typeof(IconButton));
    public static readonly DependencyProperty FlashIconProperty = DependencyProperty.Register(nameof(FlashIcon), typeof(string), typeof(IconButton));
    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(nameof(Label), typeof(string), typeof(IconButton),
        new PropertyMetadata("", (d, e) => ((IconButton)d).OnLabelChanged((string)e.NewValue)));

    private DispatcherTimer? _flash;
    private bool? _toggled;

    /// <summary>Draws the icon in "accent": a toggle that is on (Loop range).</summary>
    public bool IsOn { get => (bool)GetValue(IsOnProperty); set => SetValue(IsOnProperty, value); }
    public bool IsIconFilled { get => (bool)GetValue(IsIconFilledProperty); set => SetValue(IsIconFilledProperty, value); }
    public string? FlashIcon { get => (string?)GetValue(FlashIconProperty); private set => SetValue(FlashIconProperty, value); }
    /// <summary>Tooltip text without the key; also the name for screen readers.</summary>
    public string Label { get => (string)GetValue(LabelProperty); set => SetValue(LabelProperty, value); }
    /// <summary>The key shown in the tooltip.</summary>
    public PlayerAction? Action { get => Tip.GetAction(this); set => Tip.SetAction(this, value); }
    public bool IsFlashing => _flash is { IsEnabled: true };

    /// <summary>For screen readers: on or off; null for an ordinary button.</summary>
    public bool? Toggled
    {
        get => _toggled;
        set
        {
            if (_toggled == value) return;
            var (old, now) = (State(_toggled), State(value));
            _toggled = value;
            UIElementAutomationPeer.FromElement(this)?.RaisePropertyChangedEvent(TogglePatternIdentifiers.ToggleStateProperty, old, now);
        }
    }

    /// <summary>Shows another icon for a while, with a cross-fade.</summary>
    public void Flash(string icon, TimeSpan time)
    {
        ApplyTemplate();
        FlashIcon = icon;
        Swap(true);
        if (_flash is null)
        {
            _flash = new DispatcherTimer();
            _flash.Tick += (_, _) =>
            {
                _flash.Stop();
                Swap(false);
            };
        }
        _flash.Stop();
        _flash.Interval = time;
        _flash.Start();
    }

    private void Swap(bool flash)
    {
        if (GetTemplateChild("PART_Icon") is not UIElement icon || GetTemplateChild("PART_Flash") is not UIElement other) return;
        Motion.To(icon, OpacityProperty, flash ? 0.0 : 1.0, Motion.FadeMs);
        Motion.To(other, OpacityProperty, flash ? 1.0 : 0.0, Motion.FadeMs);
    }

    private void OnLabelChanged(string label)
    {
        Tip.SetText(this, label);
        AutomationProperties.SetName(this, label);
    }

    private static ToggleState State(bool? on) => on switch { true => ToggleState.On, false => ToggleState.Off, null => ToggleState.Indeterminate };

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(IconButton owner) : ButtonAutomationPeer(owner), IToggleProvider
    {
        private IconButton Button => (IconButton)Owner;
        public ToggleState ToggleState => State(Button.Toggled);

        public override object? GetPattern(PatternInterface pattern) =>
            pattern == PatternInterface.Toggle ? Button.Toggled is null ? null : this : base.GetPattern(pattern);

        public void Toggle()
        {
            if (!IsEnabled()) throw new ElementNotEnabledException();
            Button.OnClick();
        }
    }
}
