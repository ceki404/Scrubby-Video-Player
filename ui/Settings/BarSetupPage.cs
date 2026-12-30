using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>
/// Control bar setup (DESIGN.md 6.6): the page one level under Appearance. The preview card has a slot for the real
/// controls bar; the page says what that bar has to show (Preview) and when it changes (PreviewChanged).
/// </summary>
internal sealed class BarSetupPage : StackPanel
{
    public const string NoLine = "Point at a line to see what it changes.";
    public const string Note = "Changes apply at once. The frame stamp needs frame scrubbing.";

    private static readonly (BarPart Part, string Title, string Help)[] Lines =
    [
        (BarPart.FrameScrubbing, "Frame scrubbing", "The step keys and the 3× scrub. Switched off, they do nothing, the frame stamp is hidden and Scrubby uses far less graphics memory."),
        (BarPart.FrameStamp, "Frame stamp", "The position read-out, such as m00s10f100. Switched off, the Jump key still works: the stamp shows while you type."),
        (BarPart.PanAndZoom, "Pan and zoom", "Zooming with the wheel and panning with the left button. Switched off, the picture always fits the window and the two reset buttons leave the bar."),
        (BarPart.ClipOptions, "Clip options", "The loop range and saving it as a clip. Switched off, both buttons leave the bar and a range that was set is dropped."),
    ];

    private readonly SettingsContext _context;
    private readonly PreviewFrame _frame = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly StackPanel _left;
    private readonly Block _block;
    private readonly TextBlock _help = SettingsParts.Text(NoLine, "note", "text-muted");
    private readonly StackPanel _legend = new() { Margin = new Thickness(0, Metrics.Space3, 0, 0) };
    private readonly Dictionary<BarPart, (Row Row, Switch Toggle)> _lines = [];
    private BarPart? _pointer, _ring;
    private BarParts _shown;
    private bool _isShown;

    public BarSetupPage(SettingsContext context)
    {
        _context = context;
        var card = new Border { Padding = new Thickness(Metrics.Space3), CornerRadius = Metrics.RadiusLg, Child = _frame };
        card.SetResourceReference(Border.BackgroundProperty, "block");

        _help.TextWrapping = TextWrapping.Wrap;
        _legend.Children.Add(LegendLine("danger", "Would be removed", 0));
        _legend.Children.Add(LegendLine("success", "Would be added", Metrics.Space2));
        _left = new StackPanel { Margin = new Thickness(Metrics.Space4, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Children = { _help, _legend } };

        _block = new Block { Note = Note, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        foreach (var (part, title, _) in Lines)
        {
            var toggle = new Switch();
            var row = SettingsParts.SwitchRow(title, toggle);
            toggle.Toggled += (_, _) =>
            {
                context.Settings.Update(s => s with { Bar = s.Bar.With(part, toggle.IsOn) });
                Refresh();
            };
            // "On the line": the pointer anywhere on the row, or the ring on its switch.
            row.MouseEnter += (_, _) => Point(part);
            row.MouseLeave += (_, _) => { if (_pointer == part) Point(null); };
            row.PreviewMouseDown += (_, _) => Ring(null);
            toggle.GotKeyboardFocus += (_, _) => { if (InputManager.Current.MostRecentInputDevice is KeyboardDevice) Ring(part); };
            toggle.LostKeyboardFocus += (_, _) => { if (_ring == part) Ring(null); };
            toggle.PreviewKeyDown += (_, _) => Ring(part);
            _lines[part] = (row, toggle);
            _block.Rows.Add(row);
        }

        Children.Add(card);
        Children.Add(new Grid { Margin = new Thickness(0, Metrics.Space5, 0, 0), Children = { _left, _block } });
        SetWidths(240, Metrics.BlockMaxWidth);
        _shown = context.Settings.Current.Bar;
        ShowParts();
    }

    /// <summary>The preview changed: another line has the pointer or the ring, or a switch was flipped.</summary>
    public event EventHandler? PreviewChanged;

    /// <summary>The element in the preview card: laid out 880 wide, drawn at 680 / 880.</summary>
    public UIElement? PreviewElement { get => _frame.Child; set => _frame.Child = value; }

    /// <summary>What the preview has to show: the layout, and which of its parts are tinted how.</summary>
    public BarPreview Preview => BarLayout.Preview(_context.Settings.Current.Bar, Hovered);

    /// <summary>The line under the pointer, else the one with the ring.</summary>
    public BarPart? Hovered => _pointer ?? _ring;

    /// <summary>The page is on screen. Hidden, no line counts as pointed at.</summary>
    public bool IsShown
    {
        get => _isShown;
        set
        {
            _isShown = value;
            if (!value && (_pointer ?? _ring) != null)
            {
                _pointer = _ring = null;
                ShowHelp();
            }
        }
    }

    /// <summary>The two columns of the window, 24 apart.</summary>
    public void SetWidths(double left, double right) => (_left.Width, _block.Width) = (left - Metrics.Space4, right);

    internal PreviewFrame Frame => _frame;
    internal string HelpText => _help.Text;
    internal bool ShowsLegend => _legend.Visibility == Visibility.Visible;
    internal Switch Toggle(BarPart part) => _lines[part].Toggle;
    internal Row Line(BarPart part) => _lines[part].Row;

    public RevealTarget Target(BarPart part) => new(_lines[part].Toggle, Radius: -1);

    public void FocusFirst() => _lines[BarPart.FrameScrubbing].Toggle.Focus();

    /// <summary>The settings changed: show the switches as they are stored.</summary>
    public void Refresh()
    {
        if (_shown == _context.Settings.Current.Bar) return;
        _shown = _context.Settings.Current.Bar;
        ShowParts();
        PreviewChanged?.Invoke(this, EventArgs.Empty);
    }

    internal void Point(BarPart? part)
    {
        if (_pointer == part) return;
        _pointer = part;
        ShowHelp();
    }

    internal void Ring(BarPart? part)
    {
        if (_ring == part) return;
        _ring = part;
        ShowHelp();
    }

    private void ShowParts()
    {
        foreach (var (part, (row, toggle)) in _lines)
        {
            toggle.IsOn = _shown[part];
            toggle.IsEnabled = _shown.CanSwitch(part);
            row.TitleElement.SetResourceReference(TextBlock.ForegroundProperty, toggle.IsEnabled ? "text" : "text-disabled");
        }
    }

    private void ShowHelp()
    {
        _help.Text = Hovered is { } part ? Lines.First(l => l.Part == part).Help : NoLine;
        _legend.Visibility = Hovered is null ? Visibility.Visible : Visibility.Collapsed;
        PreviewChanged?.Invoke(this, EventArgs.Empty);
    }

    private static StackPanel LegendLine(string colour, string text, double above)
    {
        var square = new Border { Width = 12, Height = 12, CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
        square.SetResourceReference(Border.BackgroundProperty, colour + "-tint");
        square.SetResourceReference(Border.BorderBrushProperty, colour);
        var label = SettingsParts.Text(text, "note", "text-muted");
        label.Margin = new Thickness(Metrics.Space2, 0, 0, 0);
        return new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, above, 0, 0), Children = { square, label } };
    }

    /// <summary>
    /// The frame in the preview card: 680 wide, radius 8, clips what it holds. Its child is laid out 880 wide and drawn
    /// smaller; the pointer, the keyboard and screen readers do not reach it.
    /// </summary>
    internal sealed class PreviewFrame : FrameworkElement
    {
        public const double ShownWidth = 680, LaidOutWidth = 880, EmptyHeight = 74;
        private const double Scale = ShownWidth / LaidOutWidth;

        private readonly Border _holder = new() { RenderTransform = new ScaleTransform(Scale, Scale) };

        public PreviewFrame()
        {
            IsHitTestVisible = false;
            Focusable = false;
            KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.None);
            KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.None);
            KeyboardNavigation.SetIsTabStop(_holder, false);
            ToolTipService.SetIsEnabled(this, false);
            AddVisualChild(_holder);
            AddLogicalChild(_holder);
        }

        public UIElement? Child { get => _holder.Child; set { _holder.Child = value; InvalidateMeasure(); } }

        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => _holder;

        protected override Size MeasureOverride(Size availableSize)
        {
            _holder.Measure(new Size(LaidOutWidth, double.PositiveInfinity));
            return new Size(ShownWidth, _holder.Child is null ? EmptyHeight : Math.Round(_holder.DesiredSize.Height * Scale));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            _holder.Arrange(new Rect(0, 0, LaidOutWidth, _holder.DesiredSize.Height));
            Clip = new RectangleGeometry(new Rect(finalSize), Metrics.RadiusMd.TopLeft, Metrics.RadiusMd.TopLeft);
            return finalSize;
        }

        protected override AutomationPeer OnCreateAutomationPeer() => new HiddenPeer(this);

        /// <summary>Nothing of the preview is read out.</summary>
        private sealed class HiddenPeer(FrameworkElement owner) : FrameworkElementAutomationPeer(owner)
        {
            protected override List<AutomationPeer>? GetChildrenCore() => null;
            protected override bool IsControlElementCore() => false;
            protected override bool IsContentElementCore() => false;
        }
    }
}
