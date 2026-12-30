using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>Settings → Appearance (DESIGN.md 6.5) with the Tags block (6.7).</summary>
internal sealed class AppearanceSection : SectionView
{
    public const string TagsNote = "Tags mark videos in the lists with a small coloured flag. Lowering the number hides the higher tags and keeps their marks.";

    public const string BarNote = "The timeline label shows the position while you drag on the timeline. It always shows the time while the frame stamp is off.";

    public const string SizesNote = "The read-outs are the two times beside the timeline and the frame stamp. With the switch off, they follow the text size.";
    private static readonly IReadOnlyList<int> TextSizes = AppSettings.TextSizes;

    private readonly SettingsContext _context;
    private readonly Row _accentName = new() { Title = "Accent colour", Value = "" };
    private readonly Row _textRow = new() { Title = SettingsIndex.Line(SettingId.TextSize).Title }, _barRow = new() { Title = SettingsIndex.Line(SettingId.BarSize).Title };

    public AppearanceSection(SettingsContext context) : base(SettingsSection.Appearance)
    {
        _context = context;
        var settings = context.Settings;
        ThemeChoice = SettingsParts.Choice("Theme", [("Dark", AppTheme.Dark), ("Light", AppTheme.Light)], theme => settings.Update(s => s with { Theme = theme }));
        Swatches.SelectionChanged += (_, _) =>
        {
            if (Enum.TryParse<Accent>(Swatches.Selected, true, out var accent)) settings.Update(s => s with { Accent = accent });
        };
        Add(new Block { Title = "Theme", Rows = { ThemeChoice, _accentName, Swatches }, Note = "The video area stays black in both themes." });

        TextSize.ValueChanging += (_, _) => _textRow.Value = SettingsText.Size(TextSizes[(int)TextSize.Value]);
        // Taken over once the slider is let go: everything here moves with it.
        TextSize.ValueChosen += (_, _) => settings.Update(s => s with { TextSize = TextSizes[(int)TextSize.Value] });
        (BarSize.Minimum, BarSize.Maximum) = (AppSettings.MinBarSize, AppSettings.MaxBarSize);
        BarSize.ValueChanging += (_, size) => settings.Update(s => s with { BarSize = size });
        ReadoutsFollowBar.Toggled += (_, _) => settings.Update(s => s with { ReadoutsFollowBar = ReadoutsFollowBar.IsOn });
        Add(new Block
        {
            Title = "Sizes", Note = SizesNote,
            Rows = { WithSlider(_textRow, TextSize), WithSlider(_barRow, BarSize), SettingsParts.SwitchRow(SettingsIndex.Line(SettingId.ReadoutsFollowBar).Title, ReadoutsFollowBar) },
        });

        TimelineLabel = SettingsParts.Choice(SettingsIndex.Line(SettingId.TimelineLabel).Title, Enum.GetValues<TimelineLabel>().Select(l => (SettingsText.Label(l), l)),
            label => settings.Update(s => s with { TimelineLabel = label }));
        BarSetup.Click += (_, _) => context.OpenBarSetup();
        Add(new Block { Title = "Controls bar", Rows = { BarSetup, TimelineLabel }, Note = BarNote });

        TagCount.Stepped += (_, direction) => settings.Update(s => s with { Tags = s.Tags.WithCount(s.Tags.Count + direction) });
        AutomationProperties.SetName(TagCount, "Number of tags");
        TagCountRow = new Row { Title = "Number of tags", Trailing = TagCount };
        var tags = Add(new Block { Title = "Tags", Rows = { TagCountRow }, Note = TagsNote });
        for (int i = 0; i < TagSet.MaxCount; i++)
        {
            var row = new TagRow(i, settings);
            TagRows.Add(row);
            tags.Rows.Add(row);
        }
        Refresh();
    }

    public DropDown ThemeChoice { get; }
    public AccentPicker Swatches { get; } = new();
    /// <summary>One step per text size: its value is the place in AppSettings.TextSizes.</summary>
    public Slider TextSize { get; } = new() { Maximum = AppSettings.TextSizes.Count - 1 };
    public Slider BarSize { get; } = new();
    public Switch ReadoutsFollowBar { get; } = new();
    internal string TextSizeText => _textRow.Value ?? "";
    internal string BarSizeText => _barRow.Value ?? "";
    public string AccentName => _accentName.Value ?? "";
    public Row BarSetup { get; } = new() { Title = SettingsIndex.BarSetupTitle, Value = "", ShowsChevron = true, IsClickable = true };
    public DropDown TimelineLabel { get; }
    public Stepper TagCount { get; } = new() { ValueWidth = 28 };
    public Row TagCountRow { get; }
    public List<TagRow> TagRows { get; } = [];

    /// <summary>A row with its value, and the slider for it below.</summary>
    private static StackPanel WithSlider(Row row, Slider slider)
    {
        SettingsParts.Readout(row, SettingsText.Size(100));
        AutomationProperties.SetName(slider, row.Title);
        slider.Margin = new Thickness(Metrics.Space4, 0, Metrics.Space4, Metrics.Space3);
        return new StackPanel { Children = { row, slider } };
    }

    public override void Refresh()
    {
        var s = _context.Settings.Current;
        if (!TextSize.IsDragging)
        {
            TextSize.Value = Math.Max(TextSizes.ToList().IndexOf(s.TextSize), 0);
            _textRow.Value = SettingsText.Size(s.TextSize);
        }
        if (!BarSize.IsDragging) BarSize.Value = s.BarSize;
        _barRow.Value = SettingsText.Size((int)Math.Round(s.BarSize));
        ReadoutsFollowBar.IsOn = s.ReadoutsFollowBar;
        ThemeChoice.SelectedValue = s.Theme;
        Swatches.Selected = SettingsText.AccentKey(s.Accent);
        _accentName.Value = Theme.AccentLabel(Swatches.Selected);
        BarSetup.Value = SettingsText.BarCount(s.Bar);
        TimelineLabel.SelectedValue = s.TimelineLabel;
        TagCount.Value = s.Tags.Count.ToString();
        (TagCount.CanStepDown, TagCount.CanStepUp) = (s.Tags.Count > 0, s.Tags.Count < TagSet.MaxCount);
        foreach (var row in TagRows) row.Show(s.Tags);
    }

    public override RevealTarget? Target(SettingLine line) => line.Id switch
    {
        SettingId.Theme => new(ThemeChoice, Inside: true),
        SettingId.Accent => new(Swatches.Swatches.First(s => s.IsSelected)),
        SettingId.TextSize => new(TextSize),
        SettingId.BarSize => new(BarSize),
        SettingId.ReadoutsFollowBar => new(ReadoutsFollowBar, Radius: -1),
        SettingId.BarSetup => new(BarSetup, Inside: true),
        SettingId.TimelineLabel => new(TimelineLabel, Inside: true),
        SettingId.TagCount => new(TagCountRow, Inside: true),
        SettingId.TagList when _context.Settings.Current.Tags.Count > 0 => new(TagRows[0].NameField.Box, Ring: false),
        SettingId.TagList => new(TagCountRow, Inside: true),
        _ => null,
    };
}

/// <summary>One tag: its flag, its name and the button for its colour.</summary>
internal sealed class TagRow : Grid
{
    public const int MaxNameLength = 24;

    private readonly int _index;
    private readonly SettingsStore _settings;
    private readonly TagFlag _flag = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private bool _showing;

    public TagRow(int index, SettingsStore settings)
    {
        (_index, _settings) = (index, settings);
        SetResourceReference(HeightProperty, "row-h");
        Margin = new Thickness(Metrics.Space4, 0, Metrics.Space4 - 6, 0); // the chip of the colour button ends 16 from the edge
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Metrics.IconSize + Metrics.Space3) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(220) });
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var box = new Border { Width = Metrics.IconSize, Height = Metrics.IconSize, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Child = _flag };
        NameField.Box.MaxLength = MaxNameLength;
        AutomationProperties.SetName(NameField.Box, $"Name of tag {index + 1}");
        NameField.TextChanged += (_, _) =>
        {
            if (!_showing) _settings.Update(s => s with { Tags = s.Tags.WithName(_index, NameField.Text) });
        };
        // Left empty, the field shows the name the tag went back to.
        NameField.Box.LostKeyboardFocus += (_, _) => Show(_settings.Current.Tags);
        ColourButton = new TagColourButton(index);
        ColourButton.Chosen += colour => _settings.Update(s => s with { Tags = s.Tags.WithColour(_index, colour) });
        SetColumn(NameField, 1);
        SetColumn(ColourButton, 3);
        Children.Add(box);
        Children.Add(NameField);
        Children.Add(ColourButton);
    }

    public TextField NameField { get; } = new() { VerticalAlignment = VerticalAlignment.Center };
    public TagColourButton ColourButton { get; }
    public string FlagColour => _flag.Color;

    public void Show(TagSet tags)
    {
        if (tags[_index] is not { } tag)
        {
            Visibility = Visibility.Collapsed;
            ColourButton.IsOpen = false;
            return;
        }
        Visibility = Visibility.Visible;
        _flag.Color = SettingsText.TagColour(tag.Colour);
        ColourButton.Show(tags);
        if (NameField.Box.IsKeyboardFocused || NameField.Text == tag.Name) return;
        _showing = true;
        NameField.Text = tag.Name;
        _showing = false;
    }
}

/// <summary>
/// The colour button of a tag: 32 x 32 with a chip in the tag's colour, and the list of the eight colours under it
/// (DESIGN.md 6.7). The keyboard focus stays on the button while the list is open.
/// </summary>
internal sealed class TagColourButton : KitButton
{
    private const int PerLine = 4;
    private const double ChipSize = 32;

    private static readonly DependencyProperty FillProperty = Paint("Fill"), HoverProperty = Paint("Hover"), PressedProperty = Paint("Pressed");

    private readonly int _index;
    private readonly Canvas _chips = new() { Width = PerLine * ChipSize + (PerLine - 1) * Metrics.Space2, Height = 2 * ChipSize + Metrics.Space2 };
    private readonly PopupFrame _frame;
    private readonly Popup _popup;
    private TagSet _tags = TagSet.Default;
    private Window? _window;

    public TagColourButton(int index)
    {
        _index = index;
        Template = null; // drawn by hand
        Width = Height = 32;
        VerticalAlignment = VerticalAlignment.Center;
        SetResourceReference(FocusVisualStyleProperty, "focus-ring");
        SetResourceReference(HoverProperty, "block-hover");
        SetResourceReference(PressedProperty, "block-pressed");
        Tip.SetText(this, "Change colour");
        AutomationProperties.SetName(this, $"Colour of tag {index + 1}");

        foreach (var colour in Enum.GetValues<TagColour>())
        {
            var chip = new Chip(colour);
            Canvas.SetLeft(chip, (int)colour % PerLine * (ChipSize + Metrics.Space2));
            Canvas.SetTop(chip, (int)colour / PerLine * (ChipSize + Metrics.Space2));
            chip.MouseEnter += (_, _) => Highlight(chip.CanChoose ? chip.Colour : null);
            chip.MouseLeftButtonUp += (_, _) => Choose(chip);
            _chips.Children.Add(chip);
        }
        _frame = new PopupFrame { Padding = new Thickness(Metrics.Space3), Content = _chips };
        _popup = new Popup { AllowsTransparency = true, StaysOpen = true, PlacementTarget = this, Placement = PlacementMode.Custom, Child = _frame };
        _popup.CustomPopupPlacementCallback = Place;
        _popup.Opened += (_, _) => Motion.FadeIn(_frame);
        AddLogicalChild(_popup); // so the list has the colours of where the button stands
        // Being its logical child, the list also passes its mouse events on to this button, which would take the mouse
        // for itself on a press; the release then never reached the choice under the pointer.
        _frame.MouseLeftButtonDown += (_, e) => e.Handled = true;
        _frame.MouseLeftButtonUp += (_, e) => e.Handled = true;
        Unloaded += (_, _) => IsOpen = false;
        IsKeyboardFocusedChanged += (_, _) =>
        {
            if (!IsKeyboardFocused) IsOpen = false;
        };
    }

    /// <summary>A free colour was chosen in the list.</summary>
    public event Action<TagColour>? Chosen;

    public bool IsOpen
    {
        get => _popup.IsOpen;
        set
        {
            if (value == _popup.IsOpen || (value && !IsEnabled)) return;
            if (value) Highlight(_tags[_index]?.Colour);
            _popup.IsOpen = value;
            Watch(value);
            InvalidateVisual();
        }
    }

    internal IEnumerable<Chip> Chips => _chips.Children.OfType<Chip>();
    internal TagColour? Highlighted => Chips.FirstOrDefault(c => c.IsHighlighted)?.Colour;
    internal string ShownColour { get; private set; } = "";
    internal FrameworkElement PopupContent => _frame;

    public void Show(TagSet tags)
    {
        _tags = tags;
        if (tags[_index] is not { } tag) return;
        ShownColour = SettingsText.TagColour(tag.Colour);
        SetResourceReference(FillProperty, "accent-" + ShownColour);
        foreach (var chip in Chips)
        {
            var user = tags.Active.FirstOrDefault(t => t.Index != _index && t.Colour == chip.Colour);
            chip.Show(isOwn: chip.Colour == tag.Colour, usedBy: user?.Name);
        }
    }

    internal void Choose(Chip chip)
    {
        if (!chip.CanChoose) return;
        IsOpen = false;
        if (!chip.IsOwn) Chosen?.Invoke(chip.Colour);
    }

    protected override void OnClick()
    {
        base.OnClick();
        if (!IsOpen) Focus(); // the keys of the open list arrive here
        IsOpen = !IsOpen;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (!IsOpen || Keyboard.Modifiers != ModifierKeys.None)
        {
            base.OnKeyDown(e); // Space and Enter open, as a click
            return;
        }
        var chips = Chips.ToList();
        int at = chips.FindIndex(c => c.IsHighlighted);
        switch (e.Key)
        {
            case Key.Escape: IsOpen = false; break;
            case Key.Enter or Key.Space:
                if (!e.IsRepeat && at >= 0) Choose(chips[at]);
                break;
            case Key.Left: Move(at, -1, false); break;
            case Key.Right: Move(at, 1, false); break;
            case Key.Up: Move(at, -PerLine, true); break;
            case Key.Down: Move(at, PerLine, true); break;
            default: return;
        }
        e.Handled = true;

        // The next chip that can be chosen: along the reading order, or straight up or down.
        void Move(int from, int step, bool sameColumn)
        {
            for (int i = from + step; i >= 0 && i < chips.Count; i += sameColumn ? step : Math.Sign(step))
                if (chips[i].CanChoose) { Highlight(chips[i].Colour); return; }
        }
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.Key == Key.Space && !IsOpen && !IsPressed) { e.Handled = true; return; } // it chose on its way down
        base.OnKeyUp(e);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var box = new Rect(RenderSize);
        var back = IsPressed ? GetValue(PressedProperty) : IsMouseOver || IsOpen ? GetValue(HoverProperty) : null;
        dc.DrawRoundedRectangle(Brushes.Transparent, null, box, 8, 8);
        if (back != null) dc.DrawRoundedRectangle((Brush)back, null, box, 8, 8);
        dc.DrawRoundedRectangle((Brush?)GetValue(FillProperty), null, new Rect((box.Width - 20) / 2, (box.Height - 20) / 2, 20, 20), 6, 6);
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == IsMouseOverProperty || e.Property == IsPressedProperty) InvalidateVisual();
    }

    private void Highlight(TagColour? colour)
    {
        foreach (var chip in Chips) chip.IsHighlighted = chip.Colour == colour;
    }

    private void Watch(bool open)
    {
        if (_window != null)
        {
            _window.PreviewMouseDown -= OnWindowMouseDown;
            _window.Deactivated -= OnWindowLeft;
            _window.LocationChanged -= OnWindowLeft;
            _window = null;
        }
        if (!open || Window.GetWindow(this) is not { } window) return;
        _window = window;
        window.PreviewMouseDown += OnWindowMouseDown;
        window.Deactivated += OnWindowLeft;
        window.LocationChanged += OnWindowLeft;
    }

    private void OnWindowMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!IsMouseOver && !_frame.IsMouseOver) IsOpen = false;
    }

    private void OnWindowLeft(object? sender, EventArgs e) => IsOpen = false;

    /// <summary>Under the button, its right edge on the button's; above it when there is no room below.</summary>
    private CustomPopupPlacement[] Place(Size popup, Size target, Point offset)
    {
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double x = target.Width - popup.Width + Metrics.ShadowRoom.Right * scale;
        var below = new Point(x, target.Height - Metrics.ShadowRoom.Top * scale + Metrics.Space1 * scale);
        var above = new Point(x, -popup.Height + Metrics.ShadowRoom.Bottom * scale - Metrics.Space1 * scale);
        return [new CustomPopupPlacement(below, PopupPrimaryAxis.Horizontal), new CustomPopupPlacement(above, PopupPrimaryAxis.Horizontal)];
    }

    private static DependencyProperty Paint(string name) => DependencyProperty.Register(name, typeof(Brush), typeof(TagColourButton),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>One colour of the list: 32 x 32, radius 8.</summary>
    internal sealed class Chip : FrameworkElement
    {
        private static readonly DependencyProperty FillProperty = Paint("Fill"), RingProperty = Paint("Ring"), TickProperty = Paint("Tick"), FocusProperty = Paint("Focus");
        private bool _highlighted;

        public Chip(TagColour colour)
        {
            Colour = colour;
            Width = Height = ChipSize;
            SetResourceReference(FillProperty, "accent-" + SettingsText.TagColour(colour));
            SetResourceReference(RingProperty, "text");
            SetResourceReference(TickProperty, "on-accent");
            SetResourceReference(FocusProperty, "focus");
        }

        public TagColour Colour { get; }
        public bool IsOwn { get; private set; }
        public string? UsedBy { get; private set; }
        public bool CanChoose => UsedBy is null;
        public bool IsHighlighted { get => _highlighted; set { _highlighted = value; InvalidateVisual(); } }
        public string? TipText => Tip.GetText(this);

        public void Show(bool isOwn, string? usedBy)
        {
            (IsOwn, UsedBy) = (isOwn, usedBy);
            Opacity = usedBy is null ? 1 : 0.3;
            Tip.SetText(this, usedBy is null ? Theme.AccentLabel(SettingsText.TagColour(Colour)) : "Used by " + usedBy);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            var box = new Rect(RenderSize);
            dc.DrawRoundedRectangle((Brush?)GetValue(FillProperty), null, box, 8, 8);
            box.Inflate(3, 3); // 2 away, and half the line
            if (IsOwn)
            {
                dc.DrawRoundedRectangle(null, new Pen((Brush?)GetValue(RingProperty), 2), box, 11, 11);
                dc.PushTransform(new TranslateTransform((RenderSize.Width - Metrics.IconSize) / 2, (RenderSize.Height - Metrics.IconSize) / 2));
                dc.DrawGeometry(null, new Pen((Brush?)GetValue(TickProperty), 1.5) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round },
                    Theme.Icon("check"));
                dc.Pop();
            }
            if (_highlighted && CanChoose) dc.DrawRoundedRectangle(null, new Pen((Brush?)GetValue(FocusProperty), 2), box, 11, 11);
        }

        private static DependencyProperty Paint(string name) => DependencyProperty.Register(name, typeof(Brush), typeof(Chip),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    }
}
