using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>What a row is: a video, a playlist of the tree (it opens and closes), or the line "No videos yet" under an empty one.</summary>
public enum RowKind { Video, Playlist, Note }

/// <summary>What one row shows. Its key, kind and playlist never change; the rest may.</summary>
public sealed class RowModel(string key) : INotifyPropertyChanged
{
    private static readonly IReadOnlyList<TagDefinition> NoTags = [];

    private string _path = "", _title = "", _secondLine = "", _duration = "", _count = "";
    private bool _isOpen, _isMissing, _isPlaying, _isExpanded, _isFirst, _hasNote;
    private IReadOnlyList<TagDefinition> _tags = NoTags;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The path in the folder list, the entry's ID on the shelf, and in the tree a key made of playlist and entry.</summary>
    public string Key { get; } = key;
    public RowKind Kind { get; init; }
    /// <summary>The playlist this row is or belongs to; null outside the tree.</summary>
    public string? PlaylistId { get; init; }
    /// <summary>The entry's ID in its playlist; null for other rows.</summary>
    public string? VideoId { get; init; }

    public string Path { get => _path; set { if (Set(ref _path, value, nameof(Path))) Notify(nameof(Name), nameof(Location), nameof(SpokenName), nameof(RowTip)); } }
    /// <summary>The name of a playlist, or the text of a note.</summary>
    public string Title { get => _title; set { if (Set(ref _title, value, nameof(Title))) Notify(nameof(Name), nameof(SpokenName)); } }
    public string Name => Kind == RowKind.Video ? System.IO.Path.GetFileName(_path) : _title;
    /// <summary>Shelf and playlists: the user's note, else the folder; "Missing" for a missing video.</summary>
    public string SecondLine { get => _secondLine; set { if (Set(ref _secondLine, value, nameof(SecondLine))) Notify(nameof(SpokenName)); } }
    /// <summary>The second line is the user's note: the row grows under the pointer to show the folder too.</summary>
    public bool HasNote { get => _hasNote; set { if (Set(ref _hasNote, value, nameof(HasNote))) Notify(nameof(SpokenName)); } }
    /// <summary>The full path of the video's folder.</summary>
    public string Location => System.IO.Path.GetDirectoryName(_path) ?? "";
    public string Duration { get => _duration; set => Set(ref _duration, value, nameof(Duration)); }
    /// <summary>Playlists only: how many videos it holds.</summary>
    public string Count { get => _count; set { if (Set(ref _count, value, nameof(Count))) Notify(nameof(SpokenName)); } }
    /// <summary>The open video: a lighter row and a stronger name, in every list it appears in.</summary>
    public bool IsOpen { get => _isOpen; set => Set(ref _isOpen, value, nameof(IsOpen)); }
    public bool IsMissing { get => _isMissing; set { if (Set(ref _isMissing, value, nameof(IsMissing))) Notify(nameof(SpokenName), nameof(RowTip)); } }
    /// <summary>The open video in the list being played: it carries the marker. A playlist: it is the list being played.</summary>
    public bool IsPlaying { get => _isPlaying; set => Set(ref _isPlaying, value, nameof(IsPlaying)); }
    /// <summary>A playlist that shows its videos.</summary>
    public bool IsExpanded { get => _isExpanded; set => Set(ref _isExpanded, value, nameof(IsExpanded)); }
    /// <summary>The first row of its list has no hairline above it.</summary>
    public bool IsFirst { get => _isFirst; set => Set(ref _isFirst, value, nameof(IsFirst)); }
    /// <summary>The video's tags that are in use, in tag order.</summary>
    public IReadOnlyList<TagDefinition> Tags
    {
        get => _tags;
        set
        {
            if (_tags.SequenceEqual(value)) return;
            _tags = value.Count == 0 ? NoTags : value;
            Notify(nameof(Tags), nameof(SpokenName));
        }
    }

    /// <summary>Where the hairline above the row begins: where its label begins (DESIGN.md 2.19, 3.7).</summary>
    public Thickness LineMargin => new(Kind == RowKind.Playlist ? 64 : PlaylistId != null ? 56 : 32, 0, 16, 0);

    public string SpokenName => Kind switch
    {
        RowKind.Playlist => $"{Name}, playlist, {(_count.Length == 0 ? "0" : _count)} videos",
        RowKind.Note => Name,
        _ => Name + (_isMissing ? ", Missing" : "") + (_hasNote ? ", " + _secondLine : "") + (_tags.Count == 0 ? "" : ", " + string.Join(", ", _tags.Select(t => t.Name))),
    };

    /// <summary>A missing video shows where it was last seen.</summary>
    public string? RowTip => _isMissing ? _path : null;

    private bool Set<T>(ref T field, T value, string name)
    {
        if (Equals(field, value)) return false;
        field = value;
        Notify(name);
        return true;
    }

    private void Notify(params string[] names)
    {
        foreach (string name in names) PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>Chooses the template of a row of the playlists tree by its kind.</summary>
public sealed class TreeRowTemplates : DataTemplateSelector
{
    public override DataTemplate? SelectTemplate(object item, DependencyObject container) =>
        item is RowModel row && container is FrameworkElement element
            ? element.TryFindResource(row.Kind switch { RowKind.Playlist => "row-playlist", RowKind.Note => "row-note", _ => "row-playlist-video" }) as DataTemplate
            : null;
}

/// <summary>A row that opens on a click, without taking the focus or a selection.</summary>
public sealed class VideoRow : ListBoxItem
{
    public static readonly DependencyProperty IsPressedProperty =
        DependencyProperty.Register(nameof(IsPressed), typeof(bool), typeof(VideoRow), new PropertyMetadata(false));

    /// <summary>The third line, with the folder, is shown.</summary>
    public static readonly DependencyProperty IsGrownProperty =
        DependencyProperty.Register(nameof(IsGrown), typeof(bool), typeof(VideoRow), new PropertyMetadata(false));

    private EllipsisText? _name;
    private bool _isTyping;

    public bool IsGrown { get => (bool)GetValue(IsGrownProperty); private set => SetValue(IsGrownProperty, value); }
    /// <summary>A video has a second line here.</summary>
    internal bool TwoLines { get; init; }
    /// <summary>The field for its note is open, below the two lines.</summary>
    internal bool IsTyping
    {
        set
        {
            _isTyping = value;
            FitHeight();
        }
    }

    private bool WantsToGrow => !_isTyping && Model is { HasNote: true } && (IsMouseOver || IsKeyboardFocused);
    private double RestHeight => Size(TwoLines && Model is { Kind: RowKind.Video } ? "video-row-h" : "row-h-dense");
    private static double Size(string token) => (double)Theme.Resource(token);

    /// <summary>The height for what the row shows, at once.</summary>
    internal void FitHeight()
    {
        Motion.Stop(this, HeightProperty); // a recycled row may still be moving
        IsGrown = WantsToGrow;
        Height = RestHeight + (_isTyping ? Size("small-button-h") + Metrics.Space2 : IsGrown ? Size("line-18") : 0);
    }

    /// <summary>With a note, the row under the pointer or with the ring grows by a line for the folder. Nothing moves while a step key is held.</summary>
    private void Grow()
    {
        if (Motion.PutOff(Grow)) return;
        bool grow = WantsToGrow;
        if (_isTyping || grow == IsGrown && !Motion.IsRunning(this, HeightProperty)) return;
        if (grow) IsGrown = true;
        Motion.To(this, HeightProperty, RestHeight + (grow ? Size("line-18") : 0), Motion.FadeMs, () => IsGrown = grow);
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        if (Model is { HasNote: true }) Grow();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (IsGrown) Grow();
    }

    protected override void OnIsKeyboardFocusedChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsKeyboardFocusedChanged(e);
        if (IsGrown || Model is { HasNote: true }) Grow();
    }

    public bool IsPressed { get => (bool)GetValue(IsPressedProperty); private set => SetValue(IsPressedProperty, value); }
    public RowModel? Model => DataContext as RowModel;

    /// <summary>The row's name as it is drawn; null until the row has its contents.</summary>
    internal EllipsisText? NameText
    {
        get
        {
            if (_name is null || !_name.IsDescendantOf(this)) _name = Find<EllipsisText>(this, "NameText");
            return _name;
        }
    }

    /// <summary>A named part of the row's contents.</summary>
    internal T? Part<T>(string name) where T : FrameworkElement => Find<T>(this, name);

    // The base class would select and focus the row on every click: it is not called on purpose.
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (Model is null or { IsMissing: true } or { Kind: RowKind.Note }) return;
        CaptureMouse();
        IsPressed = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (IsMouseCaptured) IsPressed = new Rect(RenderSize).Contains(e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        e.Handled = true;
        bool clicked = IsPressed;
        if (IsMouseCaptured) ReleaseMouseCapture();
        IsPressed = false;
        if (clicked && Model is { } model) (ItemsControl.ItemsControlFromItemContainer(this) as VideoListBox)?.Activate(model);
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) => IsPressed = false;
    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e) => e.Handled = true;

    /// <summary>
    /// The row's tooltip: where a missing video was last seen, else the full name while it is shortened, or the full
    /// path while its folder is. It belongs to
    /// the row, not to the text, so that it also shows when the ring lands on the row.
    /// </summary>
    protected override Size ArrangeOverride(Size arrangeBounds)
    {
        var size = base.ArrangeOverride(arrangeBounds);
        string? tip = Model is not { } model ? null : model.RowTip ?? (FolderIsShortened(model) ? model.Path : NameText is { IsShortened: true } ? model.Name : null);
        // Once made, the tooltip is kept and only switched off: making it again would add its handlers again.
        if (tip != null && Tip.GetText(this) != tip) Tip.SetText(this, tip);
        if (ToolTip != null) ToolTipService.SetIsEnabled(this, tip != null);
        return size;
    }

    private bool FolderIsShortened(RowModel model) => TwoLines && model.Kind == RowKind.Video
        && (model.HasNote ? IsGrown && Part<EllipsisText>("Where") is { IsShortened: true } : Part<EllipsisText>("Second") is { IsShortened: true });

    private static T? Find<T>(DependencyObject root, string name) where T : FrameworkElement
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T { Name: var found } element && found == name) return element;
            if (Find<T>(child, name) is { } deeper) return deeper;
        }
        return null;
    }
}

/// <summary>
/// A list of rows. The ListBox selection is used only to remember where the keyboard is; what the user sees as selected
/// is RowModel.IsOpen.
/// </summary>
public sealed class VideoListBox : ListBox
{
    private readonly Queue<VideoRow> _bare = new();
    private readonly List<VideoRow> _made = []; // about as many as fit into the view: they are used again
    private bool _menuOpen, _focusing;

    private static readonly DependencyProperty TextScaleProperty = DependencyProperty.Register("TextScale", typeof(double), typeof(VideoListBox),
        new PropertyMetadata(1.0, (d, _) => ((VideoListBox)d).FitRows()));

    public VideoListBox()
    {
        ContextMenuOpening += OnContextMenuOpening;
        SetResourceReference(TextScaleProperty, "text-scale");
    }

    /// <summary>After another text size, or notes that came or went: the rows get their new height at once.</summary>
    internal void FitRows()
    {
        foreach (var row in _made) row.FitHeight();
    }

    /// <summary>
    /// A new row costs over a millisecond, and a list has up to fifty in view: all at once, a step key would have to wait
    /// for them. So rows come up empty and get their contents one at a time, after any input. Reused rows keep theirs.
    /// </summary>
    private void DressNext()
    {
        if (_bare.Count == 0 || Motion.PutOff(DressNext)) return;
        _bare.Dequeue().ClearValue(TemplateProperty);
        if (_bare.Count > 0) Dispatcher.BeginInvoke(DispatcherPriority.Background, DressNext);
    }

    /// <summary>Click or Enter on a row.</summary>
    public event Action<RowModel>? Activated;

    /// <summary>A key of its own on the row with the ring: Delete, F2, Left, Right. Returns whether it did something.</summary>
    public Func<RowModel, Key, bool>? RowKey { get; set; }

    /// <summary>Its videos have a second line; the other rows have one.</summary>
    public bool TwoLines { get; init; }
    /// <summary>Builds the context menu of a row; null = the row has none.</summary>
    public required Func<RowModel, ContextMenu?> Menu { get; init; }

    internal void Activate(RowModel row) => Activated?.Invoke(row);

    internal VideoRow? RowOf(RowModel model) => ItemContainerGenerator.ContainerFromItem(model) as VideoRow;

    /// <summary>The row with its contents, also when it was still waiting for them or was out of view.</summary>
    internal VideoRow? DressedRowOf(RowModel model)
    {
        ScrollIntoView(model);
        UpdateLayout();
        if (RowOf(model) is not { } row) return null;
        if (row.Template is null) row.ClearValue(TemplateProperty);
        row.UpdateLayout();
        return row;
    }

    protected override DependencyObject GetContainerForItemOverride()
    {
        var row = new VideoRow { Template = null, TwoLines = TwoLines };
        _made.Add(row);
        _bare.Enqueue(row);
        if (_bare.Count == 1) Dispatcher.BeginInvoke(DispatcherPriority.Background, DressNext);
        return row;
    }
    protected override bool IsItemItsOwnContainerOverride(object item) => item is VideoRow;

    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        base.PrepareContainerForItemOverride(element, item);
        var row = (VideoRow)element;
        row.FitHeight();
        Motion.Stop(row, OpacityProperty);
        row.Opacity = 1;
        row.IsEnabled = item is not RowModel { Kind: RowKind.Note }; // a note is no stop for the keyboard and has no hover
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.OriginalSource is not TextBox && Keyboard.Modifiers == ModifierKeys.None && SelectedItem is RowModel row && e.Key is (Key.Enter or Key.Delete or Key.F2 or Key.Left or Key.Right))
        {
            e.Handled = true;
            if (e.IsRepeat) return;
            if (e.Key == Key.Enter) Activate(row); else RowKey?.Invoke(row, e.Key);
            return;
        }
        base.OnKeyDown(e);
    }

    /// <summary>Tab into the list starts at the open file.</summary>
    protected override void OnIsKeyboardFocusWithinChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnIsKeyboardFocusWithinChanged(e);
        if (_menuOpen || _focusing || !(bool)e.NewValue || Items.Count == 0) return;
        if (Keyboard.FocusedElement is TextBox) return; // a name is being typed
        if (Items.OfType<RowModel>().FirstOrDefault(r => r.IsOpen) is { } open && open != SelectedItem) FocusRow(open);
    }

    internal void FocusRow(RowModel model)
    {
        SelectedItem = model;
        ScrollIntoView(model);
        UpdateLayout();
        _focusing = true;
        RowOf(model)?.Focus();
        _focusing = false;
    }

    private void OnContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        var source = e.OriginalSource as DependencyObject;
        if (source is null || (source as VideoRow ?? ContainerFromElement(this, source) as VideoRow) is not { Model: { } model } row) return;
        if (Menu(model) is not { } menu) return;
        bool byMouse = e.CursorLeft >= 0;
        Prepare(menu, row);
        menu.Placement = byMouse ? System.Windows.Controls.Primitives.PlacementMode.MousePoint : System.Windows.Controls.Primitives.PlacementMode.Bottom;
        // The frame's transparent shadow room must not count.
        menu.HorizontalOffset = byMouse ? -Metrics.ShadowRoom.Left : -Metrics.ShadowRoom.Left + Metrics.Space2;
        menu.VerticalOffset = -Metrics.ShadowRoom.Top;
        menu.IsOpen = true;
    }

    private void Prepare(ContextMenu menu, VideoRow row)
    {
        menu.PlacementTarget = row;
        menu.Opened += (_, _) => _menuOpen = true;
        menu.Closed += (_, _) => Dispatcher.BeginInvoke(() => _menuOpen = false); // after the focus has come back
    }
}
