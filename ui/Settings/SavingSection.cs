using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using FramePlayer.Core;

namespace FramePlayer.Ui;

/// <summary>Settings → Saving (DESIGN.md 6.9): how frames are saved, and the three folders.</summary>
internal sealed class SavingSection : SectionView
{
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
        Pictures = Add(new FolderBlock(context, "Standard pictures", null, s => s.PicturesFolder, (s, folder) => s with { PicturesFolder = folder }));
        Hdr = Add(new FolderBlock(context, "HDR pictures", "HDR pictures end in _hdr, so the two kinds are never mixed up.",
            s => s.HdrFolder, (s, folder) => s with { HdrFolder = folder }));
        Clips = Add(new FolderBlock(context, "Clips", "Clips are saved as HEVC video in an .mp4 file, exact to the frame, with sound and HDR kept.",
            s => s.ClipsFolder, (s, folder) => s with { ClipsFolder = folder }));
        Refresh();
    }

    public DropDown SaveMode { get; }
    public DropDown Depth { get; }
    public FolderBlock Pictures { get; }
    public FolderBlock Hdr { get; }
    public FolderBlock Clips { get; }
    public IEnumerable<FolderBlock> Folders => [Pictures, Hdr, Clips];

    public override void Refresh()
    {
        var s = _context.Settings.Current;
        SaveMode.SelectedValue = s.SaveMode;
        Depth.SelectedValue = s.StandardDepth;
        foreach (var folder in Folders) folder.Refresh();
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

    private readonly SettingsContext _context;
    private readonly Func<AppSettings, string> _get;
    private readonly EllipsisText _path = new() { VerticalAlignment = VerticalAlignment.Center };
    private int _check;

    public FolderBlock(SettingsContext context, string title, string? note, Func<AppSettings, string> get, Func<AppSettings, string, AppSettings> set)
    {
        (_context, _get) = (context, get);
        (Title, Note) = (title, note);
        var icon = new Icon { Kind = "folder", Size = Metrics.IconSize, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(Icon.ForegroundProperty, "text-muted");
        _path.SetResourceReference(StyleProperty, "code");
        _path.Margin = new Thickness(Metrics.Space3, 0, Metrics.Space3, 0);
        System.Windows.Automation.AutomationProperties.SetName(ChangeButton, $"Change the folder for {title.ToLowerInvariant().Replace("hdr", "HDR")}");
        ChangeButton.Click += (_, _) =>
        {
            if (context.ChooseFolder(Path) is { Length: > 0 } folder) context.Settings.Update(s => set(s, folder));
        };
        OpenLink.Click += (_, _) => context.ShowFolder(Path);

        var row = new DockPanel { Height = Metrics.RowH, Margin = new Thickness(Metrics.Space4, 0, Metrics.Space4, 0) };
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(ChangeButton, Dock.Right);
        row.Children.Add(icon);
        row.Children.Add(ChangeButton);
        row.Children.Add(_path);
        Rows.Add(row);
        Link = OpenLink;
        Refresh();
    }

    public KitButton ChangeButton { get; } = new() { Content = "Change…", VerticalAlignment = VerticalAlignment.Center };
    public Link OpenLink { get; } = new() { Text = "Open folder", Kind = LinkKind.External };
    public string Path => _get(_context.Settings.Current);
    internal string ShownPath => _path.Text;
    internal EllipsisText PathElement => _path;
    internal FolderState State { get; private set; }
    /// <summary>For checks: the look that is running in the background, if any.</summary>
    internal Task Checking { get; private set; } = Task.CompletedTask;

    public void Refresh()
    {
        if (_path.Text == Path) return;
        _path.Text = Path;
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
        _path.SetResourceReference(TextElement.ForegroundProperty, state == FolderState.Unreachable ? "danger" : "text");
        Error = state == FolderState.Unreachable ? NotFound : null;
        bool open = state == FolderState.Exists;
        OpenLink.IsEnabled = open;
        OpenLink.TextElement.SetResourceReference(TextBlock.ForegroundProperty, open ? "accent" : "text-disabled");
        OpenLink.ArrowElement.SetResourceReference(Icon.ForegroundProperty, open ? "accent" : "text-disabled");
        Tip.SetText(OpenLink, state == FolderState.NotMadeYet ? NotMadeTip : null);
    }
}
