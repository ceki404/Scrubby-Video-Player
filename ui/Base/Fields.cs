using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace FramePlayer.Ui;

/// <summary>What text field and search field share: the box 36 high, the placeholder, and the focus ring.</summary>
public abstract class FieldBase : Decorator
{
    private readonly TextBlock _placeholder = new() { IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Border _ring = new()
    {
        BorderThickness = new Thickness(Metrics.FocusRing), CornerRadius = new CornerRadius(12), Margin = new Thickness(-(Metrics.FocusRing + Metrics.FocusGap)),
        IsHitTestVisible = false, Visibility = Visibility.Collapsed,
    };

    /// <param name="left">Room left of the text, for an icon.</param>
    /// <param name="right">Room right of the text, for a button.</param>
    private protected FieldBase(double left, double right)
    {
        Box = new TextBox { Padding = new Thickness(left - 2, 0, right - 2, 0) }; // the box keeps 2 to itself on either side
        Box.SetResourceReference(StyleProperty, "field-bare");
        Box.ContextMenu = null;
        _placeholder.Margin = new Thickness(left, 0, right, 0);
        _placeholder.SetResourceReference(StyleProperty, "body");
        _placeholder.SetResourceReference(TextBlock.ForegroundProperty, "text-muted");
        _ring.SetResourceReference(Border.BorderBrushProperty, "focus");
        Back.SetResourceReference(Border.BackgroundProperty, "field");
        Back.SetResourceReference(Border.BorderBrushProperty, "border");
        Field = new Grid { Children = { Back, _placeholder, Box, _ring } };
        Field.SetResourceReference(HeightProperty, "control-h");
        IsEnabledChanged += (_, _) => Opacity = IsEnabled ? 1 : 0.45;

        Box.TextChanged += (_, _) =>
        {
            _placeholder.Visibility = Box.Text.Length == 0 ? Visibility.Visible : Visibility.Hidden;
            OnTextChanged();
            TextChanged?.Invoke(this, EventArgs.Empty);
        };
        Box.IsKeyboardFocusedChanged += (_, _) =>
        {
            ShowRing();
            OnFocusChanged();
        };
        Box.PreviewKeyDown += (_, e) => OnBoxKey(e);
    }

    /// <summary>After every change of the text, by the user or by code.</summary>
    public event EventHandler? TextChanged;

    public string Text { get => Box.Text; set => Box.Text = value; }

    /// <summary>Muted text shown while the field is empty.</summary>
    public string Placeholder
    {
        get => _placeholder.Text;
        set
        {
            // The placeholder names the field for screen readers until a label does.
            if (AutomationProperties.GetName(Box) is var name && (string.IsNullOrEmpty(name) || name == _placeholder.Text)) AutomationProperties.SetName(Box, value);
            _placeholder.Text = value;
        }
    }

    /// <summary>The text box inside: for the focus, the selection and its name for screen readers.</summary>
    public TextBox Box { get; }

    internal Border Back { get; } = new() { CornerRadius = Metrics.RadiusMd, BorderThickness = new Thickness(1) };
    internal Grid Field { get; }
    internal bool ShowsRing => _ring.Visibility == Visibility.Visible;

    /// <summary>A field being typed in always shows the ring, also after a click; a refused entry hides it.</summary>
    private protected void ShowRing() => _ring.Visibility = Box.IsKeyboardFocused && !HidesRing ? Visibility.Visible : Visibility.Collapsed;

    private protected virtual bool HidesRing => false;
    private protected virtual void OnFocusChanged() { }
    private protected virtual void OnTextChanged() { }
    private protected virtual void OnBoxKey(KeyEventArgs e) { }
}

/// <summary>
/// The text field (DESIGN.md 2.8): "field" fill with a 1 px "border", an optional label above. Enter accepts
/// (Submitted); Esc gives up and puts the old text back (Cancelled). A refused entry: set Error to one sentence; the
/// edge turns "danger", the sentence shows below, and both clear on the next keystroke.
/// </summary>
public sealed class TextField : FieldBase
{
    private readonly TextBlock _label = new() { Margin = new Thickness(0, 0, 0, Metrics.Space1), Visibility = Visibility.Collapsed };
    private readonly TextBlock _error = new() { Margin = new Thickness(0, Metrics.Space1, 0, 0), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private bool _exact;
    private string _before = "";

    public TextField() : base(Metrics.Space3, Metrics.Space3)
    {
        _label.SetResourceReference(StyleProperty, "note");
        _label.SetResourceReference(TextBlock.ForegroundProperty, "text-muted");
        _error.SetResourceReference(StyleProperty, "note");
        _error.SetResourceReference(TextBlock.ForegroundProperty, "danger");
        AutomationProperties.SetLiveSetting(_error, AutomationLiveSetting.Polite);
        Child = new StackPanel { Children = { _label, Field, _error } };
    }

    /// <summary>Enter was pressed.</summary>
    public event EventHandler? Submitted;
    /// <summary>Esc was pressed: the text is what it was when the field got the focus, or was last submitted.</summary>
    public event EventHandler? Cancelled;

    /// <summary>The label above the field; null = none.</summary>
    public string? Label
    {
        get => _label.Visibility == Visibility.Visible ? _label.Text : null;
        set
        {
            _label.Text = value ?? "";
            _label.Visibility = value is null ? Visibility.Collapsed : Visibility.Visible;
            if (value != null) AutomationProperties.SetName(Box, value);
        }
    }

    /// <summary>One sentence about why the entry was refused. Null = fine. The next keystroke clears it.</summary>
    public string? Error
    {
        get => _error.Visibility == Visibility.Visible ? _error.Text : null;
        set
        {
            _error.Text = value ?? "";
            _error.Visibility = value is null ? Visibility.Collapsed : Visibility.Visible;
            Back.SetResourceReference(Border.BorderBrushProperty, value is null ? "border" : "danger");
            ShowRing();
        }
    }

    /// <summary>"readout" style instead of "body": for exact values such as positions.</summary>
    public bool IsExact
    {
        get => _exact;
        set
        {
            _exact = value;
            Box.SetResourceReference(Control.FontFamilyProperty, value ? "font-mono" : "font-sans");
            Box.FontWeight = value ? FontWeights.Medium : FontWeights.Regular;
        }
    }

    internal TextBlock ErrorElement => _error;

    private protected override bool HidesRing => Error != null;

    private protected override void OnFocusChanged()
    {
        if (Box.IsKeyboardFocused) _before = Box.Text;
    }

    private protected override void OnTextChanged()
    {
        if (Box.IsKeyboardFocused) Error = null;
    }

    private protected override void OnBoxKey(KeyEventArgs e)
    {
        if (e.IsRepeat || e.Key is not (Key.Enter or Key.Escape)) return;
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            Submitted?.Invoke(this, EventArgs.Empty);
            if (Error is null) _before = Box.Text;
            return;
        }
        // With nothing to give up, Esc is left alone, so the window can still act on it.
        if (Box.Text == _before && Error is null) return;
        e.Handled = true;
        Box.Text = _before;
        Error = null;
        Box.SelectAll();
        Cancelled?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>
/// The search field (DESIGN.md 2.9): "block" fill without an edge, a magnifier, and a compact button that clears the
/// text once there is some. Esc clears too; with nothing to clear it leaves the key alone, so the window can still
/// close on it.
/// </summary>
public sealed class SearchField : FieldBase
{
    public SearchField() : base(Metrics.Space3 + Metrics.IconSize + Metrics.Space2, Metrics.Space1 + Metrics.CompactButton + Metrics.Space1)
    {
        Back.BorderThickness = new Thickness(0);
        Back.SetResourceReference(Border.BackgroundProperty, "block");
        var magnifier = new Icon { Kind = "search", Margin = new Thickness(Metrics.Space3, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        magnifier.SetResourceReference(Icon.ForegroundProperty, "text-muted");
        ClearButton = new IconButton
        {
            Icon = "clear", Label = "Clear search", Focusable = false, Visibility = Visibility.Collapsed,
            Margin = new Thickness(0, 0, Metrics.Space1, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
        };
        ClearButton.SetResourceReference(StyleProperty, "icon-button-compact");
        ClearButton.SetResourceReference(Control.ForegroundProperty, "text-muted");
        ClearButton.MouseEnter += (_, _) => ClearButton.SetResourceReference(Control.ForegroundProperty, "text");
        ClearButton.MouseLeave += (_, _) => ClearButton.SetResourceReference(Control.ForegroundProperty, "text-muted");
        ClearButton.Click += (_, _) =>
        {
            Clear();
            Box.Focus();
        };
        Field.Children.Insert(Field.Children.Count - 1, magnifier); // below the ring
        Field.Children.Insert(Field.Children.Count - 1, ClearButton);
        Placeholder = "Search";
        Child = Field;
    }

    public IconButton ClearButton { get; }

    /// <summary>Empties the field.</summary>
    public void Clear() => Box.Clear();

    private protected override void OnTextChanged() => ClearButton.Visibility = Box.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    private protected override void OnBoxKey(KeyEventArgs e)
    {
        if (e.Key != Key.Escape || Box.Text.Length == 0) return;
        e.Handled = true;
        Clear();
    }
}
