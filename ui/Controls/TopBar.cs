using System.Windows;
using System.Windows.Controls;
using System.Windows.Shell;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>
/// The top bar (DESIGN.md 3.2), Metrics.TopBarHeight high, over the full window width. Left, from x = 8 and 4 apart:
/// Side menu, Settings, Open; they never move. Then the title slot, which ends 12 before the caption buttons: the file
/// name, or a notice in its place. The bar paints "bg" up to the caption buttons: Windows draws those on the unpainted
/// window.
/// </summary>
public sealed class TopBar : UserControl
{
    private const double Edge = 8, ButtonGap = 4, SlotGap = 12;

    private readonly Border _background = new();
    private readonly EllipsisText _title = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Grid _slot = new();
    private double _captionWidth = Metrics.CaptionButtonsWidth;
    private string? _fileName, _opening;
    private bool _sideMenuAvailable = true;

    public TopBar()
    {
        Focusable = false;
        Height = Metrics.TopBarHeight;
        SideMenuButton = new IconButton { Icon = "side-menu" };
        SettingsButton = new IconButton { Icon = "settings", Label = "Settings", Action = PlayerAction.Settings, Margin = new Thickness(ButtonGap, 0, 0, 0) };
        OpenButton = new IconButton { Icon = "open", Label = "Open video", Action = PlayerAction.Open, Margin = new Thickness(ButtonGap, 0, 0, 0) };
        var left = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(Edge, 0, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
        foreach (var button in new[] { SideMenuButton, SettingsButton, OpenButton })
        {
            Tip.SetBelow(button, true);
            WindowChrome.SetIsHitTestVisibleInChrome(button, true);
            left.Children.Add(button);
        }
        WindowChrome.SetIsHitTestVisibleInChrome(Notices, true); // otherwise Windows takes the mouse, and hovering would not pause it
        SideMenuButton.Click += (_, _) => SideMenuClicked?.Invoke(this, EventArgs.Empty);
        SettingsButton.Click += (_, _) => SettingsClicked?.Invoke(this, EventArgs.Empty);
        OpenButton.Click += (_, _) => OpenClicked?.Invoke(this, EventArgs.Empty);

        _title.SetResourceReference(StyleProperty, "body-strong");
        Tip.SetBelow(_title, true);
        Notices.VerticalAlignment = VerticalAlignment.Center;
        Notices.CurrentChanged += (_, _) => ShowTitle();
        Notices.Hidden += (_, _) => ShowTitle();
        _slot.Children.Add(_title);
        _slot.Children.Add(Notices);
        _background.SetResourceReference(Border.BackgroundProperty, "bg");

        var root = new Grid { Children = { _background, left, _slot } };
        root.SetResourceReference(StyleProperty, "surface");
        Content = root;
        ShowTitle();
        ShowSideMenuButton();
        Place();
    }

    public event EventHandler? SideMenuClicked, SettingsClicked, OpenClicked;

    public IconButton SideMenuButton { get; }
    public IconButton SettingsButton { get; }
    public IconButton OpenButton { get; }

    /// <summary>The title slot's notices. While one is shown it replaces the file name.</summary>
    public NoticeView Notices { get; } = new();

    /// <summary>File name with extension; null shows "Scrubby".</summary>
    public string? FileName { get => _fileName; set { _fileName = value; ShowTitle(); } }

    /// <summary>The name of a video that takes over 2 s to open: the slot says "Opening 4K120HDR.MOV…". Null = nothing is opening.</summary>
    public string? OpeningName { get => _opening; set { _opening = value; ShowTitle(); } }

    /// <summary>Text for the taskbar and Alt+Tab.</summary>
    public string WindowTitle => _fileName is null ? AppInfo.Name : $"{_fileName} – {AppInfo.Name}";

    /// <summary>Width that Windows reports for its caption buttons; the title slot ends 12 before them.</summary>
    public double CaptionButtonsWidth { get => _captionWidth; set { _captionWidth = value; Place(); } }

    /// <summary>False while the window is too narrow for the side menu: its button is disabled and says why.</summary>
    public bool SideMenuAvailable { get => _sideMenuAvailable; set { _sideMenuAvailable = value; ShowSideMenuButton(); } }

    internal EllipsisText TitleElement => _title;
    internal FrameworkElement TitleSlot => _slot;

    private void ShowSideMenuButton()
    {
        SideMenuButton.IsEnabled = _sideMenuAvailable;
        SideMenuButton.Action = _sideMenuAvailable ? PlayerAction.SideMenu : null;
        SideMenuButton.Label = _sideMenuAvailable ? "Side menu" : "Widen the window to show the side menu";
    }

    private void ShowTitle()
    {
        _title.Text = _opening != null ? $"Opening {_opening}…" : _fileName ?? AppInfo.Name;
        _title.Visibility = Notices.Visibility == Visibility.Visible ? Visibility.Hidden : Visibility.Visible;
    }

    private void Place()
    {
        _background.Margin = new Thickness(0, 0, _captionWidth, 0);
        double buttons = Edge + 3 * Metrics.IconButton + 2 * ButtonGap;
        _slot.Margin = new Thickness(buttons + SlotGap, 0, _captionWidth + SlotGap, 0);
    }
}
