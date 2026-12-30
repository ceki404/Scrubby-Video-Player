using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>Settings → Saving (DESIGN.md 6.9): how frames are saved, and the three folders.</summary>
internal sealed class SavingSection : SectionView
{
    public const string WorkspacesNote = "Each workspace has its own liked videos, playlists, notes and save folders. Switch between them above the side menu. The folders above are those of the first workspace.";

    private readonly SettingsContext _context;

    public SavingSection(SettingsContext context) : base(SettingsSection.Saving)
    {
        _context = context;
        var settings = context.Settings;
        SaveMode = SettingsParts.Choice("Save frames as", [("Standard", Core.SaveMode.Standard), ("HDR", Core.SaveMode.Hdr), ("Both", Core.SaveMode.Both)],
            mode => settings.Update(s => s with { SaveMode = mode }));
        Depth = SettingsParts.Choice("Standard colour depth", [("8-bit", StandardDepth.Bits8), ("16-bit", StandardDepth.Bits16)],
            depth => settings.Update(s => s with { StandardDepth = depth }));
        Add(new Block
        {
            Title = "Pictures", Rows = { SaveMode, Depth },
            Note = "Frames are saved as PNG at full video size, whatever the zoom. A video that is not HDR is always saved as a standard picture.",
        });
        Pictures = Add(new FolderBlock(context, "Standard pictures", null, () => settings.Current.PicturesFolder, folder => settings.Update(s => s with { PicturesFolder = folder })));
        Hdr = Add(new FolderBlock(context, "HDR pictures", "HDR pictures end in _hdr, so the two kinds are never mixed up.",
            () => settings.Current.HdrFolder, folder => settings.Update(s => s with { HdrFolder = folder })));
        Clips = Add(new FolderBlock(context, "Clips", "Clips are saved as HEVC video in an .mp4 file, exact to the frame, with sound and HDR kept.",
            () => settings.Current.ClipsFolder, folder => settings.Update(s => s with { ClipsFolder = folder })));
        WorkspacesOn.Toggled += (_, _) => settings.Update(s => s with { WorkspacesOn = WorkspacesOn.IsOn });
        SetUp.Click += (_, _) => context.OpenWorkspaces();
        if (context.Workspaces != null)
            Add(new Block { Title = "Workspaces", Rows = { SettingsParts.SwitchRow("Workspaces", WorkspacesOn), SetUp }, Note = WorkspacesNote });
        Refresh();
    }

    public DropDown SaveMode { get; }
    public DropDown Depth { get; }
    public FolderBlock Pictures { get; }
    public FolderBlock Hdr { get; }
    public FolderBlock Clips { get; }
    public Switch WorkspacesOn { get; } = new();
    /// <summary>Opens the page of the workspaces; only there while they are on.</summary>
    public Row SetUp { get; } = new() { Title = "Set up workspaces", ShowsChevron = true, IsClickable = true };
    public IEnumerable<FolderBlock> Folders => [Pictures, Hdr, Clips];

    public override void Refresh()
    {
        var s = _context.Settings.Current;
        SaveMode.SelectedValue = s.SaveMode;
        Depth.SelectedValue = s.StandardDepth;
        foreach (var folder in Folders) folder.Refresh();
        WorkspacesOn.IsOn = s.WorkspacesOn;
        SetUp.Visibility = s.WorkspacesOn ? Visibility.Visible : Visibility.Collapsed;
        SetUp.Value = _context.Workspaces?.Items.Count.ToString();
    }

    /// <summary>Folders are looked at again whenever the window gets the focus: a drive may have come or gone.</summary>
    public override void OnWindowActivated()
    {
        foreach (var folder in Folders) folder.Check();
    }

    public override RevealTarget? Target(SettingLine line) => line.Id switch
    {
        SettingId.SaveMode => new(SaveMode, Inside: true),
        SettingId.StandardDepth => new(Depth, Inside: true),
        SettingId.PicturesFolder => new(Pictures.ChangeButton),
        SettingId.HdrFolder => new(Hdr.ChangeButton),
        SettingId.ClipsFolder => new(Clips.ChangeButton),
        SettingId.Workspaces when _context.Workspaces != null => new(WorkspacesOn, Radius: -1),
        _ => null,
    };
}

internal enum FolderState
{
    /// <summary>It is there.</summary>
    Exists,
    /// <summary>Not there yet, but it can be made at the first save: a folder above it exists.</summary>
    NotMadeYet,
    /// <summary>Neither it nor anything above it can be reached.</summary>
    Unreachable,
}

/// <summary>One save folder: its path with "Change…", and the link "Open folder" under the block.</summary>
internal sealed class FolderBlock : Block
{
    public const string NotMadeTip = "This folder is made when the first file is saved";
    public const string NotFound = "This folder can't be found. Choose another one.";

    private readonly Func<string> _get;
    private readonly Func<string?>? _sameAs;
    private readonly EllipsisText _path = new() { VerticalAlignment = VerticalAlignment.Center };
    private string? _shown;
    private int _check;

    /// <param name="sameAs">For a workspace: the name of the workspace whose folder it uses, null when it has its own (or needs one).</param>
    /// <param name="reset">For a workspace: back to that folder.</param>
    public FolderBlock(SettingsContext context, string title, string? note, Func<string> get, Action<string> set, Func<string?>? sameAs = null, Action? reset = null)
    {
        (_get, _sameAs) = (get, sameAs);
        (Title, Note) = (title, note);
        var icon = new Icon { Kind = "folder", Size = Metrics.IconSize, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(Icon.ForegroundProperty, "text-muted");
        _path.SetResourceReference(StyleProperty, "code");
        _path.Margin = new Thickness(Metrics.Space3, 0, Metrics.Space3, 0);
        System.Windows.Automation.AutomationProperties.SetName(ChangeButton, $"Change the folder for {title.ToLowerInvariant().Replace("hdr", "HDR")}");
        ChangeButton.Click += (_, _) =>
        {
            if (context.ChooseFolder(Path) is { Length: > 0 } folder) set(folder);
        };
        OpenLink.Click += (_, _) => context.ShowFolder(Path);

        var row = new DockPanel { Margin = new Thickness(Metrics.Space4, 0, Metrics.Space4, 0) };
        row.SetResourceReference(HeightProperty, "row-h");
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(ChangeButton, Dock.Right);
        DockPanel.SetDock(ResetButton, Dock.Right);
        ResetButton.Click += (_, _) => reset?.Invoke();
        row.Children.Add(icon);
        row.Children.Add(ChangeButton);
        row.Children.Add(ResetButton);
        row.Children.Add(_path);
        Rows.Add(row);
        Link = OpenLink;
        Refresh();
    }

    public KitButton ChangeButton { get; } = new() { Content = "Change…", VerticalAlignment = VerticalAlignment.Center };
    /// <summary>Only in a workspace with a folder of its own.</summary>
    public RoundButton ResetButton { get; } = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, Metrics.Space2, 0), Visibility = Visibility.Collapsed };
    public Link OpenLink { get; } = new() { Text = "Open folder", Kind = LinkKind.External };
    public string Path => _get();
    /// <summary>The workspace has set this folder itself. Set by its page before Refresh.</summary>
    public bool CanReset { get; set; }
    internal string ShownPath => _path.Text;
    internal EllipsisText PathElement => _path;
    internal FolderState State { get; private set; }
    /// <summary>For checks: the look that is running in the background, if any.</summary>
    internal Task Checking { get; private set; } = Task.CompletedTask;

    public void Refresh()
    {
        string? sameAs = _sameAs?.Invoke();
        ResetButton.Visibility = CanReset ? Visibility.Visible : Visibility.Collapsed;
        string text = sameAs is null ? Path : "Same as " + sameAs;
        if (_path.Text == text && _shown == Path) return;
        (_path.Text, _shown) = (text, Path);
        Show(FolderState.Exists); // until the look below says otherwise
        Check();
    }

    /// <summary>Looks in the background whether the folder is there; a disconnected network drive can take seconds.</summary>
    public void Check() => Checking = CheckAsync();

    private async Task CheckAsync()
    {
        int check = ++_check;
        string folder = Path;
        var state = await Task.Run(() => Look(folder));
        if (check == _check) Show(state);
    }

    internal static FolderState Look(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) return FolderState.Exists;
            for (string? above = System.IO.Path.GetDirectoryName(folder); above != null; above = System.IO.Path.GetDirectoryName(above))
                if (Directory.Exists(above)) return FolderState.NotMadeYet;
        }
        catch (Exception error) when (error is ArgumentException or IOException or NotSupportedException) { }
        return FolderState.Unreachable;
    }

    private void Show(FolderState state)
    {
        State = state;
        _path.SetResourceReference(TextElement.ForegroundProperty, state == FolderState.Unreachable ? "danger" : _sameAs?.Invoke() is null ? "text" : "text-muted");
        Error = state == FolderState.Unreachable ? NotFound : null;
        bool open = state == FolderState.Exists;
        OpenLink.IsEnabled = open;
        OpenLink.TextElement.SetResourceReference(TextBlock.ForegroundProperty, open ? "accent" : "text-disabled");
        OpenLink.ArrowElement.SetResourceReference(Icon.ForegroundProperty, open ? "accent" : "text-disabled");
        Tip.SetText(OpenLink, state == FolderState.NotMadeYet ? NotMadeTip : null);
    }
}
