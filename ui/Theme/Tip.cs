using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>Tooltips with the action's current key: set Tip.Text and, if there is one, Tip.Action.</summary>
public static class Tip
{
    public static readonly DependencyProperty TextProperty =
        DependencyProperty.RegisterAttached("Text", typeof(string), typeof(Tip), new PropertyMetadata(null, OnChanged));
    public static readonly DependencyProperty ActionProperty =
        DependencyProperty.RegisterAttached("Action", typeof(PlayerAction?), typeof(Tip), new PropertyMetadata(null));
    /// <summary>Below the control instead of above it.</summary>
    public static readonly DependencyProperty BelowProperty =
        DependencyProperty.RegisterAttached("Below", typeof(bool), typeof(Tip), new PropertyMetadata(false));

    private static readonly DispatcherTimer FocusTimer = new();
    private static ToolTip? _open;
    private static FrameworkElement? _focused;
    private static long _closedAt = -1000;

    static Tip()
    {
        // Any key press or click hides a tooltip. Keys that arrive at the video window go through CloseOpen instead.
        EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewKeyDownEvent, new KeyEventHandler((_, _) => CloseOpen()));
        EventManager.RegisterClassHandler(typeof(Window), UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler((_, _) => CloseOpen()));
        FocusTimer.Tick += (_, _) =>
        {
            FocusTimer.Stop();
            if (_focused is { IsKeyboardFocused: true } element && !Motion.StepKeyHeld) Show(element); // its window must not cost a step
        };
    }

    /// <summary>Where tooltips look up the current keys. Set once at start.</summary>
    public static KeyBindings? Keys { get; set; }

    public static string? GetText(DependencyObject d) => (string?)d.GetValue(TextProperty);
    public static void SetText(DependencyObject d, string? value) => d.SetValue(TextProperty, value);
    public static PlayerAction? GetAction(DependencyObject d) => (PlayerAction?)d.GetValue(ActionProperty);
    public static void SetAction(DependencyObject d, PlayerAction? value) => d.SetValue(ActionProperty, value);
    public static bool GetBelow(DependencyObject d) => (bool)d.GetValue(BelowProperty);
    public static void SetBelow(DependencyObject d, bool value) => d.SetValue(BelowProperty, value);

    /// <summary>Hides the tooltip that is showing, if any. Call when a step key goes down.</summary>
    public static void CloseOpen()
    {
        FocusTimer.Stop(); // and none on its way opens
        if (_open != null) _open.IsOpen = false;
    }

    /// <summary>Shows an element's tooltip at once, e.g. while dragging the volume.</summary>
    internal static void Show(FrameworkElement element)
    {
        if (element.ToolTip is not ToolTip tip || tip.IsOpen) return;
        tip.Content = Content(element);
        tip.PlacementTarget = element;
        tip.IsOpen = true;
    }

    /// <summary>What the tooltip of an element shows now.</summary>
    internal static FrameworkElement Content(DependencyObject element)
    {
        var text = new TextBlock { Text = GetText(element), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = 600 };
        text.SetResourceReference(FrameworkElement.StyleProperty, "note");
        text.SetResourceReference(TextBlock.ForegroundProperty, "text");
        var line = new StackPanel { Orientation = Orientation.Horizontal, Children = { text } };
        if (GetAction(element) is { } action && Keys?.Caps(action) is { Count: > 0 } caps)
            line.Children.Add(new KeyCaps { Caps = caps, Margin = new Thickness(8, 0, 0, 0) });
        return line;
    }

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var element = (FrameworkElement)d;
        if (e.NewValue is not string { Length: > 0 })
        {
            element.ToolTip = null;
            return;
        }
        if (element.ToolTip is ToolTip existing)
        {
            if (existing.IsOpen) existing.Content = Content(element);
            return;
        }
        var tip = new ToolTip { Placement = PlacementMode.Custom, CustomPopupPlacementCallback = (popup, target, _) => Place(element, popup, target) };
        tip.Opened += (_, _) =>
        {
            _open = tip;
            Motion.FadeIn(tip);
        };
        tip.Closed += (_, _) =>
        {
            if (_open == tip) _open = null;
            _closedAt = Environment.TickCount64;
        };
        element.IsKeyboardFocusedChanged += (_, _) => OnFocusChanged(element);
        element.ToolTipOpening += (_, _) => tip.Content = Content(element); // built only when needed, with the current key
        element.ToolTip = tip;
        ToolTipService.SetInitialShowDelay(element, 600);
        ToolTipService.SetBetweenShowDelay(element, 300);
        ToolTipService.SetShowDuration(element, int.MaxValue);
        ToolTipService.SetShowOnDisabled(element, true);
        ToolTipService.SetShowsToolTipOnKeyboardFocus(element, false);
    }

    /// <summary>
    /// The ring landed on a control: its tooltip shows after the same 600 ms as under the pointer, or at once when
    /// another one was showing a moment ago. It goes when the focus leaves. Not after a click: then there is no ring.
    /// </summary>
    private static void OnFocusChanged(FrameworkElement element)
    {
        FocusTimer.Stop();
        if (!element.IsKeyboardFocused)
        {
            if (_focused != element) return;
            _focused = null;
            if (element.ToolTip is ToolTip { IsOpen: true } tip) tip.IsOpen = false;
            return;
        }
        if (InputManager.Current.MostRecentInputDevice is not KeyboardDevice) return;
        _focused = element;
        bool soon = _open != null || Environment.TickCount64 - _closedAt < ToolTipService.GetBetweenShowDelay(element);
        FocusTimer.Interval = TimeSpan.FromMilliseconds(soon ? 0 : ToolTipService.GetInitialShowDelay(element));
        FocusTimer.Start();
    }

    /// <summary>Centred, 6 away. Sizes are in device pixels and include the room for the shadow.</summary>
    internal static CustomPopupPlacement[] Place(FrameworkElement element, Size popup, Size target)
    {
        double scale = VisualTreeHelper.GetDpi(element).DpiScaleX;
        double x = (target.Width - popup.Width) / 2;
        var above = new Point(x, -popup.Height + (Metrics.ShadowRoom.Bottom - 6) * scale);
        var below = new Point(x, target.Height + (6 - Metrics.ShadowRoom.Top) * scale);
        var first = new CustomPopupPlacement(GetBelow(element) ? below : above, PopupPrimaryAxis.Horizontal);
        var second = new CustomPopupPlacement(GetBelow(element) ? above : below, PopupPrimaryAxis.Horizontal);
        return [first, second];
    }
}
