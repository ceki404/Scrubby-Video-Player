using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace FramePlayer.Ui;

/// <summary>
/// Tabs that look like browser tabs standing on the list panel below them (DESIGN.md 2.18): the chosen tab has the
/// panel's "block" fill and runs into it. The strip is one stop for the Tab key; Left and Right switch.
/// </summary>
public sealed class Tabs : DockPanel
{
    private readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal };
    private readonly Border _pane = new();
    private readonly List<UIElement?> _contents = [];
    private int _selected = -1;

    public Tabs()
    {
        _strip.SetResourceReference(HeightProperty, "tab-h");
        SetDock(_strip, Dock.Top);
        Children.Add(_strip);
        Children.Add(_pane);
        _pane.SetResourceReference(Border.BackgroundProperty, "block");
        Surface.SetOn(_pane, SurfaceKind.Block);
        KeyboardNavigation.SetDirectionalNavigation(_strip, KeyboardNavigationMode.None);
    }

    /// <summary>The user chose another tab; SelectedIndex has its place. Not raised when it is set by code.</summary>
    public event EventHandler? SelectionChanged;

    public int Count => _contents.Count;

    public int SelectedIndex
    {
        get => _selected;
        set
        {
            if (Count == 0) return;
            _selected = Math.Clamp(value, 0, Count - 1);
            ShowSelected();
        }
    }

    /// <summary>The pane below the tabs: for its Padding.</summary>
    public Border Pane => _pane;

    internal IReadOnlyList<KitButton> TabButtons => [.. _strip.Children.OfType<KitButton>()];

    /// <summary>Adds a tab at the right. The first one added is chosen.</summary>
    /// <param name="content">What the pane shows while this tab is chosen.</param>
    public void AddTab(string title, UIElement? content)
    {
        int index = Count;
        var button = new KitButton { Content = title };
        button.SetResourceReference(StyleProperty, "tab");
        button.Click += (_, _) => Choose(index);
        button.PreviewKeyDown += (_, e) => OnTabKey(index, e);
        _strip.Children.Add(button);
        _contents.Add(content);
        if (_selected < 0) _selected = 0;
        ShowSelected();
    }

    private void Choose(int index)
    {
        if (index == _selected || index < 0 || index >= Count) return;
        SelectedIndex = index;
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    private void OnTabKey(int index, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        int target = e.Key switch { Key.Left => index - 1, Key.Right => index + 1, Key.Home => 0, Key.End => Count - 1, _ => -1 };
        if (e.Key is not (Key.Left or Key.Right or Key.Home or Key.End)) return;
        e.Handled = true;
        if (target < 0 || target >= Count) return;
        Choose(target);
        TabButtons[target].Focus();
    }

    private void ShowSelected()
    {
        var buttons = TabButtons;
        for (int i = 0; i < buttons.Count; i++)
        {
            bool chosen = i == _selected;
            var button = buttons[i];
            if (chosen)
            {
                button.SetResourceReference(Control.BackgroundProperty, "block");
                button.SetResourceReference(Control.ForegroundProperty, "text");
            }
            else
            {
                button.ClearValue(Control.BackgroundProperty);
                button.ClearValue(Control.ForegroundProperty);
            }
            button.IsTabStop = chosen;
            AutomationProperties.SetItemStatus(button, chosen ? "Selected" : "");
        }
        _pane.Child = _selected < 0 ? null : _contents[_selected];
        // The pane's corner below the chosen tab is square, so the two read as one shape.
        double r = Metrics.RadiusLg.TopLeft;
        _pane.CornerRadius = new CornerRadius(_selected == 0 ? 0 : r, r, r, r);
    }
}
