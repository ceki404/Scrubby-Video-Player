using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace FramePlayer.Ui;

/// <summary>One choice of a drop-down.</summary>
/// <param name="Value">Whatever the owner wants back from SelectedValue.</param>
public sealed record DropDownItem(string Text, object? Value = null);

/// <summary>
/// A choice of a few fixed values (DESIGN.md 2.10). It is a row of a block: Title at the left, the current value in
/// "text-muted" and a small chevron at the right, and the whole row is the control. It opens a list under the row,
/// the current value ticked. Keyboard: Enter, Space or Alt+Down opens; Up and Down move; Enter chooses; Esc closes
/// without change. With the list closed, Up and Down do nothing. The keyboard focus stays on the row throughout.
/// </summary>
public sealed class DropDown : Row
{
    private const int MostRows = 8;

    private readonly StackPanel _list = new() { MinWidth = Metrics.DropDownMinWidth };
    private readonly ThinScrollViewer _scroll;
    private readonly PopupFrame _frame;
    private readonly Popup _popup;
    private IReadOnlyList<DropDownItem> _items = [];
    private int _selected = -1, _highlighted = -1;
    private Window? _window;

    public DropDown()
    {
        ChevronElement.Kind = "chevron-down";
        ShowsChevron = true;
        IsClickable = true;
        _scroll = new ThinScrollViewer { Content = _list };
        _frame = new PopupFrame { Padding = new Thickness(0, Metrics.MenuPadding, 0, Metrics.MenuPadding), Content = _scroll };
        _popup = new Popup { AllowsTransparency = true, StaysOpen = true, PlacementTarget = this, Placement = PlacementMode.Custom, Child = _frame };
        _popup.CustomPopupPlacementCallback = Place;
        _popup.Opened += (_, _) => Motion.FadeIn(_frame);
        AddLogicalChild(_popup); // so the list has the colours of where the row stands
        // Being its logical child, the list also passes its mouse events on to this row, which would take the mouse
        // for itself on a press; the release then never reached the choice under the pointer.
        _frame.MouseLeftButtonDown += (_, e) => e.Handled = true;
        _frame.MouseLeftButtonUp += (_, e) => e.Handled = true;
        Unloaded += (_, _) => IsOpen = false;
        IsKeyboardFocusedChanged += (_, _) =>
        {
            if (!IsKeyboardFocused) IsOpen = false;
        };
    }

    /// <summary>The user chose another item; SelectedIndex has its place. Not raised when the selection is set by code.</summary>
    public event EventHandler? SelectionChanged;

    public IReadOnlyList<DropDownItem> Items
    {
        get => _items;
        set
        {
            IsOpen = false;
            _items = value;
            _selected = Math.Min(_selected, value.Count - 1);
            ShowSelected();
        }
    }

    /// <summary>-1 = nothing chosen.</summary>
    public int SelectedIndex
    {
        get => _selected;
        set
        {
            _selected = Math.Clamp(value, -1, _items.Count - 1);
            ShowSelected();
        }
    }

    public DropDownItem? SelectedItem => _selected < 0 ? null : _items[_selected];

    /// <summary>The Value of the chosen item. Setting it chooses the first item with an equal Value.</summary>
    public object? SelectedValue
    {
        get => SelectedItem?.Value;
        set
        {
            for (int i = 0; i < _items.Count; i++)
                if (Equals(_items[i].Value, value)) { SelectedIndex = i; return; }
            SelectedIndex = -1;
        }
    }

    public bool IsOpen
    {
        get => _popup.IsOpen;
        set
        {
            if (value == _popup.IsOpen || (value && (_items.Count == 0 || !IsEnabled))) return;
            if (value)
            {
                _scroll.MaxHeight = MostRows * (double)Theme.Resource("row-h-dense");
                FillList();
            }
            _popup.IsOpen = value;
            Watch(value);
            UIElementAutomationPeer.FromElement(this)?.RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty,
                value ? ExpandCollapseState.Collapsed : ExpandCollapseState.Expanded, value ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed);
        }
    }

    /// <summary>For the tests: the row under the keyboard or the pointer while open, and the list's rows.</summary>
    internal int HighlightedIndex => _highlighted;
    internal IEnumerable<ListRow> ListRows => _list.Children.OfType<ListRow>();
    internal FrameworkElement PopupContent => _frame;
    internal string ShownText => Value ?? "";

    protected override void OnClick()
    {
        base.OnClick();
        if (!IsOpen) Focus(); // the keys of the open list arrive here
        IsOpen = !IsOpen;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        bool alt = Keyboard.Modifiers == ModifierKeys.Alt;
        if (Keyboard.Modifiers != ModifierKeys.None && !(alt && key == Key.Down)) { base.OnKeyDown(e); return; }
        switch (key)
        {
            case Key.Down when alt && !IsOpen:
                OnClick();
                break;
            case Key.Escape when IsOpen:
                IsOpen = false;
                break;
            case Key.Enter or Key.Space when IsOpen:
                if (!e.IsRepeat) Choose(_highlighted);
                break;
            // Up and Down wrap, as in every menu.
            case Key.Down when IsOpen: Highlight((_highlighted + 1) % _items.Count, scroll: true); break;
            case Key.Up when IsOpen: Highlight((_highlighted + _items.Count - 1) % _items.Count, scroll: true); break;
            case Key.Home when IsOpen: Highlight(0, scroll: true); break;
            case Key.End when IsOpen: Highlight(_items.Count - 1, scroll: true); break;
            case Key.Down or Key.Up:
                break; // closed: nothing
            default:
                base.OnKeyDown(e); // Space and Enter open, as a click
                return;
        }
        e.Handled = true;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (IsOpen && e.Key == Key.Space) { e.Handled = true; return; } // it chose on its way down
        base.OnKeyUp(e);
    }

    private void Choose(int index)
    {
        IsOpen = false;
        if (index < 0 || index == _selected) return;
        SelectedIndex = index;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Highlight(int index, bool scroll)
    {
        _highlighted = index;
        foreach (var row in ListRows)
        {
            row.IsHighlighted = row.Index == index;
            if (scroll && row.IsHighlighted) row.BringIntoView();
        }
    }

    private void ShowSelected() => Value = SelectedItem?.Text;

    private void FillList()
    {
        _list.Children.Clear();
        for (int i = 0; i < _items.Count; i++)
        {
            var row = new ListRow(_items[i], i, i == _selected);
            row.MouseEnter += (_, _) => Highlight(row.Index, scroll: false);
            row.MouseLeftButtonUp += (_, _) => Choose(row.Index);
            _list.Children.Add(row);
        }
        Highlight(Math.Max(_selected, 0), scroll: false);
        Dispatcher.BeginInvoke(() => ListRows.FirstOrDefault(r => r.IsHighlighted)?.BringIntoView());
    }

    /// <summary>A click anywhere else, or the window going away, closes the list.</summary>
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

    /// <summary>Under the row, right edges in line; above when there is no room. Sizes are in device pixels.</summary>
    internal CustomPopupPlacement[] Place(Size popup, Size target, Point offset)
    {
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        double x = target.Width - popup.Width + Metrics.ShadowRoom.Right * scale;
        var below = new Point(x, target.Height - Metrics.ShadowRoom.Top * scale);
        var above = new Point(x, -popup.Height + Metrics.ShadowRoom.Bottom * scale);
        return [new CustomPopupPlacement(below, PopupPrimaryAxis.Horizontal), new CustomPopupPlacement(above, PopupPrimaryAxis.Horizontal)];
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>One row of the open list, as a menu item: the text, and a tick at the right when it is the current choice.</summary>
    internal sealed class ListRow : Grid
    {
        private readonly StateFill _back = new();

        public ListRow(DropDownItem item, int index, bool isCurrent)
        {
            Index = index;
            IsCurrent = isCurrent;
            SetResourceReference(HeightProperty, "row-h-dense");
            Background = Brushes.Transparent;
            var text = new TextBlock { Text = item.Text, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            text.SetResourceReference(StyleProperty, "body");
            var line = new DockPanel { Margin = new Thickness(Metrics.Space4, 0, Metrics.Space4, 0) };
            var tick = new Icon { Kind = "check", Margin = new Thickness(Metrics.Space3, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = isCurrent ? Visibility.Visible : Visibility.Hidden };
            DockPanel.SetDock(tick, Dock.Right);
            line.Children.Add(tick);
            line.Children.Add(text);
            Children.Add(_back);
            Children.Add(line);
        }

        public int Index { get; }
        public bool IsCurrent { get; }
        public bool IsHighlighted { get => _back.IsHot; set => _back.IsHot = value; }
        internal Brush? Shown => _back.Background;

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) => _back.IsDown = true;
        protected override void OnMouseLeave(MouseEventArgs e) => _back.IsDown = false;
    }

    private sealed class Peer(DropDown owner) : ButtonAutomationPeer(owner), IValueProvider, IExpandCollapseProvider
    {
        private DropDown Box => (DropDown)Owner;
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ComboBox;
        public override object? GetPattern(PatternInterface pattern) =>
            pattern is PatternInterface.Value or PatternInterface.ExpandCollapse ? this : base.GetPattern(pattern);
        public string Value => Box.ShownText;
        public bool IsReadOnly => true;
        public void SetValue(string value) => throw new InvalidOperationException();
        public ExpandCollapseState ExpandCollapseState => Box.IsOpen ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;
        public void Expand() => Box.IsOpen = true;
        public void Collapse() => Box.IsOpen = false;
    }
}
