using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>Settings → Performance (DESIGN.md 6.8): the card, the buffer slider, the test and the chart.</summary>
internal sealed class PerformanceSection : SectionView
{
    public const string Warning = "More than is safe for this card. Windows and other apps may run short of graphics memory, and stepping can stutter.";
    public const string ScrubbingOff = "Frame scrubbing is switched off, so Scrubby only keeps the small buffer that playback needs.";
    public const string TestNote = "Steps and scrubs through the open video at several buffer sizes and suggests one. Nothing is saved or sent anywhere.";
    public const string ChartNote = "Estimates, not measurements. Run the test for a figure from this PC.";
    private const double ChartFullGb = 32;

    internal enum TestState { Ready, Running, Result }

    private readonly SettingsContext _context;
    private readonly IPerformanceSource _source;
    private readonly Row _card = new() { Title = "Graphics card", Value = "" }, _memory = new() { Title = "Graphics memory", Value = "" };
    private readonly Row _size = new() { Title = "Buffer size" };
    private readonly ScaleLine _scale;
    private readonly TextBlock _holds = SettingsParts.Text("", "body"), _video = SettingsParts.Text("", "body", "text-muted");
    private readonly Grid _warning = new() { Margin = new Thickness(Metrics.Space4, 10, Metrics.Space4, 10) };
    private readonly Row _switchOn = new() { Title = "Switch it on in Control bar setup…", Tone = RowTone.Accent, IsClickable = true };
    private readonly DispatcherTimer _settle = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly Block _test, _chart;
    private readonly Row _ready = new() { Title = "Test with the open video" };
    private readonly Row _runningRow = new() { Title = "", Value = "" };
    private readonly StackPanel _running;
    private readonly Row _suggested = new() { Title = "Suggested size" }, _late = new() { Title = "Late steps" },
        _refill = new() { Title = "Refill speed" }, _free = new() { Title = "Graphics memory left free" };
    private readonly Grid _resultButtons = new();
    private CancellationTokenSource? _cancel;
    private PerformanceTestResult? _result;
    private IReadOnlyList<PerformanceChartRow>? _chartShown;
    private string? _chartCard;
    private double _chartScale;
    private bool _byKey;

    public PerformanceSection(SettingsContext context) : base(SettingsSection.Performance)
    {
        _context = context;
        _source = context.Performance;

        _card.ValueElement.MaxWidth = 280;
        Add(new Block { Title = "Graphics card", Rows = { _card, _memory }, Note = "This card decodes the video and holds the frame buffer." });

        // Frame buffer.
        SettingsParts.Readout(_size, "32.25 GB");
        AutomationProperties.SetName(Slider, "Buffer size");
        Slider.Margin = new Thickness(Metrics.Space4, Metrics.Space2, Metrics.Space4, 0);
        Slider.VerticalAlignment = VerticalAlignment.Top;
        Slider.ValueChanging += (_, _) => ShowSize();
        Slider.ValueChosen += (_, _) =>
        {
            // A key takes effect 300 ms after the last one; the pointer when it lets go.
            if (!_byKey) { Commit(); return; }
            _settle.Stop();
            _settle.Start();
        };
        Slider.PreviewKeyDown += OnSliderKey;
        Slider.PreviewKeyUp += (_, _) => _byKey = false;
        Slider.PreviewMouseDown += (_, _) => _byKey = false;
        Slider.SizeChanged += (_, _) => _scale!.InvalidateArrange();
        _settle.Tick += (_, _) => Commit();
        _scale = new ScaleLine(Slider) { Margin = new Thickness(Metrics.Space4, 36, Metrics.Space4, Metrics.Space3), VerticalAlignment = VerticalAlignment.Top };
        _scale.SetResourceReference(HeightProperty, "line-16");
        var top = new StackPanel { Children = { _size, new Grid { Children = { Slider, _scale } } } };

        _holds.TextWrapping = _video.TextWrapping = TextWrapping.Wrap;
        _video.Margin = new Thickness(0, Metrics.Space2, 0, 0);
        var prose = new StackPanel { Margin = new Thickness(Metrics.Space4, Metrics.Space3, Metrics.Space4, Metrics.Space3), Children = { _holds, _video } };

        var sign = new Icon { Kind = "warning", Size = Metrics.IconSize, VerticalAlignment = VerticalAlignment.Top };
        sign.SetResourceReference(Icon.ForegroundProperty, "danger");
        var warning = SettingsParts.Text(Warning, "note", "danger");
        warning.TextWrapping = TextWrapping.Wrap;
        warning.Margin = new Thickness(Metrics.IconSize + Metrics.Space3, 0, 0, 0);
        warning.VerticalAlignment = VerticalAlignment.Center;
        _warning.Children.Add(sign);
        _warning.Children.Add(warning);
        AutomationProperties.SetLiveSetting(warning, AutomationLiveSetting.Polite);
        _switchOn.Click += (_, _) => context.OpenBarSetup();
        Add(new Block
        {
            Title = "Frame buffer", Rows = { top, prose, _warning, _switchOn },
            Note = "A bigger buffer keeps more frames ready on both sides of the current one.",
        });

        // Test.
        RunButton.Click += (_, _) => RunTest();
        RunAgainButton.Click += (_, _) => RunTest();
        CancelButton.Click += (_, _) => StopTest();
        CancelButton.SetResourceReference(StyleProperty, "button-small");
        UseButton.SetResourceReference(StyleProperty, "button-primary");
        UseButton.Click += (_, _) =>
        {
            if (_result is null) return;
            _settle.Stop();
            Store(_result.SuggestedGb);
            RunAgainButton.Focus();
        };
        SettingsParts.Readout(_runningRow, "100 %");
        _runningRow.Trailing = CancelButton;
        _running = new StackPanel { Children = { _runningRow, Progress } };
        foreach (var row in new[] { _suggested, _late, _refill, _free }) SettingsParts.Readout(row, "");
        _resultButtons.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, Metrics.Space3, Metrics.Space4, Metrics.Space3), Children = { RunAgainButton, UseButton },
        });
        _test = Add(new Block { Title = "Test", Rows = { _ready, _running, _suggested, _late, _refill, _free, _resultButtons }, Note = TestNote });

        _chart = Add(new Block { Title = "Estimates for common NVIDIA cards", Note = ChartNote });
        Refresh();
    }

    public Slider Slider { get; } = new();
    public KitButton RunButton { get; } = new() { Content = "Run test" };
    public KitButton CancelButton { get; } = new() { Content = "Cancel" };
    public KitButton RunAgainButton { get; } = new() { Content = "Run again" };
    public KitButton UseButton { get; } = new() { Content = "Use this setting", Margin = new Thickness(Metrics.Space3, 0, 0, 0) };
    public ProgressLine Progress { get; } = new() { Margin = new Thickness(Metrics.Space4, 0, Metrics.Space4, Metrics.Space3) };
    public Row SwitchOnLink => _switchOn;

    internal TestState State { get; private set; }
    internal string CardText => _card.Value ?? "";
    internal string MemoryText => _memory.Value ?? "";
    internal string SizeText => _size.Value ?? "";
    internal string HoldsText => _holds.Text;
    internal string? VideoText => _video.Visibility == Visibility.Visible ? _video.Text : null;
    internal bool ShowsWarning => _warning.Visibility == Visibility.Visible;
    internal ScaleLine Scale => _scale;
    internal string ReadyStatus => _ready.Value ?? "";
    internal string RunningLabel => _runningRow.Title;
    internal string RunningPercent => _runningRow.Value ?? "";
    internal string? TestError => _test.Error;
    internal IReadOnlyList<string> ResultTexts => [.. new[] { _suggested, _late, _refill, _free }.Select(r => $"{r.Title}: {r.Value}")];
    internal IReadOnlyList<ChartLine> ChartLines => [.. _chart.Rows.OfType<ChartLine>()];
    internal string SizeColour { get; private set; } = "text";

    /// <summary>The buffer size in use: the stored one, or the engine's default while none was chosen.</summary>
    public static double CurrentGb(AppSettings settings, IPerformanceSource source)
    {
        var range = source.Range;
        return Math.Clamp(settings.BufferGb ?? range.Default, range.Min, Math.Max(range.Max, range.Min));
    }

    public override void Refresh()
    {
        var s = _context.Settings.Current;
        bool scrubbing = s.Bar.FrameScrubbing;
        _card.Value = _source.CardName ?? "Unknown";
        Tip.SetText(_card, _source.CardName);
        _memory.Value = _source.CardMemoryGb is { } memory ? SettingsText.Gb(memory) : "No dedicated memory";

        var range = _source.Range;
        (Slider.Minimum, Slider.Maximum, Slider.Step) = (range.Min, range.Max, range.Step);
        Slider.SafeMaximum = range.SafeLimit < range.Max ? range.SafeLimit : null;
        if (!Slider.IsDragging && !_settle.IsEnabled) Slider.Value = CurrentGb(s, _source);
        Slider.IsEnabled = scrubbing && State != TestState.Running;
        _scale.Show(SettingsText.Gb(range.Min), SettingsText.Gb(range.Max), Slider.SafeMaximum is { } safe ? "Safe up to " + SettingsText.Gb(safe) : null);
        _switchOn.Visibility = scrubbing ? Visibility.Collapsed : Visibility.Visible;
        if (!scrubbing || !_source.HasVideo) StopTest();
        ShowSize();
        ShowTest();
        ShowChart();
    }

    public override RevealTarget? Target(SettingLine line) => line.Id switch
    {
        SettingId.GraphicsCard => new(_card, Focus: false, Inside: true),
        SettingId.BufferSize => new(Slider),
        SettingId.BufferTest when RunButton.IsVisible => new(RunButton),
        SettingId.BufferTest when RunAgainButton.IsVisible => new(RunAgainButton),
        SettingId.BufferTest => new(_test.RowsPanel, Focus: false, Inside: true, Radius: Metrics.RadiusLg.TopLeft),
        SettingId.BufferChart => new(_chart.RowsPanel, Focus: false, Inside: true, Radius: Metrics.RadiusLg.TopLeft),
        _ => null,
    };

    /// <summary>Leaving stops a running test and forgets a result.</summary>
    public override void OnLeft()
    {
        Commit();
        StopTest();
        _result = null;
        State = TestState.Ready;
        _test.Error = null;
        ShowTest();
    }

    public override void OnClosed()
    {
        Commit();
        StopTest();
    }

    /// <summary>Stores the size the slider stands on and tells the engine, if it is another one than the size in use.</summary>
    internal void Commit()
    {
        _settle.Stop();
        Store(Slider.Value);
    }

    private void Store(double gb)
    {
        if (CurrentGb(_context.Settings.Current, _source) == gb) return;
        _context.Settings.Update(s => s with { BufferGb = gb }); // refreshes
        _source.Apply(gb);
    }

    private void OnSliderKey(object sender, KeyEventArgs e)
    {
        _byKey = true;
        // A page is 1 GB here, not the slider's tenth of its range.
        if (e.Key is not (Key.PageUp or Key.PageDown) || Keyboard.Modifiers != ModifierKeys.None) return;
        e.Handled = true;
        Slider.Value += e.Key == Key.PageUp ? 1 : -1;
        ShowSize();
        _settle.Stop();
        _settle.Start();
    }

    /// <summary>Rows 1, 3 and 4 of the Frame buffer block: they follow the thumb live.</summary>
    private void ShowSize()
    {
        bool scrubbing = _context.Settings.Current.Bar.FrameScrubbing;
        double gb = Slider.Value;
        _size.Value = SettingsText.Gb(gb);
        SizeColour = !scrubbing ? "text-disabled" : Slider.IsPastSafe ? "danger" : "text";
        _size.ValueElement.SetResourceReference(TextBlock.ForegroundProperty, SizeColour);
        _warning.Visibility = scrubbing && Slider.IsPastSafe ? Visibility.Visible : Visibility.Collapsed;
        if (!scrubbing)
        {
            _holds.Text = ScrubbingOff;
            _holds.SetResourceReference(TextBlock.ForegroundProperty, "text-muted");
            _video.Visibility = Visibility.Collapsed;
            return;
        }
        var holds = _source.Holds(gb);
        _holds.Text = $"Holds about {SettingsText.Count(holds.Frames4K)} frames of 4K ({SettingsText.Seconds(holds.Seconds4K)} at 60\u00A0fps) or {SettingsText.Count(holds.Frames1080p)} frames of 1080p.";
        _holds.SetResourceReference(TextBlock.ForegroundProperty, "text");
        bool video = _source.HasVideo && holds.VideoFrames != null;
        _video.Visibility = video ? Visibility.Visible : Visibility.Collapsed;
        if (video) _video.Text = $"This video: about {SettingsText.Count(holds.VideoFrames!.Value)} frames ({SettingsText.Seconds(holds.VideoSeconds ?? 0)}).";
    }

    private async void RunTest()
    {
        if (State == TestState.Running) return;
        Commit();
        var cancel = _cancel = new CancellationTokenSource();
        (State, _result, _test.Error) = (TestState.Running, null, null);
        ShowProgress(0, "Starting the test");
        Refresh();
        CancelButton.Focus();

        PerformanceTestResult? result = null;
        string? failure = null;
        try
        {
            result = await _source.RunTest(new UiProgress(Dispatcher, (share, label) => { if (_cancel == cancel) ShowProgress(share, label); }), cancel.Token);
        }
        catch (OperationCanceledException) { }
        catch (Exception error) { failure = error.Message; }
        if (_cancel != cancel) return; // stopped meanwhile, or another run started
        _cancel = null;
        cancel.Dispose();

        failure ??= result?.Failure;
        (State, _result) = (result is null || failure != null ? TestState.Ready : TestState.Result, failure is null ? result : null);
        _test.Error = failure is null ? null : "The test could not finish. " + failure;
        Refresh();
        if (State == TestState.Result) (UseButton.IsVisible ? UseButton : RunAgainButton).Focus();
        else if (RunButton.IsVisible) RunButton.Focus();
    }

    /// <summary>Cancel, leaving, closing: back to "Ready" without a message.</summary>
    private void StopTest()
    {
        if (_cancel is not { } cancel) return;
        _cancel = null;
        cancel.Cancel();
        cancel.Dispose();
        bool hadFocus = CancelButton.IsKeyboardFocused;
        State = TestState.Ready;
        Refresh();
        if (hadFocus && RunButton.IsVisible) RunButton.Focus();
    }

    private void ShowProgress(double share, string label)
    {
        _runningRow.Title = label;
        _runningRow.Value = SettingsText.Percent(share);
        Progress.Value = Math.Clamp(share, 0, 1);
    }

    private void ShowTest()
    {
        var s = _context.Settings.Current;
        bool scrubbing = s.Bar.FrameScrubbing, canRun = scrubbing && _source.HasVideo;
        _ready.Visibility = State == TestState.Ready ? Visibility.Visible : Visibility.Collapsed;
        _ready.Trailing = canRun ? RunButton : null;
        _ready.Value = canRun ? null : !scrubbing ? "Needs frame scrubbing" : "Open a video first";
        _running.Visibility = State == TestState.Running ? Visibility.Visible : Visibility.Collapsed;
        var shown = State == TestState.Result ? Visibility.Visible : Visibility.Collapsed;
        _suggested.Visibility = _late.Visibility = _refill.Visibility = _free.Visibility = _resultButtons.Visibility = shown;
        if (_result is not { } result) return;

        bool inUse = CurrentGb(s, _source) == result.SuggestedGb;
        _suggested.Value = SettingsText.Gb(result.SuggestedGb) + (inUse ? " · in use" : "");
        _late.Value = $"{SettingsText.Count(result.LateSteps)} of {SettingsText.Count(result.TotalSteps)}";
        _refill.Value = $"{SettingsText.Count((long)Math.Round(result.RefillFramesPerSecond))} frames a second";
        _free.Value = SettingsText.Gb(Math.Round(result.FreeGb, 1));
        UseButton.Visibility = inUse ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowChart()
    {
        var rows = _source.Chart;
        if (_chartShown != null && _chartShown.SequenceEqual(rows) && _chartCard == _source.CardName && _chartScale == Theme.TextScale) return;
        (_chartShown, _chartCard, _chartScale) = ([.. rows], _source.CardName, Theme.TextScale);
        _chart.Rows.Clear();
        // The last column is 44 wide, or as wide as its longest value.
        double last = Math.Max(44, rows.Count == 0 ? 0 : rows.Max(r => Math.Ceiling(SettingsParts.Width(SettingsText.Gb(r.SuggestedGb), "code"))));
        foreach (var row in rows) _chart.Rows.Add(new ChartLine(row, _source.CardName, last));
        _chart.Rows.Add(Legend());
        _chart.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private static StackPanel Legend()
    {
        var legend = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(Metrics.Space4, 0, Metrics.Space4, 0) };
        legend.SetResourceReference(HeightProperty, "row-h-dense");
        foreach (var (token, label) in new[] { ("text-muted", "Suggested buffer"), ("track", "Safe"), ("danger-tint", "Not safe") })
        {
            var square = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(legend.Children.Count == 0 ? 0 : Metrics.Space4, 0, 6, 0) };
            square.SetResourceReference(Border.BackgroundProperty, token);
            var text = SettingsParts.Text(label, "caption", "text-muted");
            text.VerticalAlignment = VerticalAlignment.Center;
            legend.Children.Add(square);
            legend.Children.Add(text);
        }
        return legend;
    }

    /// <summary>Progress from any thread, shown on the interface thread; on that thread at once.</summary>
    private sealed class UiProgress(Dispatcher dispatcher, Action<double, string> show) : IProgress<(double Share, string Label)>
    {
        public void Report((double Share, string Label) value)
        {
            if (dispatcher.CheckAccess()) show(value.Share, value.Label);
            else dispatcher.BeginInvoke(() => show(value.Share, value.Label));
        }
    }

    /// <summary>
    /// The line under the slider: the two ends, and "Safe up to 6 GB" centred under the slider's tick, kept 8 clear of
    /// the end labels.
    /// </summary>
    internal sealed class ScaleLine : Panel
    {
        private readonly Slider _slider;
        private readonly TextBlock _low = SettingsParts.Text("", "caption", "text-muted"), _high = SettingsParts.Text("", "caption", "text-muted"),
            _safe = SettingsParts.Text("", "caption", "text-muted");

        public ScaleLine(Slider slider)
        {
            _slider = slider;
            IsHitTestVisible = false;
            Children.Add(_low);
            Children.Add(_high);
            Children.Add(_safe);
        }

        public string Low => _low.Text;
        public string High => _high.Text;
        public string? Safe => _safe.Visibility == Visibility.Visible ? _safe.Text : null;
        /// <summary>The middle of the safe label, in the line's own coordinates.</summary>
        public double SafeMiddle { get; private set; }

        public void Show(string low, string high, string? safe)
        {
            (_low.Text, _high.Text, _safe.Text) = (low, high, safe ?? "");
            _safe.Visibility = safe is null ? Visibility.Collapsed : Visibility.Visible;
            InvalidateMeasure();
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            foreach (UIElement child in InternalChildren) child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return new Size(0, _low.DesiredSize.Height);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            _low.Arrange(new Rect(new Point(0, 0), _low.DesiredSize));
            _high.Arrange(new Rect(new Point(finalSize.Width - _high.DesiredSize.Width, 0), _high.DesiredSize));
            double width = _safe.DesiredSize.Width;
            double left = _low.DesiredSize.Width + Metrics.Space2, right = finalSize.Width - _high.DesiredSize.Width - Metrics.Space2 - width;
            double x = Math.Round(Math.Clamp((_slider.MarkX ?? finalSize.Width / 2) - width / 2, left, Math.Max(right, left)));
            SafeMiddle = x + width / 2;
            _safe.Arrange(new Rect(new Point(x, 0), _safe.DesiredSize));
            return finalSize;
        }
    }

    /// <summary>One row of the chart: memory, example cards, the bar, the suggested size.</summary>
    internal sealed class ChartLine : Grid
    {
        public ChartLine(PerformanceChartRow row, string? cardName, double lastWidth)
        {
            Data = row;
            SetResourceReference(HeightProperty, "chart-row-h");
            if (row.IsThisPc) SetResourceReference(BackgroundProperty, "block-hover");
            string strong = row.IsThisPc ? "text" : "text-muted";
            var memory = SettingsParts.Text(SettingsText.Gb(row.MemoryGb), row.IsThisPc ? "body-strong" : "body");
            var cards = SettingsParts.Text(row.IsThisPc ? "This PC · " + (cardName ?? "this card") : row.Cards, "note", strong);
            cards.TextTrimming = TextTrimming.CharacterEllipsis;
            cards.Margin = new Thickness(0, 0, Metrics.Space3, 0);
            var bar = new ChartBar(row, strong);
            var suggested = SettingsParts.Text(SettingsText.Gb(row.SuggestedGb), "code", strong);
            suggested.HorizontalAlignment = HorizontalAlignment.Right;
            (Memory, Cards, Suggested, Bar) = (memory.Text, cards.Text, suggested.Text, bar);

            var parts = new FrameworkElement[] { memory, cards, bar, suggested };
            double[] widths = [Metrics.Space4 + 52 * Math.Max(Theme.TextScale, 1), 0, 140, Metrics.Space2 + lastWidth + Metrics.Space4];
            for (int i = 0; i < parts.Length; i++)
            {
                ColumnDefinitions.Add(new ColumnDefinition { Width = widths[i] == 0 ? new GridLength(1, GridUnitType.Star) : new GridLength(widths[i]) });
                parts[i].VerticalAlignment = VerticalAlignment.Center;
                SetColumn(parts[i], i);
                Children.Add(parts[i]);
            }
            memory.Margin = new Thickness(Metrics.Space4, 0, 0, 0);
            suggested.Margin = new Thickness(0, 0, Metrics.Space4, 0);
            AutomationProperties.SetName(this, $"{memory.Text}, {cards.Text}: suggested {suggested.Text}, safe up to {SettingsText.Gb(row.SafeGb)}");
        }

        public PerformanceChartRow Data { get; }
        public string Memory { get; }
        public string Cards { get; }
        public string Suggested { get; }
        public ChartBar Bar { get; }
    }

    /// <summary>The bar of a chart row: 140 wide = 32 GB, 6 high. Suggested buffer, then safe, then not safe.</summary>
    internal sealed class ChartBar : FrameworkElement
    {
        private static readonly DependencyProperty SuggestedProperty = Paint("Suggested"), SafeProperty = Paint("Safe"), UnsafeProperty = Paint("Unsafe");
        private readonly PerformanceChartRow _row;

        public ChartBar(PerformanceChartRow row, string suggestedToken)
        {
            _row = row;
            (Width, Height) = (140, 6);
            SetResourceReference(SuggestedProperty, suggestedToken);
            SetResourceReference(SafeProperty, "track");
            SetResourceReference(UnsafeProperty, "danger-tint");
        }

        /// <summary>Where the three parts end, in px from the left.</summary>
        public (double Suggested, double Safe, double Memory) Ends =>
            (X(Math.Min(_row.SuggestedGb, _row.MemoryGb)), X(Math.Clamp(_row.SafeGb, _row.SuggestedGb, _row.MemoryGb)), X(_row.MemoryGb));

        protected override void OnRender(DrawingContext dc)
        {
            var (suggested, safe, memory) = Ends;
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, memory, Height), 3, 3));
            dc.DrawRectangle((Brush?)GetValue(UnsafeProperty), null, new Rect(0, 0, memory, Height));
            dc.DrawRectangle((Brush?)GetValue(SafeProperty), null, new Rect(0, 0, safe, Height));
            dc.DrawRectangle((Brush?)GetValue(SuggestedProperty), null, new Rect(0, 0, suggested, Height));
            dc.Pop();
        }

        private double X(double gb) => Math.Round(Math.Clamp(gb / ChartFullGb, 0, 1) * Width);

        private static DependencyProperty Paint(string name) => DependencyProperty.Register(name, typeof(Brush), typeof(ChartBar),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    }
}
