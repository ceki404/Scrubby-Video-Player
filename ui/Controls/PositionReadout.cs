using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>
/// The stamp (DESIGN.md 4.7): the position read-out in a 32 high box, with the total beside it when there is room,
/// that turns into the jump box at the same place and size. Setting Frame only redraws the digits.
/// </summary>
public sealed class PositionReadout : Grid
{
    private const double Pad = 8, TotalGap = 6;

    private readonly ReadoutButton _button;
    private readonly MonoText _label = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly MonoText _total = new() { Margin = new Thickness(TotalGap, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _field, _ring, _tintFill;
    private readonly TextBox _box;
    private readonly TextBlock _errorText = new();
    private readonly StackPanel _line;
    private readonly Popup _bubble;
    private IFrameTimeline? _timeline;
    private int _frame;
    private ButtonTint _tint;
    private bool _showsTotal = true;
    private Window? _window;

    public PositionReadout()
    {
        Height = Metrics.IconButton;
        _label.SetResourceReference(StyleProperty, "readout");
        _total.SetResourceReference(StyleProperty, "code");
        _line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { _label, _total } };
        _button = new ReadoutButton(this) { Content = _line, Height = Metrics.IconButton };
        _button.SetResourceReference(StyleProperty, "button-readout");
        _button.Click += (_, _) => OpenJumpBox();
        Tip.SetText(_button, "Jump to position");
        Tip.SetAction(_button, PlayerAction.JumpToPosition);
        AutomationProperties.SetName(_button, "Jump to position");
        _button.IsEnabledChanged += (_, _) => ShowColours();

        _box = new TextBox { Padding = new Thickness(Pad - 3, 0, 2, 0), MaxLength = 40 }; // left: + 1 border + 2 of the box itself = 8; right: room for the caret
        _box.SetResourceReference(StyleProperty, "field-bare");
        System.Windows.Documents.TextElement.SetFontWeight(_box, FontWeights.Medium);
        _box.SetResourceReference(Control.FontFamilyProperty, "font-mono");
        _box.FontSize = 15;
        AutomationProperties.SetName(_box, "Jump to position");
        _box.ContextMenuOpening += (_, e) => e.Handled = true;
        _box.PreviewKeyDown += OnBoxKey;
        _box.TextChanged += (_, _) => ClearError();
        _box.LostKeyboardFocus += (_, _) => CloseJumpBox();

        _tintFill = new Border { CornerRadius = Metrics.RadiusMd, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        _field = new Border { BorderThickness = new Thickness(1), CornerRadius = Metrics.RadiusMd, Child = _box, Visibility = Visibility.Collapsed };
        _field.SetResourceReference(Border.BackgroundProperty, "field");
        _field.SetResourceReference(Border.BorderBrushProperty, "border");
        _ring = new Border { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(12), Margin = new Thickness(-4), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        _ring.SetResourceReference(Border.BorderBrushProperty, "focus");

        Children.Add(_tintFill);
        Children.Add(_button);
        Children.Add(_field);
        Children.Add(_ring);

        _errorText.SetResourceReference(StyleProperty, "note");
        _errorText.SetResourceReference(TextBlock.ForegroundProperty, "danger");
        AutomationProperties.SetLiveSetting(_errorText, AutomationLiveSetting.Assertive);
        var frame = new PopupFrame { Padding = new Thickness(10, 6, 10, 6), CornerRadius = Metrics.RadiusMd, Content = _errorText };
        _bubble = new Popup { AllowsTransparency = true, StaysOpen = true, PlacementTarget = _field, Placement = PlacementMode.Custom, Child = frame };
        _bubble.CustomPopupPlacementCallback = (popup, target, _) => Tip.Place(_field, popup, target);
        _bubble.Opened += (_, _) => Motion.FadeIn(frame);

        Unloaded += (_, _) => CloseJumpBox();
        Timeline = null;
    }

    /// <summary>The jump box is about to open: the bar makes room for a stamp that is switched off.</summary>
    internal event EventHandler? JumpOpening;
    /// <summary>The jump box opened: pause playback.</summary>
    public event EventHandler? JumpOpened;
    /// <summary>A valid position was entered. JumpClosed follows.</summary>
    public event EventHandler<int>? JumpRequested;
    /// <summary>The jump box closed, with or without a jump: give the focus back to the video.</summary>
    public event EventHandler? JumpClosed;

    /// <summary>The open video, or null. Fixes the width for its longest label.</summary>
    public IFrameTimeline? Timeline
    {
        get => _timeline;
        set
        {
            CloseJumpBox();
            _timeline = value is { FrameCount: > 0 } ? value : null;
            _frame = 0;
            _button.IsEnabled = _timeline != null;
            _total.Text = _timeline is null ? "" : "/ " + PositionLabel.Total(_timeline);
            _label.Reserve = _timeline is null ? "m00s00f000" : Longest(_timeline);
            // The dashes of "no video" are wider than digits: they stand in the same box, over its padding.
            _line.Margin = new Thickness(_timeline is null ? 0 : Pad, 0, _timeline is null ? 0 : Pad, 0);
            ShowTotal();
            ShowColours();
            ShowFrame();
        }
    }

    /// <summary>The frame on screen. While the stamp is not on the bar nothing is drawn for it.</summary>
    public int Frame
    {
        get => _frame;
        set
        {
            if (_timeline is null) return;
            value = Math.Clamp(value, 0, _timeline.FrameCount - 1);
            if (value == _frame) return;
            _frame = value;
            if (Visibility == Visibility.Visible) ShowFrame();
        }
    }

    /// <summary>Danger or success fill and text: only for the bar preview in the settings.</summary>
    public ButtonTint Tint
    {
        get => _tint;
        set
        {
            _tint = value;
            ShowColours();
        }
    }

    /// <summary>Whether the total is shown next to the position; the controls bar switches it off when narrow.</summary>
    public bool ShowsTotal
    {
        get => _showsTotal;
        set
        {
            _showsTotal = value;
            ShowTotal();
        }
    }

    /// <summary>32, or less when its text is scaled up more than the bar.</summary>
    internal double BoxHeight { set => Height = _button.Height = value; }

    public bool IsJumpBoxOpen => _field.Visibility == Visibility.Visible;

    /// <summary>The position as the stamp writes it, e.g. m02s14f037, also while the stamp is not on the bar.</summary>
    public string Label => _timeline is null ? PositionLabel.Empty : PositionLabel.Format(_timeline, _frame);

    /// <summary>
    /// The box without the total (as wide as the video's longest stamp needs, the same with no video), and what the
    /// total adds to it: what the bar's layout rule needs to know.
    /// </summary>
    internal double BoxWidth => 2 * Pad + (_label.Face is { } face ? Math.Ceiling(Glyphs.Width(face, System.Windows.Documents.TextElement.GetFontSize(_label), _label.Reserve)) : 0);
    internal double TotalExtra => _total.Text.Length == 0 ? 0 : TotalGap + Math.Ceiling(_total.TextWidth);

    /// <summary>The message in the bubble, or null.</summary>
    public string? Error { get; private set; }

    internal TextBox JumpBox => _box;
    internal KitButton Button => _button;
    internal MonoText LabelElement => _label;
    internal MonoText TotalElement => _total;
    internal FrameworkElement BubbleContent => (FrameworkElement)_bubble.Child;

    public void OpenJumpBox()
    {
        if (_timeline is null || IsJumpBoxOpen) return;
        JumpOpening?.Invoke(this, EventArgs.Empty);
        JumpOpened?.Invoke(this, EventArgs.Empty); // may move Frame
        _button.Visibility = Visibility.Hidden;
        _field.Visibility = _ring.Visibility = Visibility.Visible;
        _box.Text = Label;
        UpdateLayout();
        _box.Focus();
        _box.SelectAll();
        _window = Window.GetWindow(this);
        if (_window is null) return;
        _window.PreviewMouseDown += OnWindowMouseDown;
        _window.LocationChanged += OnWindowMoved;
    }

    /// <summary>Closes the box without moving. Also call it when the video window is clicked.</summary>
    public void CloseJumpBox()
    {
        if (!IsJumpBoxOpen) return;
        ClearError();
        _field.Visibility = _ring.Visibility = Visibility.Collapsed;
        _button.Visibility = Visibility.Visible;
        if (_window != null)
        {
            _window.PreviewMouseDown -= OnWindowMouseDown;
            _window.LocationChanged -= OnWindowMoved;
            _window = null;
        }
        JumpClosed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>What Enter does.</summary>
    internal void Submit()
    {
        if (_timeline is null) return;
        var result = PositionLabel.Parse(_box.Text, _timeline);
        if (result.Frame is int frame)
        {
            JumpRequested?.Invoke(this, frame);
            CloseJumpBox();
            return;
        }
        Error = result.Error;
        _errorText.Text = Error;
        _field.SetResourceReference(Border.BorderBrushProperty, "danger");
        _ring.Visibility = Visibility.Collapsed;
        _box.SelectAll();
        _bubble.IsOpen = PresentationSource.FromVisual(this) != null;
        UIElementAutomationPeer.CreatePeerForElement(_errorText)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void ClearError()
    {
        if (Error is null) return;
        Error = null;
        _bubble.IsOpen = false;
        _field.SetResourceReference(Border.BorderBrushProperty, "border");
        _ring.Visibility = Visibility.Visible;
    }

    private void OnBoxKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                e.Handled = true;
                if (!e.IsRepeat) Submit();
                break;
            case Key.Escape or Key.Tab:
                e.Handled = true;
                CloseJumpBox();
                break;
            default:
                ClearError();
                break;
        }
    }

    private void OnWindowMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_field.IsMouseOver) CloseJumpBox();
    }

    /// <summary>A pop-up does not follow its window by itself.</summary>
    private void OnWindowMoved(object? sender, EventArgs e)
    {
        _bubble.HorizontalOffset += 1;
        _bubble.HorizontalOffset -= 1;
    }

    private void ShowFrame() => _label.Text = Label;

    private void ShowTotal() => _total.Visibility = _showsTotal && _total.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Text in "text", the total in "text-muted"; both grey with no video, both in the tint's colour in the preview.</summary>
    private void ShowColours()
    {
        string? tint = _tint switch { ButtonTint.Danger => "danger", ButtonTint.Success => "success", _ => null };
        _tintFill.Visibility = tint is null ? Visibility.Collapsed : Visibility.Visible;
        if (tint != null) _tintFill.SetResourceReference(Border.BackgroundProperty, tint + "-tint");
        _button.SetResourceReference(Control.ForegroundProperty, tint ?? (_button.IsEnabled ? "text" : "text-disabled"));
        _total.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, tint ?? (_button.IsEnabled ? "text-muted" : "text-disabled"));
    }

    /// <summary>The stamp came back onto the bar: it shows the frame it missed.</summary>
    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == VisibilityProperty && Visibility == Visibility.Visible) ShowFrame();
    }

    /// <summary>As long as the total, or longer when a second has 1,000 frames or more (looked up in the first one).</summary>
    private static string Longest(IFrameTimeline timeline)
    {
        int endOfFirstSecond = timeline.FrameAt(1, 0) is int next and > 0 ? next - 1 : timeline.FrameCount - 1;
        int extraDigits = Math.Max(timeline.Locate(endOfFirstSecond).Ordinal.ToString().Length - 3, 0);
        int hours = timeline.Locate(timeline.FrameCount - 1).Second / 3600;
        return (hours > 0 ? "h" + new string('0', $"{hours:00}".Length) : "") + "m00s00f" + new string('0', 3 + extraDigits);
    }

    /// <summary>Tells screen readers the position without costing anything per frame.</summary>
    private sealed class ReadoutButton(PositionReadout owner) : KitButton
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this, owner);

        private sealed class Peer(ReadoutButton button, PositionReadout readout) : ButtonAutomationPeer(button), IValueProvider
        {
            public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.Value ? this : base.GetPattern(pattern);
            public string Value => readout.Label;
            public bool IsReadOnly => true;
            public void SetValue(string value) => throw new InvalidOperationException();
        }
    }
}
