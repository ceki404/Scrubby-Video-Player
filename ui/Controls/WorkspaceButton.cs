using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>
/// The workspace selector of the top bar: the active workspace's icon and name on a fill that takes a quiet tint of
/// the workspace's colour. A click opens the list of the workspaces as a menu.
/// </summary>
public sealed class WorkspaceButton : KitButton
{
    /// <summary>How much of a workspace's colour is laid over the button's fill. The one place where the tint is set; the text on it stays "text".</summary>
    public const double TintStrength = 0.3;

    private IReadOnlyList<Workspace> _items = [];
    private string _activeId = Workspace.DefaultId;
    private ContextMenu? _menu;
    private long _closedAt;
    private bool _closes;

    /// <summary>The user chose another workspace: its ID.</summary>
    public event EventHandler<string>? Chosen;

    public void Show(IReadOnlyList<Workspace> items, string activeId)
    {
        (_items, _activeId) = (items, activeId);
        if (items.FirstOrDefault(w => w.Id == activeId) is not { } active) return;
        Content = active.Name;
        Icon = IconOf(active);
        if (active.Colour is { } colour) SetResourceReference(BackgroundProperty, ColourOf(colour)); else ClearValue(BackgroundProperty);
        Tip.SetText(this, "Workspace: " + active.Name);
        AutomationProperties.SetName(this, "Workspace: " + active.Name);
    }

    /// <summary>The drawing of a workspace's icon; null when it has none.</summary>
    internal static string? IconOf(Workspace workspace) => workspace.Icon is { } icon ? KindOf(icon) : null;
    /// <summary>The drawings carry the names of the icons.</summary>
    internal static string KindOf(WorkspaceIcon icon) => icon.ToString().ToLowerInvariant();
    internal static string LabelOf(WorkspaceIcon icon) => icon == WorkspaceIcon.Pc ? "PC" : icon.ToString();
    private static string ColourOf(Accent colour) => "accent-" + colour.ToString().ToLowerInvariant();

    /// <summary>The menu: every workspace with its icon, a tick on the active one.</summary>
    internal ContextMenu MakeMenu() => Menus.Menu([.. _items.Select(workspace =>
    {
        var item = Menus.Tick(workspace.Name, workspace.Id == _activeId, _ => { if (workspace.Id != _activeId) Chosen?.Invoke(this, workspace.Id); }, staysOpen: false);
        if (IconOf(workspace) is { } kind)
        {
            var icon = new Icon { Kind = kind };
            icon.SetResourceReference(Ui.Icon.ForegroundProperty, workspace.Colour is { } colour ? ColourOf(colour) : "text-muted");
            item.Icon = icon;
        }
        return item;
    })]);

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        // A press outside a menu closes it: on the button itself the click would open it again.
        _closes = _menu != null || Environment.TickCount64 - _closedAt < 100;
    }

    protected override void OnClick()
    {
        base.OnClick();
        bool closes = _closes;
        _closes = false;
        if (closes || _menu != null) return;
        _menu = MakeMenu();
        _menu.PlacementTarget = this;
        _menu.Placement = PlacementMode.Bottom;
        // The frame's transparent shadow room must not count.
        (_menu.HorizontalOffset, _menu.VerticalOffset) = (-Metrics.ShadowRoom.Left, Metrics.Space1 - Metrics.ShadowRoom.Top);
        _menu.Closed += (_, _) => (_menu, _closedAt) = (null, Environment.TickCount64);
        _menu.IsOpen = true;
    }

    internal bool IsMenuOpen => _menu is { IsOpen: true };
}
