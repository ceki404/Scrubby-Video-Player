using System.Windows;
using System.Windows.Controls;

namespace FramePlayer.Ui;

/// <summary>
/// The parts of a pop-up menu (DESIGN.md 2.17). Put them into a ContextMenu's Items: Item (does something and closes),
/// Danger (the same in "danger"; last in the menu), Tick (a tick at the right, optionally a tag flag before the
/// text), Switch (a switch at the right; stays open), Title (a section title), Separator, Custom (any element, e.g.
/// a stepper; stays open). No icons in menus except tag flags and ticks.
/// </summary>
public static class Menus
{
    /// <summary>Set on a MenuItem by Switch: its template shows a switch instead of a tick.</summary>
    public static readonly DependencyProperty IsSwitchProperty =
        DependencyProperty.RegisterAttached("IsSwitch", typeof(bool), typeof(Menus), new PropertyMetadata(false));

    public static bool GetIsSwitch(DependencyObject d) => (bool)d.GetValue(IsSwitchProperty);
    public static void SetIsSwitch(DependencyObject d, bool value) => d.SetValue(IsSwitchProperty, value);

    /// <summary>A menu of the given parts.</summary>
    public static ContextMenu Menu(params Control[] items)
    {
        var menu = new ContextMenu();
        foreach (var item in items) menu.Items.Add(item);
        menu.Opened += (_, _) => Motion.FadeIn(menu);
        return menu;
    }

    public static MenuItem Item(string text, Action run)
    {
        var item = new MenuItem { Header = text };
        item.Click += (_, _) => run();
        return item;
    }

    /// <summary>An item in "danger": what removes. The last of its menu.</summary>
    public static MenuItem Danger(string text, Action run)
    {
        var item = Item(text, run);
        item.SetResourceReference(Control.ForegroundProperty, "danger");
        return item;
    }

    /// <summary>An item with a tick at the right while it is on. Read IsChecked; set it to change the tick by code.</summary>
    /// <param name="toggled">Called with the new state after the user clicked it.</param>
    /// <param name="staysOpen">False closes the menu on a click, like an ordinary item.</param>
    /// <param name="flag">One of Theme.TagColors: a tag flag before the text. Null = none.</param>
    public static MenuItem Tick(string text, bool isOn, Action<bool> toggled, bool staysOpen = true, string? flag = null)
    {
        var item = new MenuItem { Header = text, IsCheckable = true, IsChecked = isOn, StaysOpenOnClick = staysOpen };
        if (flag != null) item.Icon = new TagFlag { Color = flag, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        item.Click += (_, _) => toggled(item.IsChecked);
        return item;
    }

    /// <summary>An item with a switch at the right. The menu stays open.</summary>
    public static MenuItem Switch(string text, bool isOn, Action<bool> toggled)
    {
        var item = Tick(text, isOn, toggled);
        SetIsSwitch(item, true);
        return item;
    }

    /// <summary>A section title; the keyboard skips it.</summary>
    public static MenuTitle Title(string text) => new() { Text = text };

    public static Separator Separator() => new();

    /// <summary>Any element as a part of the menu. A click on it does not close the menu.</summary>
    public static MenuItem Custom(UIElement content)
    {
        var item = new MenuItem { Header = content };
        item.SetResourceReference(FrameworkElement.StyleProperty, "menu-custom");
        return item;
    }
}

/// <summary>A section title inside a menu. Make it with Menus.Title.</summary>
public sealed class MenuTitle : Separator
{
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(nameof(Text), typeof(string), typeof(MenuTitle), new PropertyMetadata(""));

    public MenuTitle() => SetResourceReference(StyleProperty, "menu-title");

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
}
