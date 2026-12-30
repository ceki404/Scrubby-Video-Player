using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>A click on a video in one of the lists: open this file, and play it from this list.</summary>
public sealed record OpenRequest(string Path, PlaySource Source);

/// <summary>
/// The side menu (DESIGN.md 3.4 to 3.10): the folder's videos above; below, the tabs Liked and Playlists. Its width is
/// MenuWidth, with the hairline towards the pane inside it. It stands below the top bar.
/// </summary>
public sealed partial class SideMenu : UserControl
{
    private const double Inset = 8, SplitGap = 16, GripWidth = 6;
    /// <summary>DESIGN.md 3.10: narrower than 864 the side menu hides itself; it returns at 904.</summary>
    public const double HideBelowWindowWidth = Metrics.SideMenuMinWidth + Metrics.PaneMinWidth, ReturnAtWindowWidth = 904;

    private static ResourceDictionary? _rows;

    private readonly VideoListBox _folderList, _likedList, _treeList;
    private readonly Tabs _tabs = new();
    private readonly TextBlock _folderCount = new(), _folderEmpty = new(), _likedEmpty = new(), _treeEmpty = new();
    private readonly TextBlock _folderTitle = new() { Text = "In this folder" };
    private readonly Border _folderHeader, _folderPanel;
    private readonly RowDefinition _upper = new() { MinHeight = Metrics.HalfMinHeight }, _lower = new() { MinHeight = Metrics.HalfMinHeight };
    private double _menuWidth = Metrics.SideMenuWidth, _chosenWidth = Metrics.SideMenuWidth, _maxWidth = Metrics.SideMenuMaxWidth, _split = 0.5;
    private bool _fits = true;
    private Window? _window;

    public SideMenu()
    {
        Focusable = false;
        Resources.MergedDictionaries.Add(_rows ??= new ResourceDictionary { Source = new Uri("/FramePlayer.Ui;component/SideMenu/Rows.xaml", UriKind.Relative) });

        _folderList = new VideoListBox { Menu = FolderMenu, ItemsSource = _folderRows };
        _folderList.SetResourceReference(ItemsControl.ItemTemplateProperty, "row-folder");
        _folderList.Activated += row => Open(row, PlaySource.Folder);
        AutomationProperties.SetName(_folderList, "In this folder");

        _likedList = new VideoListBox { TwoLines = true, Menu = LikedMenu, ItemsSource = _likedRows };
        _likedList.SetResourceReference(ItemsControl.ItemTemplateProperty, "row-liked");
        _likedList.Activated += row => Open(row, PlaySource.Liked);
        _likedList.RowKey = (row, key) => key == Key.Delete && RemoveLiked(row, fromKeyboard: true);
        _likedList.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(OnRowButton));
        AutomationProperties.SetName(_likedList, "Liked");

        _treeList = new VideoListBox { TwoLines = true, Menu = TreeMenu, ItemsSource = _treeRows };
        _treeList.SetResourceReference(ItemsControl.ItemTemplateSelectorProperty, "row-tree");
        _treeList.Activated += ActivateTreeRow;
        _treeList.RowKey = TreeKey;
        AutomationProperties.SetName(_treeList, "Playlists");

        _folderEmpty.Text = "Open a video to see the others in its folder.";
        _likedEmpty.Text = "Videos you like appear here.";
        _treeEmpty.Text = "No playlists yet. Make one with the … button under the video.";
        _folderHeader = Header();
        _folderHeader.SetResourceReference(HeightProperty, "title-row-h");

        // Upper half: the title row, then the folder list as a dense block (DESIGN.md 2.19): as tall as its rows, up to the room it has.
        _folderPanel = new Border { Child = Body(_folderList, _folderEmpty), VerticalAlignment = VerticalAlignment.Top, CornerRadius = Metrics.RadiusLg };
        _folderPanel.SetResourceReference(Border.BackgroundProperty, "block");
        Surface.SetOn(_folderPanel, SurfaceKind.Block);
        ClipToCorners(_folderPanel);
        var upper = new Grid();
        upper.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        upper.RowDefinitions.Add(new RowDefinition());
        upper.Children.Add(_folderHeader);
        Grid.SetRow(_folderPanel, 1);
        upper.Children.Add(_folderPanel);

        // Lower half: the tabs stand on the list of the chosen one.
        _tabs.AddTab("Liked", Body(_likedList, _likedEmpty));
        _tabs.AddTab("Playlists", Body(_treeList, _treeEmpty));
        _tabs.Pane.VerticalAlignment = VerticalAlignment.Top;
        ClipToCorners(_tabs.Pane);
        _tabs.SelectionChanged += (_, _) =>
        {
            ClipNow(_tabs.Pane);
            TabChosen?.Invoke(this, EventArgs.Empty);
        };
        Grid.SetRow(_tabs, 2);

        // Between the halves: 16 to grab, with a small grip in the middle.
        var grip = new Border { Width = 32, Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        grip.SetResourceReference(Border.BackgroundProperty, "separator");
        var splitter = Grab(Cursors.SizeNS);
        splitter.DragDelta += (_, e) => DragSplit(e.VerticalChange);
        splitter.DragCompleted += (_, _) => LayoutChosen?.Invoke(this, EventArgs.Empty);
        splitter.MouseDoubleClick += (_, _) =>
        {
            SplitRatio = 0.5;
            LayoutChosen?.Invoke(this, EventArgs.Empty);
        };
        var gap = new Grid { Children = { splitter, grip } };
        Grid.SetRow(gap, 1);

        var halves = new Grid { Margin = new Thickness(Inset) };
        halves.RowDefinitions.Add(_upper);
        halves.RowDefinitions.Add(new RowDefinition { Height = new GridLength(SplitGap) });
        halves.RowDefinitions.Add(_lower);
        halves.Children.Add(upper);
        halves.Children.Add(gap);
        halves.Children.Add(_tabs);

        var edge = new Border { Width = 1, HorizontalAlignment = HorizontalAlignment.Right };
        edge.SetResourceReference(Border.BackgroundProperty, "separator");
        var body = new Border { Child = halves };
        body.SetResourceReference(Border.BackgroundProperty, "bg");
        // The grab zone lies inside the side menu: the video window beside it would swallow the mouse.
        var widthGrip = Grab(Cursors.SizeWE);
        widthGrip.Width = GripWidth;
        widthGrip.HorizontalAlignment = HorizontalAlignment.Right;
        widthGrip.DragDelta += (_, e) => DragWidth(e.HorizontalChange);
        widthGrip.DragCompleted += (_, _) => LayoutChosen?.Invoke(this, EventArgs.Empty);
        widthGrip.MouseDoubleClick += (_, _) =>
        {
            ChooseWidth(Metrics.SideMenuWidth);
            LayoutChosen?.Invoke(this, EventArgs.Empty);
        };
        WidthGrip = widthGrip;
        Splitter = splitter;

        var root = new Grid { Children = { body, edge, widthGrip } };
        root.SetResourceReference(StyleProperty, "surface");
        Content = root;
        Width = _menuWidth;
        SplitRatio = 0.5;
        ShowCounts();

        Loaded += (_, _) =>
        {
            _window = Window.GetWindow(this);
            if (_window != null) _window.Activated += OnWindowActivated;
        };
        Unloaded += (_, _) =>
        {
            if (_window != null) _window.Activated -= OnWindowActivated;
        };
    }

    /// <summary>The user wants to open this file from this list. Not raised for the file that is open already.</summary>
    public event EventHandler<OpenRequest>? OpenRequested;
    /// <summary>The user clicked the open video in another list than the one being played: play on from that list.</summary>
    public event EventHandler<PlaySource>? PlaySourceChosen;
    /// <summary>Show this notice ("Removed from Liked", "Playlist deleted" … with Undo).</summary>
    public event EventHandler<Notice>? NoticeRequested;
    /// <summary>The user is dragging the width edge: MenuWidth has changed.</summary>
    public event EventHandler? MenuWidthChanged;
    /// <summary>The user finished changing width or split: store MenuWidth and SplitRatio.</summary>
    public event EventHandler? LayoutChosen;
    /// <summary>The user chose the other tab: store Tab (AppSettings.SideMenuTab).</summary>
    public event EventHandler? TabChosen;
    /// <summary>The user opened or closed a playlist: OpenPlaylists has changed.</summary>
    public event EventHandler? OpenPlaylistsChanged;

    /// <summary>Show in File Explorer.</summary>
    public Action<string> ShowInExplorer { get; set; } = WindowsShell.ShowFile;
    /// <summary>The file dialog of Locate…: gets the folder to start in, returns the chosen file or null.</summary>
    public Func<string?, string?> ChooseVideo { get; set; } = WindowsShell.ChooseVideo;

    /// <summary>240 to 480, and at most MaxMenuWidth.</summary>
    public double MenuWidth
    {
        get => _menuWidth;
        set
        {
            _chosenWidth = Math.Clamp(value, Metrics.SideMenuMinWidth, Metrics.SideMenuMaxWidth);
            ApplyWidth();
        }
    }

    /// <summary>What the pane's minimum width leaves for the menu; the dragged width stops there.</summary>
    public double MaxMenuWidth
    {
        get => _maxWidth;
        set
        {
            _maxWidth = Math.Clamp(value, Metrics.SideMenuMinWidth, Metrics.SideMenuMaxWidth);
            ApplyWidth();
        }
    }

    /// <summary>
    /// The rules for narrow windows (DESIGN.md 3.10), for a window this wide: the pane keeps its 624 by shrinking the
    /// side menu down to 240 (it gets its chosen width back when there is room again); below 864 there is no room for
    /// it at all, and it returns at 904. Returns whether it fits: hide it and disable its button while it does not.
    /// </summary>
    public bool FitWindow(double windowWidth)
    {
        if (windowWidth < HideBelowWindowWidth) _fits = false;
        else if (windowWidth >= ReturnAtWindowWidth) _fits = true;
        MaxMenuWidth = windowWidth - Metrics.PaneMinWidth;
        return _fits;
    }

    /// <summary>The folder list's share of the height, 0 to 1. Each half stays at least 120 high.</summary>
    public double SplitRatio
    {
        get => _split;
        set
        {
            _split = Math.Clamp(value, 0, 1);
            _upper.Height = new GridLength(_split, GridUnitType.Star);
            _lower.Height = new GridLength(1 - _split, GridUnitType.Star);
        }
    }

    /// <summary>The tab that is shown. Setting it raises no event.</summary>
    public SideMenuTab Tab
    {
        get => _tabs.SelectedIndex == 1 ? SideMenuTab.Playlists : SideMenuTab.Liked;
        set
        {
            _tabs.SelectedIndex = value == SideMenuTab.Playlists ? 1 : 0;
            ClipNow(_tabs.Pane);
        }
    }

    public VideoListBox FolderList => _folderList;
    public VideoListBox LikedList => _likedList;
    /// <summary>The playlists tree: playlists, and under the open ones their videos.</summary>
    public VideoListBox PlaylistsList => _treeList;
    /// <summary>The strip with the two tabs: one stop for the Tab key.</summary>
    public Tabs TabStrip => _tabs;

    internal Thumb WidthGrip { get; }
    internal Thumb Splitter { get; }
    internal IReadOnlyList<RowModel> FolderRows => _folderRows;
    internal IReadOnlyList<RowModel> LikedRows => _likedRows;
    internal IReadOnlyList<RowModel> TreeRows => _treeRows;
    internal string FolderCountText => _folderCount.Visibility == Visibility.Visible ? _folderCount.Text : "";
    internal string? HeaderTip => Tip.GetText(_folderHeader);
    internal bool ShowsFolderHint => _folderEmpty.Visibility == Visibility.Visible;
    internal bool ShowsLikedHint => _likedEmpty.Visibility == Visibility.Visible;
    internal bool ShowsPlaylistsHint => _treeEmpty.Visibility == Visibility.Visible;
    internal double UpperHeight => _upper.ActualHeight;
    internal double LowerHeight => _lower.ActualHeight;
    internal Border FolderPanel => _folderPanel;

    private void ShowCounts()
    {
        int count = _folderRows.Count;
        _folderCount.Text = count.ToString();
        _folderCount.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
        ShowHint(_folderList, _folderEmpty, _shownOpen is null && count == 0);
        _folderPanel.Visibility = count == 0 && _shownOpen != null ? Visibility.Collapsed : Visibility.Visible; // nothing to show: no empty block
        ShowHint(_likedList, _likedEmpty, _likedRows.Count == 0);
        ShowHint(_treeList, _treeEmpty, _treeRows.Count == 0);
    }

    /// <summary>An empty list shows a text inside the panel instead of rows.</summary>
    private static void ShowHint(VideoListBox list, TextBlock hint, bool empty)
    {
        hint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        list.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
    }

    internal void DragSplit(double change)
    {
        double total = _upper.ActualHeight + _lower.ActualHeight;
        if (total <= 2 * Metrics.HalfMinHeight) return;
        SplitRatio = Math.Clamp(_upper.ActualHeight + change, Metrics.HalfMinHeight, total - Metrics.HalfMinHeight) / total;
    }

    internal void DragWidth(double change) => ChooseWidth(_menuWidth + change);

    private void ChooseWidth(double width)
    {
        double before = _menuWidth;
        MenuWidth = Math.Min(Math.Round(width), _maxWidth); // what was dragged is the choice, not what the room cut it to
        if (_menuWidth != before) MenuWidthChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyWidth()
    {
        _menuWidth = Math.Min(_chosenWidth, _maxWidth);
        Width = _menuWidth;
    }

    private static Grid Body(VideoListBox list, TextBlock empty)
    {
        empty.SetResourceReference(StyleProperty, "note");
        empty.SetResourceReference(TextBlock.ForegroundProperty, "text-muted");
        empty.TextWrapping = TextWrapping.Wrap;
        empty.Margin = new Thickness(Metrics.Space4, Metrics.Space3, Metrics.Space4, Metrics.Space3);
        list.Margin = new Thickness(0, Metrics.Space2, 0, Metrics.Space2); // the rows keep clear of the panel's upper and lower edge
        return new Grid { Children = { list, empty } };
    }

    /// <summary>Title row, 28 high: the title 16 in from the panel's left edge; at the right, 16 in, the number of videos.</summary>
    private Border Header()
    {
        _folderTitle.SetResourceReference(StyleProperty, "section");
        _folderCount.SetResourceReference(StyleProperty, "caption");
        foreach (var text in new[] { _folderTitle, _folderCount })
        {
            text.SetResourceReference(TextBlock.ForegroundProperty, "text-muted");
            text.VerticalAlignment = VerticalAlignment.Center;
        }
        _folderCount.HorizontalAlignment = HorizontalAlignment.Right;
        var header = new Border { Padding = new Thickness(Metrics.Space4, 0, Metrics.Space4, 0), Child = new Grid { Children = { _folderTitle, _folderCount } }, Background = Brushes.Transparent };
        Tip.SetBelow(header, true);
        return header;
    }

    /// <summary>A panel keeps its rounded corners while its rows scroll inside it.</summary>
    private static void ClipToCorners(Border panel) => panel.SizeChanged += (_, _) => ClipNow(panel);

    private static void ClipNow(Border panel)
    {
        var (size, r) = (panel.RenderSize, panel.CornerRadius);
        var shape = new StreamGeometry();
        using (var c = shape.Open())
        {
            c.BeginFigure(new Point(r.TopLeft, 0), isFilled: true, isClosed: true);
            c.LineTo(new Point(size.Width - r.TopRight, 0), false, false);
            c.ArcTo(new Point(size.Width, r.TopRight), new Size(r.TopRight, r.TopRight), 0, false, SweepDirection.Clockwise, false, false);
            c.LineTo(new Point(size.Width, size.Height - r.BottomRight), false, false);
            c.ArcTo(new Point(size.Width - r.BottomRight, size.Height), new Size(r.BottomRight, r.BottomRight), 0, false, SweepDirection.Clockwise, false, false);
            c.LineTo(new Point(r.BottomLeft, size.Height), false, false);
            c.ArcTo(new Point(0, size.Height - r.BottomLeft), new Size(r.BottomLeft, r.BottomLeft), 0, false, SweepDirection.Clockwise, false, false);
            c.LineTo(new Point(0, r.TopLeft), false, false);
            c.ArcTo(new Point(r.TopLeft, 0), new Size(r.TopLeft, r.TopLeft), 0, false, SweepDirection.Clockwise, false, false);
        }
        shape.Freeze();
        panel.Clip = shape;
    }

    private static Thumb Grab(Cursor cursor)
    {
        var thumb = new Thumb { Cursor = cursor };
        thumb.SetResourceReference(StyleProperty, "grab");
        return thumb;
    }
}
