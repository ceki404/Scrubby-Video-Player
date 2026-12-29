using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>
/// The settings window (DESIGN.md 6). Set Owner and call Show; make a new one each time. Every change is stored at
/// once through the settings store; only Keyboard shortcuts works on a draft.
/// </summary>
public sealed class SettingsWindow : Window
{
    public const string WindowTitle = "Scrubby settings";

    private readonly SettingsContext _context;
    private readonly SettingsStore _settings;
    private readonly Grid _root = new();
    private readonly TextBlock _heading = SettingsParts.Text("Settings", "title-lg");
    private readonly StackPanel _barHeading = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly SectionList _list;
    private readonly Grid _column = new();
    private readonly ThinScrollViewer _scroll = new();
    private readonly TextBlock _title = SettingsParts.Text("", "title");
    private readonly Border _body = new();
    private readonly Border _footer = new();
    private readonly StackPanel _results = new();
    private readonly Dictionary<SettingsSection, SectionView> _views = [];
    private readonly List<(Row Row, SettingLine Line)> _resultRows = [];
    private SettingsSection _section;
    private bool _barOpen, _placed, _closeNow, _refreshQueued;
    private Question? _question;
    private RevealRing? _ring;
    private (AppTheme, Accent) _look;

    /// <param name="chooseFolder">Folder dialog: gets the current folder, returns the chosen one or null. Default: Windows'.</param>
    /// <param name="showFolder">Opens a folder in File Explorer. Default: Windows'.</param>
    /// <param name="performance">What the Performance section shows and does; null = a PC about which nothing is known.</param>
    public SettingsWindow(SettingsStore settings, KeyBindings bindings, Func<string?, string?>? chooseFolder = null, Action<string>? showFolder = null,
        IPerformanceSource? performance = null)
    {
        _settings = settings;
        _context = new SettingsContext(settings, bindings, chooseFolder ?? WindowsShell.ChooseFolder, showFolder ?? WindowsShell.ShowFolder,
            performance ?? new NoPerformance()) { OpenBarSetup = OpenBarSetup };
        _section = settings.Current.LastSettingsSection;
        _look = (settings.Current.Theme, settings.Current.Accent);

        Title = WindowTitle;
        (Width, Height) = (Metrics.SettingsWidth, Metrics.SettingsHeight);
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SetResourceReference(BackgroundProperty, "bg");
        SetResourceReference(StyleProperty, "surface");

        // Header.
        _heading.Margin = new Thickness(Metrics.Space4, 0, 0, 0);
        _heading.VerticalAlignment = VerticalAlignment.Center;
        BackButton = new IconButton { Icon = "chevron-left", Label = "Back to Appearance" };
        BackButton.Click += (_, _) => CloseBarSetup();
        var barTitle = SettingsParts.Text(SettingsIndex.BarSetupTitle, "title");
        barTitle.Margin = new Thickness(Metrics.Space2, 0, 0, 0);
        barTitle.VerticalAlignment = VerticalAlignment.Center;
        _barHeading.Children.Add(BackButton);
        _barHeading.Children.Add(barTitle);
        Search = new SearchField { Width = Metrics.BlockMaxWidth, VerticalAlignment = VerticalAlignment.Center };
        Search.TextChanged += (_, _) => ShowView();
        Search.Box.PreviewKeyDown += OnSearchKey;

        // Body.
        _list = new SectionList(section => Open(section));
        _title.Margin = new Thickness(Metrics.Space4, 0, 0, Metrics.Space4);
        _scroll.Content = new StackPanel { Width = Metrics.BlockMaxWidth, HorizontalAlignment = HorizontalAlignment.Left, Children = { _title, _body } };
        _footer.SetResourceReference(Border.BackgroundProperty, "bg");
        _column.RowDefinitions.Add(new RowDefinition());
        _column.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(_footer, 1);
        _column.Children.Add(_scroll);
        _column.Children.Add(_footer);
        BarPage = new BarSetupPage(_context);
        BarPage.PreviewChanged += (_, _) => BarPreviewChanged?.Invoke(this, EventArgs.Empty);

        var shell = new Grid { Margin = new Thickness(Metrics.Space5) };
        foreach (double width in new[] { 240, Metrics.Space5, Metrics.BlockMaxWidth }) shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
        shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
        shell.RowDefinitions.Add(new RowDefinition { Height = new GridLength(Metrics.Space5) });
        shell.RowDefinitions.Add(new RowDefinition());
        // In the order of the Tab key: search field, section list, content, footer.
        Place(shell, Search, 0, 2);
        Place(shell, _heading, 0, 0);
        Place(shell, _barHeading, 0, 0);
        Place(shell, _list, 2, 0);
        Place(shell, _column, 2, 2);
        Place(shell, BarPage, 2, 0);
        Grid.SetColumnSpan(BarPage, 3);
        _list.VerticalAlignment = VerticalAlignment.Top;
        _root.Children.Add(shell);
        Content = _root;

        ShowView();
        Refresh();

        settings.Changed += OnChanged;
        bindings.Changed += OnChanged;
        _context.Performance.Changed += OnChanged;
        SourceInitialized += (_, _) =>
        {
            Theme.FitWindow(this);
            PlaceOnScreen();
        };
        LocationChanged += (_, _) =>
        {
            if (_placed && PlaceAt is null && WindowState == WindowState.Normal) _settings.Update(s => s with { SettingsWindow = new WindowPoint(Left, Top) });
        };
        Activated += (_, _) => { foreach (var view in _views.Values) view.OnWindowActivated(); };
        Deactivated += (_, _) => { foreach (var view in _views.Values) view.OnWindowDeactivated(); };
        Closed += (_, _) =>
        {
            settings.Changed -= OnChanged;
            bindings.Changed -= OnChanged;
            _context.Performance.Changed -= OnChanged;
            foreach (var view in _views.Values) view.OnClosed();
        };
        AddHandler(PreviewMouseDownEvent, new MouseButtonEventHandler((_, _) => HideRing()), true);
        AddHandler(PreviewKeyDownEvent, new KeyEventHandler((_, _) => HideRing()), true);
    }

    /// <summary>The Control bar setup page shows another preview: a line got or lost the pointer or the ring, or a switch changed.</summary>
    public event EventHandler? BarPreviewChanged;

    /// <summary>The section shown (under the search results, if there are any); remembered in the settings.</summary>
    public SettingsSection Section => _section;

    /// <summary>The Control bar setup page is open (it may be hidden behind search results).</summary>
    public bool IsBarSetupOpen => _barOpen;

    /// <summary>
    /// The slot of the preview card in Control bar setup: the real controls bar, laid out by its owner at a width of
    /// 880. The page scales it to 680, clips it and keeps pointer, keyboard and screen readers away from it.
    /// </summary>
    public UIElement? BarPreviewElement { get => BarPage.PreviewElement; set => BarPage.PreviewElement = value; }

    /// <summary>What the element in the slot has to show now.</summary>
    public BarPreview BarPreview => BarPage.Preview;

    /// <summary>HDR on the monitor of the main window, for the line "This monitor" in Playback. Set it whenever it changes.</summary>
    public MonitorHdr MonitorHdr
    {
        get => _context.MonitorHdr;
        set
        {
            _context.MonitorHdr = value;
            Refresh();
        }
    }

    /// <summary>Keyboard shortcuts has changes that were neither saved nor discarded: closing the window will ask.</summary>
    public bool HasUnsavedKeys => Keys?.Draft.HasUnsavedChanges == true;

    /// <summary>For checks and pictures: where the window stands, also off the screen. Nothing is remembered then.</summary>
    internal Point? PlaceAt { get; init; }
    internal SearchField Search { get; }
    internal IconButton BackButton { get; }
    internal BarSetupPage BarPage { get; }
    internal IReadOnlyList<SectionRow> SectionRows => _list.SectionRows;
    internal IReadOnlyList<(Row Row, SettingLine Line)> ResultRows => _resultRows;
    internal ThinScrollViewer ScrollArea => _scroll;
    internal Question? OpenQuestion => _question;
    internal string ShownTitle => _barOpen && !IsSearching ? SettingsIndex.BarSetupTitle : _title.Text;
    internal string? NothingFound => _results.Children.Count == 1 && _results.Children[0] is TextBlock text ? text.Text : null;
    internal bool IsSearching => Search.Text.Trim().Length > 0;
    /// <summary>The element the last opened search result led to; null once the ring is gone.</summary>
    internal FrameworkElement? Revealed { get; private set; }
    internal bool ShowsOwnRing => _ring != null;
    private KeysSection? Keys => _views.GetValueOrDefault(SettingsSection.KeyboardShortcuts) as KeysSection;

    /// <summary>Shows a section, as a click in the list does: with unsaved key changes it asks first.</summary>
    public void Open(SettingsSection section) => Leave(() => Go(section, false));

    /// <summary>Shows the Control bar setup page of Appearance.</summary>
    public void OpenBarSetup() => Leave(() => Go(SettingsSection.Appearance, true));

    /// <summary>Closes without the question about unsaved key changes; they are dropped.</summary>
    public void CloseNow()
    {
        _closeNow = true;
        Close();
    }

    /// <summary>The view of a section, made when first asked for.</summary>
    internal SectionView View(SettingsSection section)
    {
        if (_views.TryGetValue(section, out var view)) return view;
        view = section switch
        {
            SettingsSection.Playback => new PlaybackSection(_context),
            SettingsSection.Appearance => new AppearanceSection(_context),
            SettingsSection.Performance => new PerformanceSection(_context),
            SettingsSection.Saving => new SavingSection(_context),
            SettingsSection.KeyboardShortcuts => new KeysSection(_context),
            _ => new AboutSection(),
        };
        _views[section] = view;
        if (IsActive) view.OnWindowActivated();
        return view;
    }

    /// <summary>What a click on a search result does.</summary>
    internal void OpenResult(SettingLine line) => Leave(() =>
    {
        Go(line.Section, line.BarPart != null);
        Reveal(line);
    });

    internal void CloseBarSetup()
    {
        if (!_barOpen) return;
        _barOpen = false;
        ShowView();
        (View(SettingsSection.Appearance).Target(SettingsIndex.Line(SettingId.BarSetup))?.Element ?? _list.Chosen)?.Focus();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.IsRepeat) return;
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            e.Handled = true;
            Search.Box.Focus();
            Search.Box.SelectAll();
        }
        else if (e.Key == Key.Escape && Keyboard.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            if (Search.Text.Length > 0) Search.Clear();
            else if (_barOpen) CloseBarSetup();
            else Close();
        }
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || _closeNow || !HasUnsavedKeys) return;
        e.Cancel = true;
        Activate();
        Leave(CloseNow);
    }

    /// <summary>Runs what was asked for; with unsaved key changes only after the question of 6.10 was answered with Save or Discard.</summary>
    private void Leave(Action then)
    {
        if (_question != null) return;
        if (Keys is not { Draft.HasUnsavedChanges: true } keys)
        {
            then();
            return;
        }
        keys.StopListening();
        bool clash = !keys.Draft.CanSave;
        int changed = keys.UnsavedCount;
        _question = Question.Ask(_root,
            clash ? "Some keys clash" : "Save your key changes?",
            clash ? "Key changes cannot be saved while two actions use the same key."
                : changed == 1 ? "You changed 1 key and have not saved it." : $"You changed {changed} keys and have not saved them.",
            clash ? "Keep editing" : "Save", "Discard", answer =>
            {
                _question = null;
                if (answer == QuestionAnswer.Stay || (answer == QuestionAnswer.Primary && clash)) return;
                if (answer == QuestionAnswer.Primary) keys.Save(); else keys.Discard();
                then();
            });
    }

    private void Go(SettingsSection section, bool barPage)
    {
        HideRing();
        if (section != _section && _views.TryGetValue(_section, out var old)) old.OnLeft();
        bool moved = section != _section || barPage != _barOpen || IsSearching;
        (_section, _barOpen) = (section, barPage);
        if (_settings.Current.LastSettingsSection != section) _settings.Update(s => s with { LastSettingsSection = section });
        if (Search.Text.Length > 0) Search.Clear(); // shows the view
        else ShowView();
        if (moved) _scroll.ScrollToVerticalOffset(0);
        if (barPage && !BarPage.IsKeyboardFocusWithin)
        {
            UpdateLayout(); // shown for the first time, its switches exist only once it is laid out
            BarPage.FocusFirst();
        }
    }

    private void ShowView()
    {
        bool searching = IsSearching, bar = _barOpen && !searching;
        _heading.Visibility = _list.Visibility = _column.Visibility = bar ? Visibility.Collapsed : Visibility.Visible;
        _barHeading.Visibility = BarPage.Visibility = bar ? Visibility.Visible : Visibility.Collapsed;
        BarPage.IsShown = bar;
        if (bar) return;

        var view = searching ? null : View(_section);
        _title.Text = searching ? "Results" : SettingsIndex.Title(_section);
        _body.Child = searching ? _results : view;
        _footer.Child = view?.Footer;
        // Without a footer the column scrolls down to the window's edge; the thumb sits 8 right of the column.
        _scroll.Margin = new Thickness(0, 0, -Metrics.Space4, view?.Footer is null ? -Metrics.Space5 : 0);
        ((FrameworkElement)_scroll.Content).Margin = new Thickness(0, 0, 0, Metrics.Space5);
        view?.Refresh();
        ShowResults();
    }

    private void ShowResults()
    {
        var found = IsSearching ? SettingsIndex.Search(Search.Text, KeyOf) : [];
        _list.Show(IsSearching ? null : _section, found.ToDictionary(m => m.Section, m => m.Lines.Count));
        if (!IsSearching) return;

        bool hadFocus = _results.IsKeyboardFocusWithin;
        _results.Children.Clear();
        _resultRows.Clear();
        foreach (var matches in found)
        {
            var block = new Block { Title = SettingsIndex.Title(matches.Section), Margin = new Thickness(0, _results.Children.Count == 0 ? 0 : Metrics.Space5, 0, 0) };
            foreach (var line in matches.Lines)
            {
                var row = new Row { Title = line.Title, Value = ValueOf(line), ShowsChevron = true, IsClickable = true };
                row.ValueElement.MaxWidth = 200;
                row.Click += (_, _) => OpenResult(line);
                row.PreviewKeyDown += OnResultKey;
                block.Rows.Add(row);
                _resultRows.Add((row, line));
            }
            _results.Children.Add(block);
        }
        if (found.Count == 0)
        {
            var none = SettingsParts.Text($"No setting matches “{Search.Text.Trim()}”.", "body", "text-muted");
            none.Margin = new Thickness(Metrics.Space4, 0, Metrics.Space4, 0);
            none.TextWrapping = TextWrapping.Wrap;
            _results.Children.Add(none);
        }
        if (hadFocus) Search.Box.Focus();
    }

    private KeyCombo? KeyOf(PlayerAction action) => Keys is { } keys ? keys.Draft[action] : _context.Bindings[action];

    /// <summary>The current value of a line as the results show it; null for a line without one.</summary>
    internal string? ValueOf(SettingLine line)
    {
        var s = _settings.Current;
        var performance = _context.Performance;
        return line.Id switch
        {
            SettingId.SkipBack => SettingsText.Seconds(s.SkipBackSeconds),
            SettingId.SkipForward => SettingsText.Seconds(s.SkipForwardSeconds),
            SettingId.SubtitlesByDefault => SettingsText.OnOff(s.SubtitlesByDefault),
            SettingId.SmartReset => SettingsText.OnOff(s.SmartReset),
            SettingId.ViewInHdr => SettingsText.OnOff(s.ViewInHdr),
            SettingId.Theme => SettingsText.Theme(s.Theme),
            SettingId.Accent => Theme.AccentLabel(SettingsText.AccentKey(s.Accent)),
            SettingId.BarSetup => SettingsText.BarCount(s.Bar),
            SettingId.TagCount => s.Tags.Count.ToString(),
            SettingId.GraphicsCard => performance.CardName,
            SettingId.BufferSize => SettingsText.Gb(PerformanceSection.CurrentGb(s, performance)),
            SettingId.SaveMode => SettingsText.SaveMode(s.SaveMode),
            SettingId.StandardDepth => SettingsText.Depth(s.StandardDepth),
            SettingId.PicturesFolder => s.PicturesFolder,
            SettingId.HdrFolder => s.HdrFolder,
            SettingId.ClipsFolder => s.ClipsFolder,
            SettingId.Shortcut => SettingsText.Key(KeyOf(line.Action!.Value)),
            SettingId.FastScrub => string.Join(", ", new[] { KeyOf(PlayerAction.PreviousFrame), KeyOf(PlayerAction.NextFrame) }.OfType<KeyCombo>().Select(k => k.WithCtrl.ToString())),
            SettingId.About => "Version " + AppInfo.Version,
            _ when line.BarPart is { } part => SettingsText.OnOff(s.Bar[part]),
            _ => null,
        };
    }

    /// <summary>Brings the line's control into view and puts the ring on it.</summary>
    private void Reveal(SettingLine line)
    {
        bool byKeyboard = InputManager.Current.MostRecentInputDevice is KeyboardDevice;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            HideRing();
            UpdateLayout(); // the section may be new: its target is known once it is laid out
            var target = line.BarPart is { } part ? BarPage.Target(part) : View(line.Section).Target(line);
            if (target is null) return;
            target.Element.BringIntoView(new Rect(0, -Metrics.Space5, target.Element.ActualWidth, target.Element.ActualHeight + 2 * Metrics.Space5));
            UpdateLayout();
            bool focused = target.Focus && target.Element.Focusable && target.Element.IsEnabled && target.Element.Focus();
            // After a key press WPF draws the ring on the focused control itself.
            if (target.Ring && !(focused && byKeyboard)) _ring = RevealRing.Show(target);
            Revealed = target.Element;
        });
    }

    private void HideRing()
    {
        _ring?.Remove();
        _ring = null;
        Revealed = null;
    }

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Down || _resultRows.Count == 0) return;
        e.Handled = true;
        _resultRows[0].Row.Focus();
    }

    private void OnResultKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Up || _resultRows.Count == 0 || sender != _resultRows[0].Row) return;
        e.Handled = true;
        Search.Box.Focus();
    }

    /// <summary>The settings, the keys or the engine's facts changed, on any thread.</summary>
    private void OnChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.CheckAccess())
        {
            Refresh();
            return;
        }
        if (_refreshQueued) return;
        _refreshQueued = true;
        Dispatcher.BeginInvoke(() =>
        {
            _refreshQueued = false;
            Refresh();
        });
    }

    private void Refresh()
    {
        // Theme and accent apply live, when they change here or anywhere else.
        var s = _settings.Current;
        if ((s.Theme, s.Accent) != _look)
        {
            _look = (s.Theme, s.Accent);
            Theme.Apply(s.Theme == AppTheme.Light ? ThemeKind.Light : ThemeKind.Dark, SettingsText.AccentKey(s.Accent));
        }
        BarPage.Refresh();
        if (IsSearching) ShowResults();
        else if (!_barOpen) View(_section).Refresh();
    }

    private static void Place(Grid grid, UIElement element, int row, int column)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }

    /// <summary>
    /// 752 x 720 inside the frame, lower on a low screen; where it was left, or centred on the main window the first time.
    /// </summary>
    private void PlaceOnScreen()
    {
        var owner = Owner is { WindowState: not WindowState.Minimized } ? Owner : null;
        nint handle = new WindowInteropHelper(this).Handle;
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;

        var saved = _settings.Current.SettingsWindow;
        Rect? area = saved is null ? null : WorkArea(MonitorFromPoint(new Point32((int)((saved.Left + 40) * scale), (int)((saved.Top + 10) * scale)), 0), scale);
        if (saved != null && area is null) saved = null; // that monitor is gone
        area ??= WorkArea(MonitorFromWindow(owner is null ? handle : new WindowInteropHelper(owner).Handle, 2), scale) ?? SystemParameters.WorkArea;

        // The sizes of DESIGN.md are those of the content; the title bar and frame come on top.
        double frameWidth = 0, frameHeight = 0;
        if (GetWindowRect(handle, out var outer) && GetClientRect(handle, out var inner))
            (frameWidth, frameHeight) = ((outer.Right - outer.Left - inner.Right) / scale, (outer.Bottom - outer.Top - inner.Bottom) / scale);
        var work = area.Value;
        double full = Metrics.SettingsHeight + frameHeight;
        Width = Metrics.SettingsWidth + frameWidth;
        Height = work.Height < full ? work.Height - 40 : full;
        var middle = owner is { WindowState: WindowState.Normal }
            ? new Rect(owner.Left, owner.Top, owner.ActualWidth, owner.ActualHeight)
            : work;
        double left = saved?.Left ?? middle.Left + (middle.Width - Width) / 2;
        double top = saved?.Top ?? middle.Top + (middle.Height - Height) / 2;
        Left = Math.Round(Math.Clamp(left, work.Left, Math.Max(work.Right - Width, work.Left)));
        Top = Math.Round(Math.Clamp(top, work.Top, Math.Max(work.Bottom - Height, work.Top)));
        if (PlaceAt is { } at) (Left, Top) = (at.X, at.Y);
        Dispatcher.BeginInvoke(() => _placed = true); // only the user's own moves are remembered
    }

    private static Rect? WorkArea(nint monitor, double scale)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == 0 || !GetMonitorInfoW(monitor, ref info)) return null;
        var (l, t, r, b) = (info.WorkLeft / scale, info.WorkTop / scale, info.WorkRight / scale, info.WorkBottom / scale);
        return new Rect(l, t, r - l, b - t);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Point32(int X, int Y);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect32
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size, Left, Top, Right, Bottom, WorkLeft, WorkTop, WorkRight, WorkBottom, Flags;
    }

    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(Point32 point, uint flags);
    [DllImport("user32.dll")] private static extern nint MonitorFromWindow(nint window, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint window, out Rect32 rect);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out Rect32 rect);
}

/// <summary>One row of the section list.</summary>
internal sealed class SectionRow : Row
{
    private StateFill? _fill;
    private bool _chosen;

    public SectionRow(SettingsSection section, string tile, string icon)
    {
        Section = section;
        SetResourceReference(StyleProperty, "row"); // a style is found by the exact class
        Title = SettingsIndex.Title(section);
        (Tile, Icon) = (tile, icon);
        ShowsChevron = IsClickable = true;
    }

    public SettingsSection Section { get; }

    /// <summary>The section shown: fill "block-hover", label in "body-strong".</summary>
    public bool IsChosen
    {
        get => _chosen;
        set
        {
            _chosen = value;
            TitleElement.SetResourceReference(StyleProperty, value ? "body-strong" : "body");
            System.Windows.Automation.AutomationProperties.SetItemStatus(this, value ? "Selected" : "");
            ShowFill();
        }
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _fill = GetTemplateChild("Fill") as StateFill;
        ShowFill();
    }

    private void ShowFill()
    {
        if (_fill is null) return;
        if (_chosen) _fill.SetResourceReference(StateFill.RestFillProperty, "block-hover"); else _fill.ClearValue(StateFill.RestFillProperty);
    }
}

/// <summary>The section list (DESIGN.md 6.3): one Tab stop; Up and Down move and open the section at once.</summary>
internal sealed class SectionList : Block
{
    private static readonly (SettingsSection Section, string Tile, string Icon)[] Sections =
    [
        (SettingsSection.Playback, "sand", "tile-playback"), (SettingsSection.Appearance, "lavender", "tile-appearance"),
        (SettingsSection.Performance, "rose", "tile-performance"), (SettingsSection.Saving, "sage", "tile-saving"),
        (SettingsSection.KeyboardShortcuts, "sky", "tile-keys"), (SettingsSection.About, "honey", "tile-about"),
    ];

    private readonly List<SectionRow> _rows = [];
    private readonly Action<SettingsSection> _open;

    public SectionList(Action<SettingsSection> open)
    {
        _open = open;
        KeyboardNavigation.SetDirectionalNavigation(this, KeyboardNavigationMode.None);
        foreach (var (section, tile, icon) in Sections)
        {
            var row = new SectionRow(section, tile, icon);
            row.Click += (_, _) => _open(section);
            row.PreviewKeyDown += OnRowKey;
            _rows.Add(row);
            Rows.Add(row);
        }
    }

    public IReadOnlyList<SectionRow> SectionRows => _rows;
    public SectionRow? Chosen => _rows.FirstOrDefault(r => r.IsChosen);

    /// <param name="chosen">The section shown; null while search results are shown.</param>
    /// <param name="matches">While searching: the number of matching lines per section.</param>
    public void Show(SettingsSection? chosen, IReadOnlyDictionary<SettingsSection, int> matches)
    {
        foreach (var row in _rows)
        {
            row.IsChosen = row.Section == chosen;
            row.Value = matches.TryGetValue(row.Section, out int count) ? count.ToString() : null;
            row.IsTabStop = chosen is null ? row == _rows[0] : row.IsChosen;
        }
    }

    private void OnRowKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Up or Key.Down) || Keyboard.Modifiers != ModifierKeys.None) return;
        e.Handled = true;
        int index = _rows.IndexOf((SectionRow)sender) + (e.Key == Key.Up ? -1 : 1);
        if (index < 0 || index >= _rows.Count) return;
        _open(_rows[index].Section);
        // Follows the chosen row; stays put while a question is open or search results show.
        (Chosen ?? _rows[index]).Focus();
    }
}
