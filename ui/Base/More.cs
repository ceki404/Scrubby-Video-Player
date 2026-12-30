using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace FramePlayer.Ui;

/// <summary>
/// [−] value [+] (DESIGN.md 2.12): two compact icon buttons with the value between them in a box of fixed width, so
/// nothing moves while the value changes. It does not keep a number: the owner sets Value and the two CanStep flags,
/// and hears Stepped. Holding a button repeats after 400 ms, every 100 ms. As the Trailing of a Row, the row takes
/// the ring and Left and Right step.
/// </summary>
public sealed class Stepper : StackPanel
{
    private readonly TextBlock _value = new() { TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _repeat = new();
    private int _direction;

    public Stepper()
    {
        Orientation = Orientation.Horizontal;
        _value.SetResourceReference(StyleProperty, "readout");
        _value.Margin = new Thickness(Metrics.Space1, 0, Metrics.Space1, 0);
        ValueWidth = 72;
        Minus = Button("minus", "Less", -1);
        Plus = Button("plus", "More", 1);
        Children.Add(Minus);
        Children.Add(_value);
        Children.Add(Plus);
        _repeat.Tick += (_, _) =>
        {
            var button = _direction < 0 ? Minus : Plus;
            if (!button.IsPressed || !button.IsEnabled) { _repeat.Stop(); return; }
            _repeat.Interval = TimeSpan.FromMilliseconds(100);
            Stepped?.Invoke(this, _direction);
        };
        Unloaded += (_, _) => _repeat.Stop();
    }

    /// <summary>The user stepped: −1 or +1. Raised again and again while a button is held.</summary>
    public event EventHandler<int>? Stepped;

    /// <summary>The value as shown: "+150 ms", "3".</summary>
    public string Value { get => _value.Text; set => _value.Text = value; }
    /// <summary>The width of the value's box: 72 for the subtitle delay, 28 for the number of tags.</summary>
    public double ValueWidth { get => _value.MinWidth; set => _value.MinWidth = value; }
    /// <summary>False at the lower limit: the minus button is disabled.</summary>
    public bool CanStepDown { get => Minus.IsEnabled; set => Minus.IsEnabled = value; }
    public bool CanStepUp { get => Plus.IsEnabled; set => Plus.IsEnabled = value; }

    /// <summary>The two buttons: for their Label (tooltip) and Action (the key shown in it).</summary>
    public IconButton Minus { get; }
    public IconButton Plus { get; }

    internal TextBlock ValueElement => _value;

    /// <summary>One step, as from the keyboard. Nothing at a limit.</summary>
    internal void Step(int direction)
    {
        if (IsEnabled && (direction < 0 ? Minus : Plus).IsEnabled) Stepped?.Invoke(this, direction);
    }

    private IconButton Button(string icon, string label, int direction)
    {
        var button = new IconButton { Icon = icon, Label = label, Focusable = false, ClickMode = ClickMode.Press };
        button.SetResourceReference(StyleProperty, "icon-button-compact");
        button.Click += (_, _) =>
        {
            Stepped?.Invoke(this, direction);
            _direction = direction;
            _repeat.Stop();
            _repeat.Interval = TimeSpan.FromMilliseconds(400);
            if (button.IsPressed) _repeat.Start(); // a click from the mouse; UI Automation's has nothing to hold
        };
        return button;
    }
}

/// <summary>
/// A progress bar (DESIGN.md 2.24): track 4 high in "track", the done part in "text" from the left. Never animated: it
/// is drawn again when Value changes.
/// </summary>
public sealed class ProgressLine : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(nameof(Value), typeof(double), typeof(ProgressLine),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender, null, (_, value) => Math.Clamp((double)value, 0, 1)));
    private static readonly DependencyProperty TrackProperty = Paint("Track"), DoneProperty = Paint("Done");

    public ProgressLine()
    {
        Height = 4;
        SetResourceReference(TrackProperty, "track");
        SetResourceReference(DoneProperty, "text");
    }

    /// <summary>0 to 1.</summary>
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }

    /// <summary>For the tests: how wide the done part is drawn.</summary>
    internal double DoneWidth => ActualWidth * Value;

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRoundedRectangle((Brush?)GetValue(TrackProperty), null, new Rect(RenderSize), 2, 2);
        if (DoneWidth > 0) dc.DrawRoundedRectangle((Brush?)GetValue(DoneProperty), null, new Rect(0, 0, DoneWidth, RenderSize.Height), 2, 2);
    }

    private static DependencyProperty Paint(string name) =>
        DependencyProperty.Register(name, typeof(Brush), typeof(ProgressLine), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(ProgressLine owner) : FrameworkElementAutomationPeer(owner), IRangeValueProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ProgressBar;
        public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.RangeValue ? this : base.GetPattern(pattern);
        public bool IsReadOnly => true;
        public double Minimum => 0;
        public double Maximum => 100;
        public double SmallChange => 0;
        public double LargeChange => 0;
        public double Value => Math.Round(((ProgressLine)Owner).Value * 100);
        public void SetValue(double value) => throw new InvalidOperationException();
    }
}

public enum QuestionAnswer
{
    /// <summary>The primary button, at the right.</summary>
    Primary,
    /// <summary>The other button.</summary>
    Other,
    /// <summary>Esc: stay and keep editing.</summary>
    Stay,
}

/// <summary>
/// A question inside a window, not a window of its own (DESIGN.md 2.23): "scrim" over everything, a panel in the
/// middle with a title, a sentence and two buttons. Focus starts on the primary button; Tab moves between the two;
/// Enter presses the focused one; Esc means stay. Ask puts it over a Grid that fills the window; it takes itself away
/// when answered and gives the focus back.
/// </summary>
public sealed class Question : Grid
{
    private readonly Action<QuestionAnswer> _answered;
    private readonly IInputElement? _focusBefore = Keyboard.FocusedElement;
    private Panel? _host;

    private Question(string title, string text, string primary, string other, Action<QuestionAnswer> answered)
    {
        _answered = answered;
        var scrim = new Border();
        scrim.SetResourceReference(Border.BackgroundProperty, "scrim");
        var heading = new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap };
        heading.SetResourceReference(StyleProperty, "title");
        var sentence = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, Metrics.Space2, 0, 0) };
        sentence.SetResourceReference(StyleProperty, "body");
        sentence.SetResourceReference(TextBlock.ForegroundProperty, "text-muted");
        OtherButton = new KitButton { Content = other };
        PrimaryButton = new KitButton { Content = primary, Margin = new Thickness(Metrics.Space3, 0, 0, 0) };
        PrimaryButton.SetResourceReference(StyleProperty, "button-primary");
        OtherButton.Click += (_, _) => Answer(QuestionAnswer.Other);
        PrimaryButton.Click += (_, _) => Answer(QuestionAnswer.Primary);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, Metrics.Space5, 0, 0), Children = { OtherButton, PrimaryButton } };
        Frame = new PopupFrame
        {
            Width = Math.Round(360 * Math.Max(Theme.TextScale, 1)) + Metrics.ShadowRoom.Left + Metrics.ShadowRoom.Right, Padding = new Thickness(Metrics.Space5),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Content = new StackPanel { Children = { heading, sentence, buttons } },
        };
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        AutomationProperties.SetName(this, title);
        Children.Add(scrim);
        Children.Add(Frame);
    }

    internal KitButton PrimaryButton { get; }
    internal KitButton OtherButton { get; }
    internal PopupFrame Frame { get; }

    /// <param name="host">A Grid (or other panel that lays children over each other) filling the window.</param>
    /// <param name="primary">The label of the primary button, at the right: a verb.</param>
    public static Question Ask(Panel host, string title, string text, string primary, string other, Action<QuestionAnswer> answered)
    {
        var question = new Question(title, text, primary, other, answered) { _host = host };
        if (host is Grid grid)
        {
            SetRowSpan(question, Math.Max(grid.RowDefinitions.Count, 1));
            SetColumnSpan(question, Math.Max(grid.ColumnDefinitions.Count, 1));
        }
        host.Children.Add(question);
        Motion.FadeIn(question);
        question.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => Keyboard.Focus(question.PrimaryButton));
        return question;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Answer(QuestionAnswer.Stay);
    }

    private void Answer(QuestionAnswer answer)
    {
        if (_host is not { } host) return; // answered already
        _host = null;
        IsHitTestVisible = false;
        _focusBefore?.Focus();
        Motion.To(this, OpacityProperty, 0.0, Motion.FadeMs, done: () => host.Children.Remove(this));
        _answered(answer);
    }
}
