using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using FramePlayer.Core;

namespace FramePlayer.Ui.Gallery;

/// <summary>--shots: a PNG of every control and state, in the dark and in the light theme.</summary>
internal static class Shots
{
    private static string _out = "";

    /// <summary>Everything twice, in folders "dark" and "light"; the Windows contrast colours once, in "contrast".</summary>
    public static async Task Run(string folder, string dataFolder)
    {
        Motion.Override = false;
        PagesBar.Shoot(Path.Combine(folder, "bar"));
        if (Environment.GetEnvironmentVariable("GALLERY_SHOTS") == "bar") return; // only the controls bar's sheets
        foreach (var theme in new[] { ThemeKind.Dark, ThemeKind.Light })
        {
            Theme.Apply(theme, Theme.DefaultAccent);
            _out = Path.Combine(folder, theme.ToString().ToLowerInvariant());
            await RunOnce(dataFolder, contrast: theme == ThemeKind.Dark ? Path.Combine(folder, "contrast") : null);
        }
        Theme.Apply(ThemeKind.Dark, "sky");
        _out = Path.Combine(folder, "dark-sky");
        foreach (var page in Pages.All.Where(p => p.Name is "b01-buttons" or "b02-block-rows" or "b03-switch-tickbox" or "b09-accent-picker")) Take(page);
        Theme.Apply(ThemeKind.Dark, Theme.DefaultAccent);
        await SettingsShots.Run(Path.Combine(folder, "settings"), dataFolder);
        Console.WriteLine($"Pictures in {folder}");
    }

    private static async Task RunOnce(string dataFolder, string? contrast)
    {
        Dummy.FreshFolder(dataFolder);
        var settings = new SettingsStore(Path.Combine(dataFolder, "settings"), Dummy.Folders(dataFolder));
        Directory.CreateDirectory(Path.Combine(dataFolder, "Pictures"));
        var keys = new KeyBindings(settings);
        Tip.Keys = keys;

        foreach (var page in Pages.All) Take(page);
        Take(Pages.All[0], "b01-buttons-150", 1.5);
        Take(Pages.All[1], "b02-block-rows-125", 1.25);
        await InWindows();

        foreach (double scale in new[] { 1, 1.25, 1.5, 2 })
        {
            Take($"10-bar-playing-{scale * 100}", Bar(b => { b.IsPlaying = true; b.IsLiked = true; b.CanResetZoom = true; b.SetFrame(8317); }), 1020, Metrics.ControlsBarHeight, scale);
        }
        foreach (double size in new[] { 80, 160.0 })
            Take($"10-bar-size-{size}", Bar(b => { b.BarSize = size; b.Parts = new BarParts(true, true, true, true); b.SetFrame(8317); }), 1280, Metrics.ControlsBarHeight * size / 100);
        Take("11-bar-no-video", new ControlsBar(), 1020, Metrics.ControlsBarHeight);
        Take("12-bar-narrow-640", Bar(b => b.SetFrame(8317)), 640, Metrics.ControlsBarHeight);
        Take("13-bar-no-sound-fullscreen", Bar(b => { b.Volume.HasSound = false; b.IsFullscreen = true; b.ShowSaved(); }), 1020, Metrics.ControlsBarHeight);
        var hovered = Bar(b => { b.Volume.Volume = 0.3; b.SetFrame(4000); });
        Take("14-bar-timeline-hover", hovered, 1020, Metrics.ControlsBarHeight, prepare: () => { hovered.Timeline.PointerMove(640); Hot(hovered.RotateButton); Down(hovered.SaveFrameButton); });
        var dragged = Bar(b => { b.Volume.Volume = 0.65; b.Volume.IsMuted = true; });
        Take("15-bar-timeline-drag-end", dragged, 1020, Metrics.ControlsBarHeight, prepare: () => { dragged.Timeline.PointerDown(400); dragged.Timeline.PointerMove(5000); });
        dragged.Timeline.CancelDrag();

        var jump = Bar(b => b.SetFrame(8317));
        Take("16-bar-jump-box", jump, 1020, Metrics.ControlsBarHeight, prepare: () => jump.Readout.OpenJumpBox());
        var wrong = Bar(b => b.SetFrame(8317));
        Take("17-bar-jump-error", wrong, 1020, Metrics.ControlsBarHeight, prepare: () => { wrong.Readout.OpenJumpBox(); wrong.Readout.JumpBox.Text = "s14f75"; wrong.Readout.Submit(); });
        var bubble = (PopupFrame)wrong.Readout.BubbleContent;
        Take("18-jump-error-bubble", Copy(bubble), 320, 80, background: "video-bg");

        await SideMenus(Path.Combine(dataFolder, "side"), contrast);

        double high = Metrics.TopBarHeight;
        TopBar top;
        foreach (double scale in new[] { 1, 1.5 }) Take($"30-topbar-{scale * 100}", new TopBar { FileName = "4K120HDR.MOV" }, 1280, high, scale);
        Take("31-topbar-menu-hidden", new TopBar { FileName = "A very long file name of the kind that editing programs like to make 2026-12-24 final.mp4", SideMenuAvailable = false }, 640, high);
        int n = 32;
        foreach (var notice in new[]
        {
            Notice.Saved("IMG_4821_m02s14f037.png", () => { }), Notice.Saving(), Notice.RemovedFromLiked(() => { }),
            Notice.LeaveFullscreen("H"), Notice.SaveFailed("the save folder can't be found", () => { }),
        })
        {
            top = new TopBar { FileName = "4K120HDR.MOV" };
            top.Notices.Show(notice);
            Take($"{n++}-topbar-notice", top, 1000, high);
        }
        var view = new NoticeView { MinHeight = Metrics.RowH - 2 * Metrics.Space2 };
        view.Show(Notice.LeaveFullscreen("H"));
        Take("38-notice-window-content", new PopupFrame { Padding = new Thickness(Metrics.Space4, Metrics.Space2, Metrics.Space4, Metrics.Space2), Content = view, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }, 460, 110, background: "video-bg");

        Take("40-pane-no-video", new PaneMessage(), 700, 400);
        var pane = new PaneMessage();
        pane.ShowCannotOpen("4K120HDR.MOV is damaged or not a video.");
        Take("41-pane-cannot-open", pane, 700, 400);
        pane = new PaneMessage();
        pane.ShowOpening("4K120HDR.MOV");
        Take("42-pane-opening", pane, 700, 400);

        if (contrast != null)
        {
            string normal = _out;
            _out = contrast;
            Theme.OverrideContrast(true);
            Take("60-contrast-bar", Bar(b => { b.IsLiked = true; b.SetFrame(8317); }), 1020, Metrics.ControlsBarHeight);
            Take(Pages.All[0], "61-contrast-buttons");
            Take(Pages.All[1], "63-contrast-rows");
            Take(Pages.All[2], "64-contrast-switch");
            Theme.OverrideContrast(null);
            _out = normal;
        }
        settings.Dispose();
    }

    /// <summary>What only a real window shows: the open drop-down, the real menu, the focus ring WPF draws.</summary>
    private static async Task InWindows()
    {
        var drop = Pages.Formats();
        var row = new Row { Title = "A row with the focus", ShowsChevron = true, IsClickable = true };
        var block = new Block { Rows = { row, drop }, Margin = new Thickness(24), VerticalAlignment = VerticalAlignment.Top };
        var window = Drive.Host(new Grid { Children = { block } }, 420, 420);
        window.Activate();
        Drive.PostKey(window, 0x10); // any key: makes the keyboard the last input device
        await Task.Delay(100);
        row.Focus();
        Drive.Pump();
        double scale = VisualTreeHelper.GetDpi(window).DpiScaleX;
        Drive.Save(Drive.Photo(window, 420, 140, scale), Path.Combine(_out, "b02-row-focus-in-window.png"));
        drop.Focus();
        drop.IsOpen = true;
        Drive.Pump();
        await Task.Delay(150);
        var list = drop.PopupContent;
        Drive.Save(Drive.Photo(list, list.ActualWidth, list.ActualHeight, scale), Path.Combine(_out, "b05-dropdown-open-list.png"));
        drop.IsOpen = false;
        var menu = Pages.ExampleMenu();
        menu.PlacementTarget = block;
        menu.IsOpen = true;
        menu.UpdateLayout();
        if (menu.Items[1] is MenuItem first) first.Focus();
        Drive.Pump();
        await Task.Delay(150);
        Drive.Save(Drive.Photo(menu, menu.ActualWidth, menu.ActualHeight, scale), Path.Combine(_out, "b11-menu-open.png"));
        menu.IsOpen = false;
        window.Close();
    }

    private static void Take(Page page, string? name = null, double scale = 1)
    {
        var (content, height) = page.Make();
        Take(name ?? page.Name, content, page.Width, height, scale);
    }

    private static void Take(string name, FrameworkElement content, double width, double height, double scale = 1, string background = "bg", Action? prepare = null) =>
        Drive.Save(Drive.Picture(content, width, height, scale, background, prepare), Path.Combine(_out, name + ".png"));

    internal static ControlsBar Bar(Action<ControlsBar> set)
    {
        var bar = new ControlsBar();
        bar.SetVideo(Dummy.Video);
        set(bar);
        return bar;
    }

    private static void Hot(FrameworkElement element) => Pages.Hot(element);
    private static void Down(FrameworkElement element) => Pages.Down(element);

    /// <summary>A pop-up's content already has a parent; its text goes into a new frame.</summary>
    private static PopupFrame Copy(PopupFrame frame)
    {
        var text = new TextBlock { Text = ((TextBlock)frame.Content).Text };
        text.SetResourceReference(FrameworkElement.StyleProperty, "note");
        text.SetResourceReference(TextBlock.ForegroundProperty, "danger");
        return new PopupFrame { Padding = frame.Padding, CornerRadius = frame.CornerRadius, Content = text, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    }

    private static async Task SideMenus(string folder, string? contrast)
    {
        Take("20-side-empty", new SideMenu(), 261, 700, background: "bg");

        string videos = Dummy.FreshFolder(folder, "Videos"), other = Dummy.FreshFolder(folder, "Holiday 2026");
        foreach (int i in new[] { 1, 2, 3, 9, 10, 11, 100 }) Dummy.Make(videos, $"IMG_{i}.MOV");
        string open = Dummy.Make(videos, "A very long file name of the kind that editing programs make 2026-12-24 final.mp4");
        using var durations = new DurationQueue((p, _) => Dummy.DurationOf(p));
        using var list = new FolderVideoList(durations);
        using var shelf = new LikedShelf(Path.Combine(folder, "data"));
        string gone = Dummy.Make(other, "IMG_4102.MOV");
        shelf.Like(gone);
        shelf.Like(Dummy.Make(other, "Beach walk with a rather long name for this list.mov"), TimeSpan.FromSeconds(3734));
        shelf.Like(open, Dummy.DurationOf(open));
        File.Delete(gone);
        await shelf.RecheckAsync();
        list.SetOpenVideo(open);
        await Drive.Until(() => list.Items.Count == 8 && durations.Get(list.Items[^1].Path) != null);

        foreach (var (name, width, scale) in new[] { ("21-side-100", 261.0, 1.0), ("22-side-125", 261, 1.25), ("23-side-150", 261, 1.5), ("24-side-200", 261, 2), ("25-side-narrow-220", 221, 1), ("26-side-wide-400", 401, 1) })
        {
            var menu = new SideMenu { MenuWidth = width - 1 };
            menu.Attach(list, durations, shelf);
            Take(name, menu, width, 500, scale, prepare: () => { if (menu.FolderList.RowOf(menu.FolderRows[2]) is { } row) Hot(row); });
            menu.Detach();
        }
        if (contrast != null)
        {
            Theme.OverrideContrast(true);
            var side2 = new SideMenu();
            side2.Attach(list, durations, shelf);
            Drive.Save(Drive.Picture(side2, 261, 500), Path.Combine(contrast, "62-contrast-side.png"));
            side2.Detach();
            Theme.OverrideContrast(null);
        }

        // In a real window: the focus ring, a context menu and the scroll bar.
        for (int i = 200; i < 240; i++) Dummy.Make(videos, $"IMG_{i}.MOV");
        await Drive.Until(() => list.Items.Count == 48);
        var side = new SideMenu();
        side.Attach(list, durations, shelf);
        var window = Drive.Host(side, 261, 500);
        window.Activate();
        Drive.PostKey(window, 0x10); // any key: makes the keyboard the last input device
        await Task.Delay(100);
        side.FolderList.FocusRow(side.FolderRows[20]);
        Drive.Pump();
        Drive.Save(Drive.Photo(window, 261, 500, VisualTreeHelper.GetDpi(window).DpiScaleX), Path.Combine(_out, "27-side-focus-and-scrollbar.png"));
        foreach (var (name, menu) in new[] { ("28-menu-folder", side.FolderMenu(side.FolderRows[0])), ("29-menu-missing", side.LikedMenu(side.LikedRows[2])) })
        {
            menu.PlacementTarget = side;
            menu.IsOpen = true;
            menu.UpdateLayout();
            if (menu.Items[0] is MenuItem first) first.Focus();
            Drive.Pump();
            Drive.Save(Drive.Photo(menu, menu.ActualWidth, menu.ActualHeight, VisualTreeHelper.GetDpi(menu).DpiScaleX), Path.Combine(_out, name + ".png"));
            menu.IsOpen = false;
        }
        side.Detach();
        window.Close();
    }
}
