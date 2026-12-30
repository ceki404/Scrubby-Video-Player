using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>
/// Workspaces: the page one level under Saving. At the left the workspaces and "Add workspace" (List, placed by the
/// window); this view is the chosen one: name, icon, colour, folders. Every change is stored at once.
/// </summary>
internal sealed class WorkspacesPage : SectionView
{
    public const string PageTitle = "Workspaces", NewName = "New workspace";
    public const string DeleteText = "Its liked videos, playlists and notes are deleted for good. Your videos, pictures and clips stay where they are.";

    private readonly WorkspaceStore _store;
    private readonly Block _rows = new();
    private readonly List<(IconButton Button, WorkspaceIcon? Icon)> _icons = [];
    private bool _showing;

    public WorkspacesPage(SettingsContext context) : base(SettingsSection.Saving)
    {
        _store = context.Workspaces!;
        var settings = context.Settings;
        SelectedId = _store.Active.Id;

        AddButton.Click += (_, _) =>
        {
            if (_store.Create(NewName) is not { } made) return;
            Select(made.Id);
            NameField.Box.Focus();
            NameField.Box.SelectAll();
        };
        List.Children.Add(_rows);
        List.Children.Add(AddButton);

        // Name.
        NameField.Box.MaxLength = WorkspaceStore.MaxNameLength;
        NameField.Margin = new Thickness(Metrics.Space4, Metrics.Space3, Metrics.Space4, Metrics.Space3);
        AutomationProperties.SetName(NameField.Box, "Name of the workspace");
        NameField.TextChanged += (_, _) => { if (!_showing) Change(w => w with { Name = NameField.Text }); };
        NameField.Box.LostKeyboardFocus += (_, _) => ShowName(); // left empty, the field shows the name that was kept
        Add(new Block { Title = "Name", Rows = { NameField } });

        // Icon: none, then the twelve. One Tab stop, the arrow keys move.
        var icons = new UniformGrid { Columns = 7, Margin = new Thickness(Metrics.Space3, Metrics.Space2, Metrics.Space3, Metrics.Space2) };
        KeyboardNavigation.SetTabNavigation(icons, KeyboardNavigationMode.Once);
        KeyboardNavigation.SetDirectionalNavigation(icons, KeyboardNavigationMode.Contained);
        foreach (WorkspaceIcon? icon in Enum.GetValues<WorkspaceIcon>().Select(i => (WorkspaceIcon?)i).Prepend(null))
        {
            var button = new IconButton
            {
                Icon = icon is { } some ? WorkspaceButton.KindOf(some) : "close", Label = icon is { } named ? WorkspaceButton.LabelOf(named) : "No icon",
                Margin = new Thickness(0, Metrics.Space1, 0, Metrics.Space1), HorizontalAlignment = HorizontalAlignment.Center,
            };
            button.Click += (_, _) => Change(w => w with { Icon = icon });
            _icons.Add((button, icon));
            icons.Children.Add(button);
        }
        Add(new Block { Title = "Icon", Rows = { icons } });

        // Colour: a switch, and the sixteen accents while it is on.
        HasColour.Toggled += (_, _) => Change(w => w with { Colour = HasColour.IsOn ? ChosenColour : null });
        Swatches.SelectionChanged += (_, _) => Change(w => w with { Colour = ChosenColour });
        Add(new Block { Title = "Colour", Rows = { SettingsParts.SwitchRow("Colour the selector", HasColour), Swatches } });

        // Folders.
        FolderBlock Folder(string title, Func<SaveFolders, string> get, Func<Workspace, string?> own, Func<Workspace, string?, Workspace> set, Func<AppSettings, string, AppSettings> setDefault) =>
            Add(new FolderBlock(context, title, null, () => get(_store.FoldersOf(SelectedId)), folder =>
            {
                if (Selected.IsDefault) settings.Update(s => setDefault(s, folder)); else Change(w => set(w, folder));
            },
            () => Selected.IsDefault || own(Selected) != null ? null : _store.Items[0].Name, () => Change(w => set(w, null))));
        Pictures = Folder("Standard pictures", f => f.Pictures, w => w.PicturesFolder, (w, folder) => w with { PicturesFolder = folder }, (s, folder) => s with { PicturesFolder = folder });
        Hdr = Folder("HDR pictures", f => f.Hdr, w => w.HdrFolder, (w, folder) => w with { HdrFolder = folder }, (s, folder) => s with { HdrFolder = folder });
        Clips = Folder("Clips", f => f.Clips, w => w.ClipsFolder, (w, folder) => w with { ClipsFolder = folder }, (s, folder) => s with { ClipsFolder = folder });

        DeleteButton.SetResourceReference(StyleProperty, "button-danger");
        DeleteButton.Click += (_, _) => DeleteAsked?.Invoke(this, EventArgs.Empty);
        Add(DeleteButton);
        Refresh();
    }

    /// <summary>Delete… was clicked: the window asks, then calls Delete.</summary>
    public event EventHandler? DeleteAsked;
    /// <summary>Another workspace, or another name: the heading above the view changes.</summary>
    public event EventHandler? HeadingChanged;

    /// <summary>The left column.</summary>
    public StackPanel List { get; } = new() { VerticalAlignment = VerticalAlignment.Top };
    public KitButton AddButton { get; } = new() { Content = "Add workspace", Icon = "plus", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, Metrics.Space3, 0, 0) };
    public TextField NameField { get; } = new();
    public Switch HasColour { get; } = new();
    public AccentPicker Swatches { get; } = new();
    public FolderBlock Pictures { get; }
    public FolderBlock Hdr { get; }
    public FolderBlock Clips { get; }
    public IEnumerable<FolderBlock> Folders => [Pictures, Hdr, Clips];
    public KitButton DeleteButton { get; } = new() { Content = "Delete workspace…", HorizontalAlignment = HorizontalAlignment.Left };

    public string SelectedId { get; private set; }
    public string Heading => Selected.Name;
    internal IEnumerable<ChosenRow> WorkspaceRows => _rows.Rows.OfType<ChosenRow>();
    internal IEnumerable<IconButton> IconButtons => _icons.Select(i => i.Button);

    private Workspace Selected => _store.Find(SelectedId) ?? _store.Items[0];
    private Accent ChosenColour => Enum.Parse<Accent>(Swatches.Selected, ignoreCase: true);

    public void Select(string id)
    {
        SelectedId = id;
        Refresh();
        ShowName(); // also while the field has the keyboard
    }

    public void FocusSelected() => WorkspaceRows.FirstOrDefault(r => r.IsChosen)?.Focus();

    /// <summary>After the question was answered with Delete.</summary>
    public void Delete()
    {
        _store.Delete(SelectedId);
        Select(Workspace.DefaultId);
        FocusSelected();
    }

    public override void Refresh()
    {
        var items = _store.Items;
        if (items.All(w => w.Id != SelectedId)) SelectedId = Workspace.DefaultId;
        ShowRows(items);
        var now = Selected;
        if (!NameField.Box.IsKeyboardFocused || NameField.Text.Trim() != now.Name && NameField.Text.Trim().Length > 0) ShowName();
        foreach (var (button, icon) in _icons) button.Toggled = button.IsOn = icon == now.Icon;
        HasColour.IsOn = Swatches.IsEnabled = now.Colour != null;
        if (now.Colour is { } colour) Swatches.Selected = SettingsText.AccentKey(colour);
        (Pictures.CanReset, Hdr.CanReset, Clips.CanReset) = (now.PicturesFolder != null, now.HdrFolder != null, now.ClipsFolder != null);
        foreach (var folder in Folders)
        {
            Tip.SetText(folder.ResetButton, "Reset to the folder of " + items[0].Name);
            folder.Refresh();
        }
        DeleteButton.Visibility = now.IsDefault ? Visibility.Collapsed : Visibility.Visible;
        HeadingChanged?.Invoke(this, EventArgs.Empty);
    }

    public override void OnWindowActivated()
    {
        foreach (var folder in Folders) folder.Check();
    }

    private void Change(Func<Workspace, Workspace> change) => _store.Update(SelectedId, change); // the window hears of it and calls Refresh

    private void ShowName()
    {
        if (NameField.Text == Selected.Name) return;
        _showing = true;
        NameField.Text = Selected.Name;
        _showing = false;
    }

    /// <summary>One row per workspace; rows that stay are kept, and the keyboard focus with them.</summary>
    private void ShowRows(IReadOnlyList<Workspace> items)
    {
        var rows = WorkspaceRows.ToList();
        for (int i = rows.Count - 1; i >= 0; i--)
        {
            if (items.Any(w => w.Id == (string)rows[i].Tag)) continue;
            _rows.Rows.Remove(rows[i]);
            rows.RemoveAt(i);
        }
        for (int i = 0; i < items.Count; i++) // in the order made: new ones are always the last
        {
            string id = items[i].Id;
            if (i == rows.Count)
            {
                var made = new ChosenRow { Tag = id, IsClickable = true };
                made.Click += (_, _) => Select(id);
                rows.Add(made);
                _rows.Rows.Add(made);
            }
            (rows[i].Title, rows[i].Icon, rows[i].IsChosen) = (items[i].Name, WorkspaceButton.IconOf(items[i]), id == SelectedId);
        }
    }
}
