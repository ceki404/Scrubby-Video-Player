using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FramePlayer.Core;
using FramePlayer.Engine;
using FramePlayer.Ui;

namespace FramePlayer.Testing;

/// The pictures of the front page on GitHub. Runs only when it is named: Scrubby.exe --apptest frontpage
///   SCRUBBY_FRONT_CLIPS: a folder with the example videos, and some of them again in its subfolders Trips and Studio.
///   SCRUBBY_FRONT_OUT:   where the pictures go.
/// The lists show where a video lies, so the footage has to stand in a folder that says nothing about whose PC this is.
/// Before each picture the text in the window is read, and a picture that would show such a thing is not made.
sealed partial class AppTest
{
    static readonly string s_frontOut = Environment.GetEnvironmentVariable("SCRUBBY_FRONT_OUT") ?? "", s_frontClips = Environment.GetEnvironmentVariable("SCRUBBY_FRONT_CLIPS") ?? "";

    /// What must not be readable in any picture.
    static readonly string[] s_private = [Environment.UserName, Environment.MachineName, "FramePlayer", "Downloads", "AppData", "IMG_", "@"];

    const int StepPictures = 36;

    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Win32.Rect value, int size);

    void FrontPage()
    {
        if (PrivateIn(s_frontClips) is { } word) throw new InvalidOperationException($"the footage lies in a folder with \"{word}\" in its path, which the lists would show");
        Directory.CreateDirectory(s_frontOut);
        string trips = Path.Combine(s_frontClips, "Trips"), studio = Path.Combine(s_frontClips, "Studio");
        string[] all = Videos(s_frontClips), onTrips = Videos(trips), inStudio = Videos(studio);
        if (all.Length != 5 || onTrips.Length != 3 || inStudio.Length != 2)
            throw new InvalidOperationException($"wanted 5 videos in {s_frontClips}, 3 in Trips and 2 in Studio; there are {all.Length}, {onTrips.Length} and {inStudio.Length}");

        // The pointer lights up what it rests on: it waits in a corner of the screen.
        Win32.GetCursorPos(out Win32.Point pointer);
        Win32.Rect monitor = Win32.MonitorOf(window.Hwnd).Monitor;
        Input.SetCursorPos(monitor.Left, monitor.Top + monitor.Height / 2);
        try
        {
            // A volume that looks normal, and yet no sound: the player itself is muted. (Nothing is played here anyway.)
            Ui(() => { window.Bar.Volume.Volume = 0.8; player.Muted = true; });
            Set(s => s with { Theme = AppTheme.Dark, Accent = Accent.Sandstone, Bar = BarParts.Default });

            MainPicture(all);
            ListsPicture(onTrips, inStudio);
            SettingsPictures();
            StepPicturesForGif(onTrips[0]);
        }
        finally { Input.SetCursorPos(pointer.X, pointer.Y); }
    }

    static string[] Videos(string folder) => Directory.Exists(folder) ? [.. Directory.GetFiles(folder, "*.mp4").Order()] : [];

    static string? PrivateIn(string text) => s_private.FirstOrDefault(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));

    void MainPicture(string[] all)
    {
        SizeTo(1440, 810);
        OpenVideo(all.First(v => Path.GetFileName(v).StartsWith("Harbour")));
        Ui(() =>
        {
            foreach (string video in all.Where(v => Path.GetFileName(v)[0] is 'H' or 'R')) window.Shelf.Like(video, LengthOf(video));
        });
        GoTo(player.FrameCount / 2);
        Expect(Until(() => window.Side.FolderRows.Count == 5 && window.Side.FolderRows.All(r => r.Duration != "") && window.Side.LikedRows.Count == 2), "all five videos and their lengths are in the folder list");
        NoNotice();
        FrontPicture("main", window);
    }

    void ListsPicture(string[] trips, string[] studio)
    {
        string Clip(string name) => trips.Concat(studio).First(v => Path.GetFileName(v).StartsWith(name));
        string harbour = Clip("Harbour"), ride = Clip("Morning"), roof = Clip("Rooftop"), table = Clip("Workshop"), dance = Clip("Dance");
        WorkspaceStore store = window.Workspaces;
        Ui(() =>
        {
            store.Update(Workspace.DefaultId, w => w with { Name = "Home", Icon = WorkspaceIcon.Home });
            string work = store.Create("Work")!.Id;
            store.Update(work, w => w with { Icon = WorkspaceIcon.Film, Colour = Accent.Teal });
            string reference = store.Create("Reference")!.Id;
            store.Update(reference, w => w with { Icon = WorkspaceIcon.Eye, Colour = Accent.Lavender });
        });
        Set(s => s with { WorkspacesOn = true, Tags = s.Tags.WithName(0, "Keep").WithName(1, "Colour").WithName(2, "Sound").WithName(3, "Later") });
        SwitchTo("Work");
        Ui(() => Thumb(window.Side.WidthGrip, 60, 0)); // room for the longer note

        string best = Ui(() =>
        {
            foreach (string video in new[] { dance, harbour, ride }) window.Shelf.Like(video, LengthOf(video));
            string first = List("Best takes", harbour, dance, ride, table);
            List("To review", roof, dance);
            List("Colour reference", table, harbour, roof);
            window.Notes.Set(harbour, "Check the reflection at 0:12");
            window.Notes.Set(dance, "Second take is sharper");
            foreach (var (video, tag) in new[] { (harbour, 0), (harbour, 1), (dance, 0), (ride, 2), (roof, 3), (table, 1) }) window.Tags.Set(video, tag, true);
            return first;
        });
        Click(Ui(() => window.Side.TabStrip.TabButtons[1]));
        Ui(() => window.Side.OpenPlaylists = [best]);
        Settle();
        ClickRow(() => window.Side.PlaylistsList.RowOf(window.Side.TreeRows.First(r => r.Kind == RowKind.Video && r.Path == ride)));
        Opened(ride);
        GoTo(player.FrameCount / 2);
        Expect(Until(() => window.Side.Playing == PlaySource.Playlist(best) && window.Side.FolderRows.All(r => r.Duration != "")) && Ui(() => window.Side.TreeRows.Count(r => r.HasNote) == 2 && window.Side.TreeRows.Count == 7),
            "in the workspace Work: three playlists, one of them open and played from, two of its videos with a note");
        NoNotice();
        FrontPicture("lists", window);

        string List(string name, params string[] videos)
        {
            string id = window.Playlists.CreateAndAdd(name, videos[0], LengthOf(videos[0]))!.Id;
            foreach (string video in videos.Skip(1)) window.Playlists.Add(id, video, LengthOf(video));
            return id;
        }
    }

    static TimeSpan? LengthOf(string video) => VideoIndex.ReadDuration(video, CancellationToken.None);

    /// The settings window by itself: its text stays readable at the size the front page shows it.
    void SettingsPictures()
    {
        Ui(() => window.Run(PlayerAction.Settings));
        SettingsWindow settings = Ui(() => window.OpenSettingsWindow!);
        Ui(() => { settings.Open(SettingsSection.Appearance); settings.OpenBarSetup(); });
        Settle();
        Ui(() => settings.BarPage.Point(BarPart.ClipOptions)); // as with the pointer on that line
        Expect(Ui(() => settings.BarPreview.Tint) == BarTint.Removed, "the preview shows in red what would go");
        FrontPicture("bar-setup", settings, height: 470); // the rest of the page is empty
        Ui(() => settings.BarPage.Point(null));

        Ui(() => settings.Open(SettingsSection.Appearance));
        FrontPicture("settings", settings);

        Ui(() => settings.Open(SettingsSection.KeyboardShortcuts));
        Settle();
        Ui(() => settings.ScrollArea.ScrollToEnd()); // the drawing of the mouse is at the end
        Settle();
        Ui(() => // back a little, so that the first line in view is a whole one
        {
            KeyLine first = ((KeysSection)settings.View(SettingsSection.KeyboardShortcuts)).Line(PlayerAction.LoopRange);
            settings.ScrollArea.ScrollToVerticalOffset(settings.ScrollArea.VerticalOffset + first.TranslatePoint(new Point(), settings.ScrollArea).Y + 3); // + 3: the note at the end just fits
        });
        FrontPicture("keys", settings);
        Ui(settings.Close);
        Settle();
    }

    void StepPicturesForGif(string video)
    {
        Set(s => s with { WorkspacesOn = false, Bar = BarParts.Default with { FrameStamp = true } });
        SizeTo(960, 680); // the video fills its place
        if (Ui(() => window.Side.IsVisible)) Ui(() => window.Run(PlayerAction.SideMenu));
        OpenVideo(video);
        WaitForCache();
        Expect(ToFront(), "the main window has the keyboard");
        int from = player.FrameCount / 2;
        GoTo(from);
        NoNotice();
        for (int i = 0; i < StepPictures; i++)
        {
            Tap(NextKey);
            int wanted = from + i + 1;
            if (!Until(() => player.ShownFrame == wanted && Bar.Readout.Label == player.Label(wanted), 5)) throw new TimeoutException($"step {i}: frame {player.ShownFrame} instead of {wanted}");
            FrontPicture($"step-{i:000}", window, wait: 80);
        }
        Shows(from + StepPictures, $"{StepPictures} steps with the key");
    }

    /// The main window at this size, in the middle of the screen. The numbers are those at 100 % scaling.
    void SizeTo(int width, int height)
    {
        double scale = Ui(() => VisualTreeHelper.GetDpi(window).DpiScaleX);
        int w = (int)(width * scale), h = (int)(height * scale);
        Win32.Rect work = Win32.MonitorOf(window.Hwnd).Work;
        Win32.SetWindowPos(window.Hwnd, 0, work.Left + (work.Width - w) / 2, work.Top + (work.Height - h) / 2, w, h, Win32.SwpNoZOrder | Win32.SwpNoActivate);
        Settle();
    }

    /// One window alone, cut to what one sees of it (Windows counts an invisible edge as part of it), in the pixels of the screen.
    /// <param name="height">Only this much from the top, at 100 % scaling; 0 = all of it.</param>
    void FrontPicture(string name, Window of, int wait = 400, int height = 0)
    {
        Settle();
        Thread.Sleep(wait);
        Settle();
        if (Ui(() => TextsIn(of).FirstOrDefault(t => PrivateIn(t) != null)) is { } text)
        {
            Expect(false, $"{name}.png is not made: \"{PrivateIn(text)}\" can be read in it, in \"{text}\"");
            return;
        }
        BitmapSource picture = Ui(() =>
        {
            IntPtr hwnd = new WindowInteropHelper(of).Handle;
            Win32.GetWindowRect(hwnd, out Win32.Rect r);
            var corner = new Win32.Point();
            Win32.ClientToScreen(hwnd, ref corner);
            Win32.GetClientRect(hwnd, out Win32.Rect client);
            BitmapSource frame = Picture(hwnd);
            double dpi = 96 * VisualTreeHelper.GetDpi(of).DpiScaleX;
            var content = new RenderTargetBitmap(client.Width, client.Height, dpi, dpi, PixelFormats.Pbgra32);
            content.Render(of);
            var drawing = new DrawingVisual();
            using (DrawingContext dc = drawing.RenderOpen())
            {
                dc.DrawImage(frame, new Rect(0, 0, r.Width, r.Height));
                dc.DrawImage(content, new Rect(corner.X - r.Left, corner.Y - r.Top, client.Width, client.Height));
                if (of == window && window.Video.IsVisible)
                {
                    Win32.Rect v = VideoRect();
                    dc.DrawImage(new CroppedBitmap(frame, new Int32Rect(v.Left - r.Left, v.Top - r.Top, v.Width, v.Height)), new Rect(v.Left - r.Left, v.Top - r.Top, v.Width, v.Height));
                }
            }
            var whole = new RenderTargetBitmap(r.Width, r.Height, 96, 96, PixelFormats.Pbgra32);
            whole.Render(drawing);
            const int extendedFrameBounds = 9;
            if (DwmGetWindowAttribute(hwnd, extendedFrameBounds, out Win32.Rect seen, Marshal.SizeOf<Win32.Rect>()) < 0) seen = r;
            var cut = new CroppedBitmap(whole, new Int32Rect(seen.Left - r.Left, seen.Top - r.Top, seen.Width, height == 0 ? seen.Height : (int)(height * dpi / 96)));
            cut.Freeze();
            return cut;
        });
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
        using (FileStream file = File.Create(Path.Combine(s_frontOut, name + ".png"))) encoder.Save(file);
        Line($"  picture {name}.png, {picture.PixelWidth} x {picture.PixelHeight}");
    }

    /// The text of everything on show in a window: WPF's own text and the kit's (EllipsisText, MonoText), which all have a property Text.
    static IEnumerable<string> TextsIn(Window of) => Find<FrameworkElement>(of).Where(e => e.IsVisible)
        .Select(e => e.GetType().GetProperty("Text", typeof(string))?.GetValue(e) as string).OfType<string>().Append(of.Title);
}
