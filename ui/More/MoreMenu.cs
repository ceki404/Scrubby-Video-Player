using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>
/// The panel of the "…" menu (DESIGN.md section 5, SPEC V7): Subtitles, Playlists and Tags of the open video. It
/// stays as it is while things in it are ticked. Playlists and tags are changed directly in their stores; subtitles
/// through ISubtitleSource.
///
/// The keyboard focus stays where it is (on the video) while the menu is open, so that every bound key keeps
/// working: the window hands the menu its keys through HandleKey, and the menu draws its own ring. Only the name
/// field of "New playlist…" takes the real focus, and then gets every key.
/// </summary>
public sealed class MoreMenu : Decorator
{
    public const double PanelWidth = 320;
    public const int DelayStepMs = 50, MostNameLength = 40;
    private const double SectionGap = Metrics.Space3, PanelPadding = Metrics.Space2;

    private readonly StackPanel _subtitleRows = new(), _playlistRows = new(), _tagRows = new();
    private readonly Decorator _newHost = new();
    private readonly ThinScrollViewer _scroller;
    private readonly Switch _switch = new() { Focusable = false };
    private readonly TextBlock _trackValue = new() { TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly Icon _trackChevron = new() { Kind = "chevron-down", Size = 16, Margin = new Thickness(Metrics.Space1, 0, -Metrics.Space1, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Stepper _stepper = new();
    private readonly MoreRow _showRow, _trackRow, _delayRow, _newRow;

    private string? _videoPath, _ringKey;
    private PlaylistStore? _playlists;
    private TagStore? _tagStore;
    private TagSet _tags = TagSet.Default;
    private ISubtitleSource? _subtitles;
    private bool _tracksOpen, _ringShown;
    private int _storesPending;
    private IInputElement? _focusBeforeName;

    public MoreMenu()
    {
        Focusable = false;
        AutomationProperties.SetName(this, "More");

        AutomationProperties.SetName(_switch, "Show subtitles");
        _switch.Toggled += (_, _) => _subtitles?.SetOn(_switch.IsOn);
        _showRow = new MoreRow("show", "Show subtitles", trailing: _switch) { Use = _switch.Flip };

        _trackValue.SetResourceReference(StyleProperty, "body");
        _trackChevron.SetResourceReference(Icon.ForegroundProperty, "text-muted");
        var value = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_trackChevron, Dock.Right);
        value.Children.Add(_trackChevron);
        value.Children.Add(_trackValue);
        _trackRow = new MoreRow("track", "Track", trailing: value, wholeRow: true, trailingTakesRoom: true);

        (_stepper.Minus.Label, _stepper.Plus.Label) = ("Earlier", "Later");
        (_stepper.Minus.Action, _stepper.Plus.Action) = (PlayerAction.SubtitlesEarlier, PlayerAction.SubtitlesLater);
        _stepper.Stepped += (_, direction) => _subtitles?.SetDelay(_subtitles.DelayMs + direction * DelayStepMs);
        _delayRow = new MoreRow("delay", "Delay", trailing: _stepper) { Use = () => { }, Step = _stepper.Step };

        _newRow = new MoreRow("new", "New playlist…", wholeRow: true) { LabelColor = "accent", Use = OpenNameField };
        _newHost.Child = _newRow;

        var all = new StackPanel
        {
            Children =
            {
                Title("Subtitles"), _subtitleRows,
                Title("Playlists", SectionGap), _playlistRows, _newHost,
                Title("Tags", SectionGap), _tagRows,
            },
        };
        _scroller = new ThinScrollViewer { Content = all };
        Child = new PopupFrame { Padding = new Thickness(0, PanelPadding, 0, PanelPadding), Content = _scroller };
        FitWidth();

        // A click elsewhere in the menu gives up the name field.
        PreviewMouseDown += (_, e) =>
        {
            if (NameField is { } field && e.OriginalSource is DependencyObject hit && !IsInside(hit, field)) CloseNameField();
        };
        ShowAll();
    }

    /// <summary>The user chose "Set up tags…": open Settings at Appearance, scrolled to Tags. The menu asks to be closed too.</summary>
    public event EventHandler? SetUpTagsRequested;
    /// <summary>Close the menu: Esc, "Set up tags…", or another video.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>The open video; null = none (the More button is disabled then, and so is everything in here).</summary>
    public string? VideoPath
    {
        get => _videoPath;
        set
        {
            if (string.Equals(_videoPath, value, StringComparison.OrdinalIgnoreCase)) return;
            _videoPath = value;
            Reset();
            CloseRequested?.Invoke(this, EventArgs.Empty); // another video opening closes the menu
        }
    }

    /// <summary>The open video's length, if known: stored with it when it is added to a playlist.</summary>
    public TimeSpan? VideoDuration { get; set; }

    public PlaylistStore? Playlists
    {
        get => _playlists;
        set
        {
            if (_playlists != null) _playlists.Changed -= OnStoreChanged;
            _playlists = value;
            if (value != null) value.Changed += OnStoreChanged;
            ShowPlaylists();
        }
    }

    public TagStore? TagStore
    {
        get => _tagStore;
        set
        {
            if (_tagStore != null) _tagStore.Changed -= OnStoreChanged;
            _tagStore = value;
            if (value != null) value.Changed += OnStoreChanged;
            ShowTags();
        }
    }

    /// <summary>The tags as they are set up (AppSettings.Tags). Set it again when they change.</summary>
    public TagSet Tags
    {
        get => _tags;
        set
        {
            _tags = value;
            ShowTags();
        }
    }

    /// <summary>The open video's subtitles; null = none.</summary>
    public ISubtitleSource? Subtitles
    {
        get => _subtitles;
        set
        {
            if (_subtitles != null) _subtitles.Changed -= OnSubtitlesChanged;
            _subtitles = value;
            if (value != null) value.Changed += OnSubtitlesChanged;
            _tracksOpen = false;
            ShowSubtitles();
        }
    }

    /// <summary>The most the panel may be high: the video area's height − 16. Beyond that the whole panel scrolls.</summary>
    public double MaxPanelHeight
    {
        get => _scroller.MaxHeight + 2 * PanelPadding;
        set => _scroller.MaxHeight = Math.Max(Metrics.MenuItem, value - 2 * PanelPadding);
    }

    /// <summary>The name field of "New playlist…" is open: it has the keyboard and gets every key.</summary>
    public bool IsNaming => NameField != null;
    /// <summary>The ring is showing on a row: Enter, and Left and Right on Delay, belong to the menu.</summary>
    public bool ShowsRing => _ringShown;

    /// <summary>"0 ms", "+150 ms", "−50 ms": the delay as the menu and the notice word it.</summary>
    public static string DelayText(int ms) => ms == 0 ? "0 ms" : $"{(ms > 0 ? "+" : "−")}{Math.Abs(ms)} ms";

    /// <summary>The menu as it opens: track list and name field closed, no ring, scrolled to the top.</summary>
    public void Reset()
    {
        FitWidth();
        CloseNameField(refocus: false);
        (_tracksOpen, _ringShown, _ringKey) = (false, false, null);
        ShowAll();
        _scroller.ScrollToTop();
    }

    /// <summary>320 wide, wider with bigger text.</summary>
    private void FitWidth() => Width = Math.Round(PanelWidth * Math.Max(Theme.TextScale, 1)) + Metrics.ShadowRoom.Left + Metrics.ShadowRoom.Right;

    /// <summary>
    /// The keys of the open menu (DESIGN.md 5.5). The window calls this first for every key press while the menu is
    /// open and no text field has the keyboard. True: the key was the menu's. False: the key is not the menu's; a
    /// step key then closes the menu and steps, any other bound key runs its action and the menu stays open.
    /// </summary>
    public bool HandleKey(Key key, ModifierKeys modifiers = ModifierKeys.None)
    {
        if (IsNaming) return false;
        bool shift = modifiers == ModifierKeys.Shift;
        if (modifiers != ModifierKeys.None && !(shift && key == Key.Tab)) return false;
        var stops = Stops;
        var ring = _ringShown ? stops.FirstOrDefault(r => r.Key == _ringKey) : null;
        switch (key)
        {
            case Key.Down or Key.Up or Key.Tab:
                if (stops.Count == 0) return true;
                int at = ring is null ? -1 : stops.IndexOf(ring), step = key == Key.Up || shift ? -1 : 1;
                PutRing(at < 0 ? stops[0] : stops[(at + step + stops.Count) % stops.Count]); // the first press: the first row
                return true;
            case Key.Home or Key.End:
                if (stops.Count > 0) PutRing(stops[key == Key.Home ? 0 : ^1]);
                return true;
            case Key.Enter when ring != null:
                ring.Use!();
                return true;
            case Key.Left or Key.Right when ring?.Step != null:
                ring.Step(key == Key.Left ? -1 : 1);
                return true;
            case Key.Escape:
                if (_tracksOpen) ShowTracks(false);
                else CloseRequested?.Invoke(this, EventArgs.Empty);
                return true;
            default:
                return false;
        }
    }

    // ---- For the tests ----

    internal IReadOnlyList<MoreRow> Rows => [.. _subtitleRows.Children.OfType<MoreRow>(), .. _playlistRows.Children.OfType<MoreRow>(), .. new[] { _newHost.Child }.OfType<MoreRow>(), .. _tagRows.Children.OfType<MoreRow>()];
    internal MoreRow? Row(string key) => Rows.FirstOrDefault(r => r.Key == key);
    internal string? RingKey => _ringShown ? _ringKey : null;
    internal Switch ShowSwitch => _switch;
    internal Stepper DelayStepper => _stepper;
    internal string TrackText => _trackValue.Text;
    internal bool TracksOpen => _tracksOpen;
    internal bool ShowsTrackChevron => _trackChevron.Visibility == Visibility.Visible;
    internal TextField? NameField { get; private set; }
    internal ThinScrollViewer Scroller => _scroller;
    /// <summary>The lines that are not rows: "No playlists yet", "No tags are set up".</summary>
    internal IReadOnlyList<string> Notes => [.. _playlistRows.Children.OfType<Border>().Concat(_tagRows.Children.OfType<Border>()).Select(b => ((TextBlock)b.Child).Text)];

    // ---- Subtitles ----

    private void OnSubtitlesChanged(object? sender, EventArgs e) => ShowSubtitles();

    private void ShowSubtitles()
    {
        var tracks = _subtitles?.Tracks ?? [];
        bool any = _videoPath != null && tracks.Any(t => t.IsSupported), on = any && _subtitles!.IsOn;
        int selected = any ? _subtitles!.SelectedTrack : -1;
        if (tracks.Count == 0 || _videoPath is null) _tracksOpen = false;

        // A video without subtitles: the switch off and disabled, "No subtitles", the delay disabled.
        _switch.IsOn = on;
        _showRow.IsEnabled = any;
        _trackValue.Text = !any ? "No subtitles" : selected >= 0 && selected < tracks.Count ? tracks[selected].Name : "";
        _trackValue.SetResourceReference(TextBlock.ForegroundProperty, any ? "text-muted" : "text-disabled");
        _trackChevron.Kind = _tracksOpen ? "chevron-up" : "chevron-down";
        _trackChevron.Visibility = tracks.Count > 0 && _videoPath != null ? Visibility.Visible : Visibility.Collapsed;
        _trackRow.Use = _trackChevron.Visibility == Visibility.Visible ? () => ShowTracks(!_tracksOpen) : null;
        _stepper.Value = DelayText(_subtitles?.DelayMs ?? 0);
        _stepper.ValueElement.SetResourceReference(TextBlock.ForegroundProperty, on ? "text" : "text-disabled");
        _trackRow.IsEnabled = _trackRow.Use != null;
        _delayRow.IsEnabled = on;

        _subtitleRows.Children.Clear();
        _subtitleRows.Children.Add(_showRow);
        _subtitleRows.Children.Add(_trackRow);
        if (_tracksOpen)
            for (int i = 0; i < tracks.Count; i++)
            {
                int index = i;
                var tick = new Icon { Kind = i == selected ? "check" : "", Size = Metrics.IconSize };
                tick.SetResourceReference(Icon.ForegroundProperty, "text");
                var row = new MoreRow("track:" + i, tracks[i].Name, trailing: tick, indent: Metrics.Space4, wholeRow: true) { IsEnabled = tracks[i].IsSupported };
                // Choosing a track closes the list and switches subtitles on.
                row.Use = () =>
                {
                    _tracksOpen = false;
                    if (_ringKey == row.Key) _ringKey = _trackRow.Key;
                    _subtitles?.SelectTrack(index);
                    _subtitles?.SetOn(true);
                    ShowSubtitles();
                };
                _subtitleRows.Children.Add(row);
            }
        _subtitleRows.Children.Add(_delayRow);
        Lines(_subtitleRows);
        ShowRing();
    }

    private void ShowTracks(bool open)
    {
        if (_ringKey?.StartsWith("track:", StringComparison.Ordinal) == true) _ringKey = _trackRow.Key;
        _tracksOpen = open;
        ShowSubtitles();
    }

    // ---- Playlists and tags ----

    /// <summary>
    /// The stores may report from any thread, and by the thousand while durations are read. Showing them looks at the
    /// video file: once for many reports, after waiting input, not while a step key is held, not for a closed menu.
    /// </summary>
    private void OnStoreChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.CheckAccess()) ShowStores();
        else if (Interlocked.Exchange(ref _storesPending, 1) == 0) Dispatcher.BeginInvoke(DispatcherPriority.Background, StoresChanged);
    }

    private void StoresChanged()
    {
        if (Motion.PutOff(StoresChanged)) return;
        Interlocked.Exchange(ref _storesPending, 0);
        if (IsVisible) ShowStores(); // a closed menu reads them afresh when it opens (Reset)
    }

    private void ShowStores()
    {
        ShowPlaylists();
        ShowTags();
    }

    private void ShowPlaylists()
    {
        var lists = _playlists?.Items ?? [];
        var holding = _videoPath is null || _playlists is null ? [] : _playlists.Containing(_videoPath);
        _playlistRows.Children.Clear();
        foreach (var list in lists)
        {
            var icon = new Icon { Kind = "folder", Size = Metrics.IconSize };
            icon.SetResourceReference(Icon.ForegroundProperty, "text");
            _playlistRows.Children.Add(TickRow("playlist:" + list.Id, list.Name, icon, holding.Contains(list.Id), on =>
            {
                if (_videoPath is null) return;
                if (on) _playlists?.Add(list.Id, _videoPath, VideoDuration); else _playlists?.Remove(list.Id, _videoPath);
            }));
        }
        if (lists.Count == 0) _playlistRows.Children.Add(Note("No playlists yet"));
        Lines(_playlistRows);
        _newRow.IsEnabled = _videoPath != null && _playlists != null;
        _newRow.HasLine = true;
        ShowRing();
    }

    private void ShowTags()
    {
        var has = _videoPath is null || _tagStore is null ? [] : _tagStore.TagsOf(_videoPath);
        _tagRows.Children.Clear();
        foreach (var tag in _tags.Active)
            _tagRows.Children.Add(TickRow("tag:" + tag.Index, tag.Name, new TagFlag { Color = TagFlags.ColorName(tag.Colour) }, has.Contains(tag.Index), on =>
            {
                if (_videoPath != null) _tagStore?.Set(_videoPath, tag.Index, on);
            }));
        if (_tags.Count == 0)
        {
            _tagRows.Children.Add(Note("No tags are set up"));
            _tagRows.Children.Add(new MoreRow("setup", "Set up tags…", wholeRow: true)
            {
                LabelColor = "accent",
                Use = () =>
                {
                    SetUpTagsRequested?.Invoke(this, EventArgs.Empty);
                    CloseRequested?.Invoke(this, EventArgs.Empty);
                },
            });
        }
        Lines(_tagRows);
        ShowRing();
    }

    /// <summary>A row with a tick box at its right end; the whole row ticks and unticks.</summary>
    private MoreRow TickRow(string key, string label, FrameworkElement leading, bool isOn, Action<bool> set)
    {
        var tick = new TickBox { IsChecked = isOn, Focusable = false, IsHitTestVisible = false };
        AutomationProperties.SetName(tick, label);
        tick.Toggled += (_, _) => set(tick.IsChecked);
        return new MoreRow(key, label, leading, tick, wholeRow: true) { Use = tick.Flip, IsEnabled = _videoPath != null };
    }

    // ---- New playlist ----

    /// <summary>The row "New playlist…" becomes a row 52 high holding the name field, which takes the keyboard at once.</summary>
    private void OpenNameField()
    {
        if (NameField != null || _videoPath is null || _playlists is null) return;
        var field = new TextField { Placeholder = "Playlist name", Margin = new Thickness(Metrics.Space4, Metrics.Space2, Metrics.Space4, Metrics.Space2) };
        field.Box.MaxLength = MostNameLength;
        AutomationProperties.SetName(field.Box, "Playlist name");
        field.Submitted += (_, _) => CreatePlaylist(field);
        field.Cancelled += (_, _) => CloseNameField(); // Esc with something typed
        field.Box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return; // Esc gives up the field, also an empty one; the menu stays open
            e.Handled = true;
            CloseNameField();
        };
        field.Box.LostKeyboardFocus += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (NameField == field && !field.Box.IsKeyboardFocused) CloseNameField(refocus: false);
        });
        _focusBeforeName = Keyboard.FocusedElement;
        NameField = field;
        _newHost.Child = field;
        UpdateLayout();
        field.Box.Focus();
        field.BringIntoView();
    }

    private void CreatePlaylist(TextField field)
    {
        string name = field.Text.Trim();
        if (name.Length == 0 || _playlists is not { } lists || _videoPath is null) return;
        if (lists.Items.Any(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            field.Error = "There is already a playlist with this name.";
            return;
        }
        // The field closes first, so the new row appears ticked above "New playlist…" in one go.
        CloseNameField();
        lists.CreateAndAdd(name, _videoPath, VideoDuration);
    }

    private void CloseNameField(bool refocus = true)
    {
        if (NameField is not { } field) return;
        bool typing = field.Box.IsKeyboardFocusWithin;
        NameField = null;
        _newHost.Child = _newRow;
        var before = _focusBeforeName;
        _focusBeforeName = null;
        if (refocus && typing) before?.Focus(); // back to the video, where the bound keys are heard
        ShowRing();
    }

    // ---- Shared ----

    private void ShowAll()
    {
        ShowSubtitles();
        ShowPlaylists();
        ShowTags();
    }

    private List<MoreRow> Stops => [.. Rows.Where(r => r.IsStop)];

    private void PutRing(MoreRow row)
    {
        (_ringKey, _ringShown) = (row.Key, true);
        ShowRing();
        row.BringIntoView();
    }

    private void ShowRing()
    {
        var rows = Rows;
        // The row with the ring went away (a track list closed, a playlist was deleted elsewhere): the first row has it.
        if (_ringShown && !rows.Any(r => r.Key == _ringKey && r.IsStop)) _ringKey = rows.FirstOrDefault(r => r.IsStop)?.Key;
        foreach (var row in rows) row.HasRing = _ringShown && row.Key == _ringKey;
    }

    /// <summary>Separators between the rows of one section: on top of every row but the first. A line of text counts as a row.</summary>
    private static void Lines(StackPanel section)
    {
        for (int i = 0; i < section.Children.Count; i++)
            if (section.Children[i] is MoreRow row) row.HasLine = i > 0;
    }

    /// <summary>Section title: a row 28 high, 16 from the left.</summary>
    private static Border Title(string text, double gapAbove = 0)
    {
        var title = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        title.SetResourceReference(StyleProperty, "section");
        title.SetResourceReference(TextBlock.ForegroundProperty, "text-muted");
        var row = new Border { Margin = new Thickness(0, gapAbove, 0, 0), Padding = new Thickness(Metrics.Space4, 0, Metrics.Space4, 0), Child = title };
        row.SetResourceReference(HeightProperty, "title-row-h");
        return row;
    }

    /// <summary>A line that is not a row: nothing to click, no stop for the ring.</summary>
    private static Border Note(string text)
    {
        var note = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        note.SetResourceReference(StyleProperty, "body");
        note.SetResourceReference(TextBlock.ForegroundProperty, "text-muted");
        var row = new Border { Padding = new Thickness(Metrics.Space4, 0, Metrics.Space4, 0), Child = note };
        row.SetResourceReference(HeightProperty, "row-h-dense");
        return row;
    }

    private static bool IsInside(DependencyObject hit, DependencyObject parent)
    {
        for (DependencyObject? at = hit; at != null; at = at is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
            if (at == parent) return true;
        return false;
    }
}
