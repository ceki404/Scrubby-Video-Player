using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace FramePlayer.Ui;

/// <summary>
/// Shows the "…" menu as a pop-up window above the More button (DESIGN.md 5.1), so it may lie over the video: its
/// right edge at the button's right edge, its bottom edge 8 above the bar's top edge. It closes by itself on a click
/// anywhere else in the window, when the window loses the focus, moves or changes size, on Esc, on "Set up tags…"
/// and when another video opens. Two things only the window sees, and it calls Close for them: a step key, and a
/// click on the video (which is a window of its own that takes its mouse clicks itself).
/// </summary>
public sealed class MorePopup
{
    private const double Gap = Metrics.Space2;

    private readonly Popup _popup;
    private FrameworkElement? _button, _bar;
    private Window? _window;

    public MorePopup(MoreMenu menu)
    {
        Menu = menu;
        _popup = new Popup { AllowsTransparency = true, StaysOpen = true, Placement = PlacementMode.Custom, Child = menu, CustomPopupPlacementCallback = Place };
        _popup.Opened += (_, _) => Motion.FadeIn(menu);
        menu.CloseRequested += (_, _) => Close();
    }

    /// <summary>The menu is showing: hand it the keys (MoreMenu.HandleKey) and keep the More button pressed.</summary>
    public event EventHandler? Opened;
    /// <summary>The menu went away, whatever closed it. After a menu opened with the keyboard the More button has the focus again; otherwise put the focus back on the video.</summary>
    public event EventHandler? Closed;

    public MoreMenu Menu { get; }
    public bool IsOpen => _popup.IsOpen;
    /// <summary>The open menu was opened with Enter on the More button: closing puts the ring back there.</summary>
    public bool OpenedByKeyboard { get; private set; }

    /// <summary>What a click on the More button does: opens the menu, or closes it when it is open.</summary>
    /// <param name="button">The More button.</param>
    /// <param name="bar">The controls bar: the menu stands 8 above its top edge.</param>
    /// <param name="maxHeight">The video area's height − 16.</param>
    /// <param name="byKeyboard">Enter with the ring on the button, not a mouse click.</param>
    public void Toggle(FrameworkElement button, FrameworkElement bar, double maxHeight, bool byKeyboard = false)
    {
        if (IsOpen) Close(); else Open(button, bar, maxHeight, byKeyboard);
    }

    /// <summary>Opens the menu. Nothing with no video open (MoreMenu.VideoPath).</summary>
    public void Open(FrameworkElement button, FrameworkElement bar, double maxHeight, bool byKeyboard = false)
    {
        if (IsOpen || Menu.VideoPath is null) return;
        (_button, _bar, OpenedByKeyboard) = (button, bar, byKeyboard);
        Menu.MaxPanelHeight = maxHeight;
        Menu.Reset();
        _popup.PlacementTarget = button;
        _popup.IsOpen = true;
        Watch(Window.GetWindow(button));
        Opened?.Invoke(this, EventArgs.Empty);
    }

    public void Close()
    {
        if (!IsOpen) return;
        Watch(null);
        _popup.IsOpen = false;
        Menu.Reset();
        if (OpenedByKeyboard && _button is { IsVisible: true, IsEnabled: true }) _button.Focus();
        Closed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>While the menu is open: what happens to the window it belongs to.</summary>
    private void Watch(Window? window)
    {
        if (_window != null)
        {
            _window.PreviewMouseDown -= OnWindowMouseDown;
            _window.Deactivated -= OnWindowChanged;
            _window.LocationChanged -= OnWindowChanged;
            _window.SizeChanged -= OnWindowResized;
        }
        _window = window;
        if (window is null) return;
        window.PreviewMouseDown += OnWindowMouseDown;
        window.Deactivated += OnWindowChanged;
        window.LocationChanged += OnWindowChanged;
        window.SizeChanged += OnWindowResized;
    }

    private void OnWindowMouseDown(object sender, MouseButtonEventArgs e)
    {
        // The More button closes it itself (Toggle): closed here, its click would open it again.
        for (var at = e.OriginalSource as DependencyObject; at != null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
            if (at == _button) return;
        Close();
    }

    private void OnWindowChanged(object? sender, EventArgs e) => Close();
    private void OnWindowResized(object sender, SizeChangedEventArgs e) => Close();

    /// <summary>In device pixels from the button's top-left corner; the frame's transparent shadow room does not count.</summary>
    private CustomPopupPlacement[] Place(Size popup, Size target, Point offset)
    {
        double scale = _button is null ? 1 : VisualTreeHelper.GetDpi(_button).DpiScaleX;
        double barTop = _button != null && _bar != null && _bar.IsAncestorOf(_button) ? -_button.TransformToAncestor(_bar).Transform(new Point()).Y * scale : 0; // in the bar's units: the button may be scaled
        var above = new Point(target.Width - popup.Width + Metrics.ShadowRoom.Right * scale, barTop - Gap * scale - popup.Height + Metrics.ShadowRoom.Bottom * scale);
        return [new CustomPopupPlacement(above, PopupPrimaryAxis.Horizontal)];
    }
}
