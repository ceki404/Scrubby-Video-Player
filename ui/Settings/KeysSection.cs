using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>
/// Settings → Keyboard shortcuts (DESIGN.md 6.10, 6.11). The one section with a draft: nothing here changes a key
/// until Save.
/// </summary>
internal sealed class KeysSection : SectionView
{
    public const string FramesNote = "The 3× scrub is always Ctrl with the step keys and follows them when they change.";
    public const string MouseOn = "Pan and zoom work with the mouse only. Over the volume slider the wheel changes the volume.";
    public const string MouseOff = "Pan and zoom is switched off in Control bar setup.";

    private readonly SettingsContext _context;
    private readonly Dictionary<PlayerAction, KeyLine> _lines = [];
    private readonly TextBlock _status = SettingsParts.Text("", "note", "text-muted");
    private readonly Border _footer;
    private readonly Block _mouse;
    private readonly MouseDrawing _drawing = new();
    private string? _refusal;
    private bool? _mouseOn;
    private Window? _window;

    public KeysSection(SettingsContext context) : base(SettingsSection.KeyboardShortcuts)
    {
        _context = context;
        Draft = context.Bindings.StartDraft();

        foreach (string group in PlayerActions.Groups)
        {
            var block = Add(new Block { Title = group, Note = group == "Frames" ? FramesNote : null });
            foreach (var info in PlayerActions.All.Where(a => a.Group == group))
            {
                var line = new KeyLine(info, this);
                _lines[info.Action] = line;
                block.Rows.Add(line);
                if (info.Action == PlayerAction.NextFrame) block.Rows.Add(Scrub);
            }
        }
        _mouse = Add(new Block { Title = "Mouse", Rows = { _drawing }, Note = MouseOn });

        // The footer: status line, then Reset all on the left, Discard and Save on the right.
        _status.TextWrapping = TextWrapping.Wrap;
        _status.TextTrimming = TextTrimming.CharacterEllipsis;
        _status.Margin = new Thickness(0, Metrics.Space3, 0, 0);
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);
        SaveButton.SetResourceReference(StyleProperty, "button-primary");
        ResetAllButton.Click += (_, _) => Edit(Draft.ResetAll);
        DiscardButton.Click += (_, _) => Discard();
        SaveButton.Click += (_, _) => Save();
        var buttons = new Grid
        {
            Margin = new Thickness(0, Metrics.Space2, 0, 0),
            Children =
            {
                ResetAllButton,
                new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { DiscardButton, SaveButton } },
            },
        };
        _footer = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = new StackPanel { Children = { _status, buttons } } };
        _footer.SetResourceReference(Border.BorderBrushProperty, "separator");
        _footer.SetResourceReference(Border.BackgroundProperty, "bg");
        Loaded += (_, _) => Watch(Window.GetWindow(this));
        Unloaded += (_, _) => Watch(null);
        Show();
    }

    public KeyDraft Draft { get; private set; }
    public KitButton ResetAllButton { get; } = new() { Content = "Reset all", HorizontalAlignment = HorizontalAlignment.Left };
    public KitButton DiscardButton { get; } = new() { Content = "Discard" };
    public KitButton SaveButton { get; } = new() { Content = "Save", Margin = new Thickness(Metrics.Space3, 0, 0, 0) };
    public FastScrubLine Scrub { get; } = new();
    public override FrameworkElement Footer => _footer;

    /// <summary>How many actions have another key in the draft than saved.</summary>
    public int UnsavedCount => PlayerActions.All.Count(a => Draft[a.Action] != _context.Bindings[a.Action]);

    internal KeyLine Line(PlayerAction action) => _lines[action];
    internal string Status => _status.Text;
    internal bool StatusIsError { get; private set; }
    internal string MouseNote { get; private set; } = MouseOn;
    internal MouseDrawing Drawing => _drawing;
    internal Hyperlink? MouseLink { get; private set; }

    /// <summary>The Save button: the draft's keys become the saved ones. Nothing happens while two actions share a key.</summary>
    public void Save()
    {
        StopListening();
        if (!_context.Bindings.Save(Draft)) return;
        _refusal = null;
        Show();
    }

    /// <summary>The Discard button: the draft is thrown away.</summary>
    public void Discard()
    {
        StopListening();
        Draft = _context.Bindings.StartDraft();
        _refusal = null;
        Show();
    }

    public void StopListening()
    {
        foreach (var line in _lines.Values) line.StopListening();
    }

    /// <summary>The saved keys or the bar's parts changed. A draft with changes is kept.</summary>
    public override void Refresh()
    {
        if (!Draft.HasUnsavedChanges && PlayerActions.All.Any(a => Draft[a.Action] != _context.Bindings[a.Action])) Draft = _context.Bindings.StartDraft();
        Show();
    }

    public override RevealTarget? Target(SettingLine line) => line.Id switch
    {
        SettingId.Shortcut => new(_lines[line.Action!.Value].Field, Ring: false),
        SettingId.FastScrub => new(Scrub, Focus: false, Inside: true),
        SettingId.Mouse => new(_mouse.RowsPanel, Focus: false, Inside: true, Radius: Metrics.RadiusLg.TopLeft),
        _ => null,
    };

    public override void OnLeft() => StopListening();
    public override void OnWindowDeactivated() => StopListening();

    /// <summary>A row changed the draft.</summary>
    internal void Edit(Action change)
    {
        change();
        _refusal = null;
        Show();
    }

    /// <summary>A key was refused: the message stays in the status line until the next key.</summary>
    internal void Refuse(string? message)
    {
        _refusal = message;
        ShowStatus();
    }

    internal void ListeningStarted(KeyLine line)
    {
        foreach (var other in _lines.Values)
            if (other != line) other.StopListening();
    }

    /// <summary>
    /// The keys that more than one row uses, each with the names of its rows in list order. The 3× scrub row uses Ctrl
    /// with each step key.
    /// </summary>
    internal IReadOnlyList<(KeyCombo Key, IReadOnlyList<string> Names)> ClashGroups()
    {
        var uses = new List<(KeyCombo Key, string Name)>();
        foreach (var info in PlayerActions.All)
        {
            if (Draft[info.Action] is not { } key) continue;
            uses.Add((key, info.Name));
            if (info.Action == PlayerAction.NextFrame)
                uses.AddRange(new[] { PlayerAction.PreviousFrame, PlayerAction.NextFrame }.Select(step => Draft[step]).OfType<KeyCombo>().Select(k => (k.WithCtrl, PlayerActions.FastScrubName)));
        }
        return [.. uses.GroupBy(u => u.Key).Where(g => g.Select(u => u.Name).Distinct().Count() > 1)
            .Select(g => (g.Key, (IReadOnlyList<string>)[.. g.Select(u => u.Name).Distinct()]))];
    }

    private void Show()
    {
        var clashing = ClashGroups().SelectMany(g => g.Names).ToHashSet();
        foreach (var line in _lines.Values) line.Show(clashing.Contains(line.Info.Name));
        Scrub.Show(Draft, clashing.Contains(PlayerActions.FastScrubName));
        ResetAllButton.IsEnabled = Draft.AnyChanged;
        DiscardButton.IsEnabled = Draft.HasUnsavedChanges;
        SaveButton.IsEnabled = Draft.HasUnsavedChanges && Draft.CanSave;
        ShowStatus();
        ShowMouse();
    }

    private void ShowStatus()
    {
        var clashes = ClashGroups();
        int unsaved = UnsavedCount;
        (string text, bool error) = _refusal != null ? (_refusal, true)
            : clashes.Count == 1 ? ($"{clashes[0].Key} is used by {And(clashes[0].Names)}. Change one of them to save.", true)
            : clashes.Count > 1 ? ($"{clashes.Count} keys are used twice. Change the red ones to save.", true)
            : unsaved == 0 ? ("No unsaved changes", false)
            : (unsaved == 1 ? "1 unsaved change" : $"{unsaved} unsaved changes", false);
        _status.Text = text;
        _status.MaxHeight = 2 * (double)Theme.Resource("line-18"); // two lines at most
        StatusIsError = error;
        _status.SetResourceReference(TextBlock.ForegroundProperty, error ? "danger" : "text-muted");
    }

    private static string And(IReadOnlyList<string> names) =>
        names.Count <= 2 ? string.Join(" and ", names) : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];

    /// <summary>The drawing fades and the note changes when pan and zoom is switched off.</summary>
    private void ShowMouse()
    {
        bool on = _context.Settings.Current.Bar.PanAndZoom;
        if (_mouseOn == on) return;
        _mouseOn = on;
        _drawing.Opacity = on ? 1 : 0.45;
        MouseNote = on ? MouseOn : MouseOff;
        _mouse.Note = MouseNote;
        MouseLink = null;
        if (on) return;

        // The words "Control bar setup" are a link inside the sentence.
        const string words = SettingsIndex.BarSetupTitle;
        int at = MouseOff.IndexOf(words, StringComparison.Ordinal);
        var link = new Hyperlink(new Run(words)) { TextDecorations = null, Cursor = Cursors.Hand };
        link.SetResourceReference(TextElement.ForegroundProperty, "accent");
        link.SetResourceReference(FrameworkContentElement.FocusVisualStyleProperty, "focus-ring-sm");
        link.MouseEnter += (_, _) => link.TextDecorations = TextDecorations.Underline;
        link.MouseLeave += (_, _) => link.TextDecorations = null;
        link.Click += (_, _) => _context.OpenBarSetup();
        var note = _mouse.NoteElement.Inlines;
        note.Clear();
        note.Add(new Run(MouseOff[..at]));
        note.Add(link);
        note.Add(new Run(MouseOff[(at + words.Length)..]));
        MouseLink = link;
    }

    /// <summary>A click anywhere but on the listening field ends listening.</summary>
    private void Watch(Window? window)
    {
        if (_window != null) _window.PreviewMouseDown -= OnWindowMouseDown;
        _window = window;
        if (_window != null) _window.PreviewMouseDown += OnWindowMouseDown;
    }

    private void OnWindowMouseDown(object sender, MouseButtonEventArgs e)
    {
        foreach (var line in _lines.Values)
            if (line.IsListening && !line.Field.IsMouseOver) line.StopListening();
    }
}

/// <summary>One action of the list: its name, the default (when changed), the key field and the round reset button.</summary>
internal sealed class KeyLine : Grid
{
    private readonly KeysSection _section;
    private readonly TextBlock _name, _default = SettingsParts.Text("", "note", "text-muted");
    private bool _listening;

    public KeyLine(PlayerActionInfo info, KeysSection section)
    {
        (Info, _section) = (info, section);
        SetResourceReference(HeightProperty, "row-h");
        Margin = new Thickness(Metrics.Space4, 0, Metrics.Space4, 0);
        double[] widths = [0, -1, -1, Metrics.RoundButton];
        foreach (double width in widths)
            ColumnDefinitions.Add(new ColumnDefinition { Width = width == 0 ? new GridLength(1, GridUnitType.Star) : width < 0 ? GridLength.Auto : new GridLength(width) });

        _name = SettingsParts.Text(info.Name, "body");
        _name.VerticalAlignment = _default.VerticalAlignment = VerticalAlignment.Center;
        _name.TextTrimming = TextTrimming.CharacterEllipsis;
        _default.Margin = new Thickness(Metrics.Space3, 0, 0, 0);
        Field.HorizontalAlignment = HorizontalAlignment.Left;
        Field.Margin = new Thickness(Metrics.Space3, 0, Metrics.Space2, 0);
        AutomationProperties.SetName(Field, info.Name);
        ResetButton.VerticalAlignment = VerticalAlignment.Center;

        Field.Click += (_, _) => StartListening();
        Field.ClearClicked += () => _section.Edit(() => _section.Draft.Clear(Info.Action));
        Field.PreviewKeyDown += OnFieldKeyDown;
        Field.PreviewKeyUp += OnFieldKeyUp;
        Field.LostKeyboardFocus += (_, _) => StopListening();
        ResetButton.Click += (_, _) =>
        {
            Field.Focus(); // the button is about to go
            _section.Edit(() => _section.Draft.Reset(Info.Action));
        };

        var parts = new FrameworkElement[] { _name, _default, Field, ResetButton };
        for (int i = 0; i < parts.Length; i++)
        {
            SetColumn(parts[i], i);
            Children.Add(parts[i]);
        }
    }

    public PlayerActionInfo Info { get; }
    public KeyField Field { get; } = new();
    public RoundButton ResetButton { get; } = new();
    public bool IsListening => _listening;

    internal string? DefaultText => _default.Visibility == Visibility.Visible ? _default.Text : null;
    internal bool ShowsClash { get; private set; }

    /// <summary>Shows the draft's key for this action.</summary>
    public void Show(bool clash)
    {
        var draft = _section.Draft;
        ShowsClash = clash;
        _name.SetResourceReference(TextBlock.ForegroundProperty, clash ? "danger" : "text");
        bool changed = draft.IsChanged(Info.Action);
        string standard = SettingsText.Key(KeyDraft.Default(Info.Action), "none");
        _default.Text = "Default: " + standard;
        _default.Visibility = changed ? Visibility.Visible : Visibility.Collapsed;
        ResetButton.Visibility = changed ? Visibility.Visible : Visibility.Hidden; // its column stays, so the fields line up
        ResetButton.Label = "Reset to " + standard;
        if (!_listening) Field.ShowKey(draft.Caps(Info.Action), clash);
    }

    public void StartListening()
    {
        if (_listening) return;
        _section.ListeningStarted(this);
        _section.Refuse(null);
        _listening = true;
        Field.Focus();
        Field.ShowListening([]);
    }

    /// <summary>Ends listening without a change.</summary>
    public void StopListening()
    {
        if (!_listening) return;
        _listening = false;
        _section.Refuse(null);
        Field.ShowKey(_section.Draft.Caps(Info.Action), ShowsClash);
    }

    private void OnFieldKeyDown(object sender, KeyEventArgs e)
    {
        if (_listening)
        {
            e.Handled = true;
            if (!e.IsRepeat) Press(KeyConvert.VirtualKey(e), KeyConvert.Modifiers(e.KeyboardDevice.Modifiers));
        }
        else if (e.Key is Key.Delete or Key.Back && e.KeyboardDevice.Modifiers == ModifierKeys.None)
        {
            e.Handled = true;
            _section.Edit(() => _section.Draft.Clear(Info.Action));
        }
    }

    private void OnFieldKeyUp(object sender, KeyEventArgs e)
    {
        if (!_listening) return;
        e.Handled = true; // also keeps Alt from opening the window menu
        Field.ShowListening(KeyNames.ModifierCaps(KeyConvert.Modifiers(e.KeyboardDevice.Modifiers)));
    }

    /// <summary>A key went down while listening.</summary>
    internal void Press(int vk, KeyModifiers modifiers)
    {
        if (!_listening) return;
        if (vk == 0x1B && modifiers == KeyModifiers.None) // Esc
        {
            StopListening();
            return;
        }
        var result = _section.Draft.Set(Info.Action, new KeyCombo(vk, modifiers));
        switch (result.Outcome)
        {
            case KeySetOutcome.Incomplete:
                Field.ShowListening(KeyNames.ModifierCaps(modifiers));
                break;
            case KeySetOutcome.Refused:
                Field.ShowListening([]);
                _section.Refuse(result.Message);
                break;
            default:
                _listening = false;
                _section.Edit(() => { });
                break;
        }
    }
}

/// <summary>The fixed row "3× scrub": Ctrl with the two step keys of the draft. No field, not focusable.</summary>
internal sealed class FastScrubLine : Grid
{
    private readonly TextBlock _name = SettingsParts.Text(PlayerActions.FastScrubName, "body");
    private readonly KeyCaps _back = new(), _forward = new() { Margin = new Thickness(Metrics.Space3, 0, 0, 0) };

    public FastScrubLine()
    {
        SetResourceReference(HeightProperty, "row-h");
        Margin = new Thickness(Metrics.Space4, 0, Metrics.Space4, 0);
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Metrics.RoundButton) });
        _name.VerticalAlignment = VerticalAlignment.Center;
        var caps = new Viewbox
        {
            StretchDirection = StretchDirection.DownOnly, Margin = new Thickness(Metrics.Space3, 0, Metrics.Space2, 0), HorizontalAlignment = HorizontalAlignment.Left,
            Child = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Children = { _back, _forward } },
        };
        caps.SetResourceReference(WidthProperty, "key-field-w");
        var icon = new Icon { Kind = "lock", Size = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(Icon.ForegroundProperty, "text-muted");
        SetColumn(caps, 1);
        SetColumn(icon, 2);
        Children.Add(_name);
        Children.Add(caps);
        Children.Add(icon);
    }

    internal IReadOnlyList<string> BackCaps => _back.Caps;
    internal IReadOnlyList<string> ForwardCaps => _forward.Caps;
    internal bool ShowsClash { get; private set; }

    /// <summary>A step key with no key leaves its pair out.</summary>
    public void Show(KeyDraft draft, bool clash)
    {
        ShowsClash = clash;
        _back.Caps = draft.FastScrubBack is { } back ? KeyNames.Caps(back) : [];
        _forward.Caps = draft.FastScrubForward is { } forward ? KeyNames.Caps(forward) : [];
        _forward.Margin = new Thickness(_back.Caps.Count > 0 ? Metrics.Space3 : 0, 0, 0, 0);
        _name.SetResourceReference(TextBlock.ForegroundProperty, clash ? "danger" : "text");
        foreach (var cap in _back.Children.OfType<Border>().Concat(_forward.Children.OfType<Border>()))
        {
            cap.SetResourceReference(Border.BorderBrushProperty, clash ? "danger" : "border");
            (cap.Child as TextBlock)?.SetResourceReference(TextBlock.ForegroundProperty, clash ? "danger" : "text");
        }
        AutomationProperties.SetName(this, $"{PlayerActions.FastScrubName}: {string.Join(" ", _back.Caps)} {string.Join(" ", _forward.Caps)}");
    }
}
