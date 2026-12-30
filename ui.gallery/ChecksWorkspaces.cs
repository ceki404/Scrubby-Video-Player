using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FramePlayer.Core;

namespace FramePlayer.Ui.Gallery;

/// <summary>The workspace selector of the top bar and the page that sets workspaces up (version 1.1.0).</summary>
internal static partial class Checks
{
    private static async Task WorkspaceChecks()
    {
        await Part("Workspaces: selector", WorkspaceSelector);
        await Part("Workspaces: settings", WorkspaceSettings);
    }

    private static readonly Workspace[] SampleWorkspaces =
    [
        new(Workspace.DefaultId, "Default"), new("a", "Work") { Icon = WorkspaceIcon.Work, Colour = Accent.Sky }, new("b", "A name as long as they may be") { Icon = WorkspaceIcon.Travel },
    ];

    private static async Task WorkspaceSelector()
    {
        var top = new TopBar { FileName = "clip.mp4", CaptionButtonsWidth = 138 };
        var window = await Drive.HostActive(top, 1200, Metrics.TopBarHeight);
        double X(FrameworkElement e) => e.TranslatePoint(new Point(0, 0), top).X;
        top.SideMenuWidth = 300;
        window.UpdateLayout();
        Check("workspaces off: the layout of 1.0.0", !top.Selector.IsVisible && X(top.TitleSlot) == 124);
        top.ShowWorkspaces(SampleWorkspaces);
        window.UpdateLayout();
        Same("on: right of Open, ends with the lists below", (X(top.Selector), X(top.Selector) + top.Selector.ActualWidth, top.Selector.ActualHeight), (124.0, 292.0, 32.0));
        Same("the file name begins at the video's left edge", X(top.TitleElement), 300.0);
        foreach (double width in new[] { Metrics.SideMenuMinWidth, Metrics.SideMenuMaxWidth })
        {
            top.SideMenuWidth = width;
            window.UpdateLayout();
            Same($"side menu {width} wide", (X(top.Selector) + top.Selector.ActualWidth, X(top.TitleSlot)), (width - 8, width));
        }
        top.SideMenuWidth = 0;
        window.UpdateLayout();
        Check("side menu hidden: no selector, the name back at its place", !top.Selector.IsVisible && X(top.TitleSlot) == 124);
        top.SideMenuWidth = 300;

        Border Tint() => Part<Border>(top.Selector, "Colour");
        window.UpdateLayout();
        Check("no colour, no icon: no tint, only the name", Tint().Background is null && !Part<Icon>(top.Selector, "Lead").IsVisible && Part<EllipsisText>(top.Selector, "Label").Text == "Default");
        top.ShowWorkspaces(SampleWorkspaces, "a");
        window.UpdateLayout();
        Paints("a colour tints the selector", Tint().Background, "accent-sky");
        Same("its icon and name", (Part<Icon>(top.Selector, "Lead").Kind, Part<EllipsisText>(top.Selector, "Label").Text, Tip.GetText(top.Selector)), ("work", "Work", "Workspace: Work"));

        // The name stays readable on every colour, in both themes, also under the pointer.
        foreach (var theme in new[] { ThemeKind.Dark, ThemeKind.Light })
        {
            Theme.Apply(theme);
            foreach (string accent in Theme.AccentNames)
                foreach (string fill in new[] { "block", "block-hover", "block-pressed" })
                {
                    var tint = Theme.Color("accent-" + accent);
                    tint.A = (byte)Math.Round(255 * WorkspaceButton.TintStrength);
                    double contrast = Ratio(Theme.Color("text"), Over(tint, Theme.Color(fill)));
                    Check($"{theme}: name on {accent} over {fill}", contrast >= 4.5, $"{contrast:0.0}");
                }
        }
        Theme.Apply(ThemeKind.Dark);

        var chosen = new List<string>();
        top.WorkspaceChosen += (_, id) => chosen.Add(id);
        var menu = top.Selector.MakeMenu();
        SameList("menu: every workspace, a tick on the active one", menu.Items.OfType<MenuItem>().Select(i => $"{i.Header} {i.IsChecked}"), "Default False", "Work True", "A name as long as they may be False");
        SameList("menu: their icons", menu.Items.OfType<MenuItem>().Select(i => (i.Icon as Icon)?.Kind ?? "-"), "-", "work", "travel");
        Choose(menu, "Work");
        Choose(menu, "Default");
        SameList("only another one is told", chosen, Workspace.DefaultId);
        Drive.Click(top.Selector);
        Check("a click opens the menu", await Drive.Until(() => top.Selector.IsMenuOpen));
        window.Close();
    }

    private static async Task WorkspaceSettings()
    {
        var demo = OpenSettings("workspaces");
        var (window, store) = (demo.Window, demo.Workspaces);
        var saving = SectionOf<SavingSection>(demo, SettingsSection.Saving);
        Check("off at first: only the switch", !saving.WorkspacesOn.IsOn && !saving.SetUp.IsVisible);
        Drive.Click(saving.WorkspacesOn);
        window.UpdateLayout();
        Check("on: stored, and the way to the page", demo.Settings.Current.WorkspacesOn && saving.SetUp.IsVisible && saving.SetUp.Value == "1");
        Drive.Click(saving.SetUp);
        Drive.Pump();
        var page = window.WorkspacesPage!;
        Check("the page is open in place of the section", window.IsWorkspacesOpen && window.ShownTitle == "Workspaces" && page.IsVisible && page.List.IsVisible && !window.SectionRows[0].IsVisible && window.BackButton.Label == "Back to Saving");
        Check("the first workspace cannot be deleted", page.Heading == "Default" && !page.DeleteButton.IsVisible && !store.Delete(Workspace.DefaultId));

        // Add, rename.
        Drive.Click(page.AddButton);
        Drive.Pump();
        string id = page.SelectedId;
        Check("added and shown, its name ready to be typed over", store.Items.Count == 2 && page.Heading == "New workspace" && page.NameField.Box.SelectedText == "New workspace");
        page.NameField.Text = "Work";
        Same("the name is stored while typing", (store.Find(id)!.Name, page.Heading), ("Work", "Work"));
        SameList("and shown in the list", page.WorkspaceRows.Select(r => $"{r.Title} {r.IsChosen}"), "Default False", "Work True");
        page.NameField.Text = "";
        Same("an empty name keeps the old one", store.Find(id)!.Name, "Work");
        page.Select(Workspace.DefaultId);
        page.Select(id);
        Same("the field shows it again", page.NameField.Text, "Work");
        Same("adding does not switch", store.Active.Id, Workspace.DefaultId);

        // Icon and colour.
        Same("no icon and the twelve", page.IconButtons.Count(), 13);
        Drive.Click(page.IconButtons.First(b => b.Label == "Camera"));
        Same("icon", (store.Find(id)!.Icon, page.IconButtons.Single(b => b.IsOn).Label, page.WorkspaceRows.Last().Icon), (WorkspaceIcon.Camera, "Camera", "camera"));
        Drive.Click(page.IconButtons.First());
        Same("no icon again", store.Find(id)!.Icon, null);
        Check("no colour: the swatches are off", !page.HasColour.IsOn && !page.Swatches.IsEnabled);
        Drive.Click(page.HasColour);
        Check("on: the marked swatch", store.Find(id)!.Colour == Accent.Sandstone && page.Swatches.IsEnabled);
        Drive.Click(page.Swatches.Swatches.First(s => s.Accent == "sky"));
        Same("another swatch", store.Find(id)!.Colour, Accent.Sky);
        Drive.Click(page.HasColour);
        Same("off: the normal look", store.Find(id)!.Colour, null);

        // Folders.
        SameList("folders not set", page.Folders.Select(f => f.ShownPath), "Same as Default", "Same as Default", "Same as Default");
        string own = Directory.CreateDirectory(Path.Combine(_temp, "settings-workspaces", "Work clips")).FullName;
        demo.NextFolder = own;
        Drive.Click(page.Clips.ChangeButton);
        await page.Clips.Checking;
        Check("Change… sets it for this workspace only", store.Find(id)!.ClipsFolder == own && page.Clips.ShownPath == own && demo.Settings.Current.ClipsFolder != own && page.Clips.ResetButton.Visibility == Visibility.Visible);
        Drive.Click(page.Clips.ResetButton);
        Check("reset: that of the first workspace", store.Find(id)!.ClipsFolder is null && page.Clips.ShownPath == "Same as Default" && page.Clips.ResetButton.Visibility == Visibility.Collapsed);
        page.Select(Workspace.DefaultId);
        SameList("the first workspace's are those of the settings", page.Folders.Select(f => f.ShownPath), demo.Settings.Current.PicturesFolder, demo.Settings.Current.HdrFolder, demo.Settings.Current.ClipsFolder);
        Drive.Click(page.Clips.ChangeButton);
        Same("and are changed there", demo.Settings.Current.ClipsFolder, own);

        // Delete.
        page.Select(id);
        Drive.Click(page.DeleteButton);
        Drive.Pump();
        Check("deleting asks first", window.OpenQuestion != null && store.Items.Count == 2);
        Drive.Click(window.OpenQuestion!.PrimaryButton);
        Check("Keep: still there", window.OpenQuestion is null && store.Items.Count == 2);
        Drive.Click(page.DeleteButton);
        Drive.Click(window.OpenQuestion!.OtherButton);
        Check("Delete: gone, the first one is shown", store.Items.Count == 1 && page.Heading == "Default" && page.WorkspaceRows.Count() == 1);

        window.Search.Text = "profile";
        Drive.Pump();
        Check("search results cover the page", window.ShownTitle == "Results" && !page.List.IsVisible && window.SectionRows[0].IsVisible);
        window.Search.Clear();
        Drive.Pump();
        Check("cleared: back on the page", window.IsWorkspacesOpen && page.IsVisible);
        Drive.Key(page.List, Key.Escape);
        Check("Esc goes back to Saving", !window.IsWorkspacesOpen && window.ShownTitle == "Saving");
        CloseSettings(demo);
    }
}
