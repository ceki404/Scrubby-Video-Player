using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FramePlayer.Core;
using FramePlayer.Ui;

namespace FramePlayer.Testing;

/// Pictures of the whole real window: frame, caption buttons, Mica and video as Windows composes them (PrintWindow).
/// While the PC is locked, Windows does not take WPF's drawing, so that is rendered separately and laid between.
sealed partial class AppTest
{
    string _shotFolder = Path.Combine(AppTestRunner.Out, "shots");

    BitmapSource Picture(IntPtr hwnd)
    {
        Win32.GetWindowRect(hwnd, out Win32.Rect r);
        IntPtr screen = Input.GetDC(0), dc = Input.CreateCompatibleDC(screen), bitmap = Input.CreateCompatibleBitmap(screen, r.Width, r.Height);
        IntPtr old = Input.SelectObject(dc, bitmap);
        const uint renderFullContent = 2;
        bool ok = Input.PrintWindow(hwnd, dc, renderFullContent);
        Input.SelectObject(dc, old);
        BitmapSource picture = Imaging.CreateBitmapSourceFromHBitmap(bitmap, 0, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
        var opaque = new FormatConvertedBitmap(picture, PixelFormats.Bgr32, null, 0);
        opaque.Freeze();
        Input.DeleteObject(bitmap);
        Input.DeleteDC(dc);
        Input.ReleaseDC(0, screen);
        if (!ok) Line("  (PrintWindow refused)");
        return opaque;
    }

    /// The main window, with other windows of the program laid over it where they stand.
    void Shot(string name, params Window?[] over)
    {
        Settle();
        Thread.Sleep(400);
        Settle();
        Win32.Rect all = WindowRect();
        RenderTargetBitmap whole = Ui(() =>
        {
            var drawing = new DrawingVisual();
            using (DrawingContext dc = drawing.RenderOpen())
            {
                    foreach (Window w in over.OfType<Window>().Prepend(window))
                    {
                        IntPtr hwnd = new WindowInteropHelper(w).Handle;
                        Win32.GetWindowRect(hwnd, out Win32.Rect r);
                        var corner = new Win32.Point();
                        Win32.ClientToScreen(hwnd, ref corner);
                        Win32.GetClientRect(hwnd, out Win32.Rect client);
                        BitmapSource frame = Picture(hwnd);
                        if (!w.AllowsTransparency) dc.DrawImage(frame, new Rect(r.Left - all.Left, r.Top - all.Top, r.Width, r.Height));
                        double dpi = 96 * VisualTreeHelper.GetDpi(w).DpiScaleX;
                        var content = new RenderTargetBitmap(client.Width, client.Height, dpi, dpi, PixelFormats.Pbgra32);
                        content.Render(w);
                        dc.DrawImage(content, new Rect(corner.X - all.Left, corner.Y - all.Top, client.Width, client.Height));
                        if (w != window || !window.Video.IsVisible) continue;
                        Win32.Rect v = VideoRect();
                        dc.DrawImage(new CroppedBitmap(frame, new Int32Rect(v.Left - r.Left, v.Top - r.Top, v.Width, v.Height)),
                            new Rect(v.Left - all.Left, v.Top - all.Top, v.Width, v.Height));
                    }
                // The … menu is a window of its own, above the video.
                if (window.More.IsOpen && PresentationSource.FromVisual(window.MoreMenu) is HwndSource menu)
                {
                    Win32.GetWindowRect(menu.Handle, out Win32.Rect r);
                    double dpi = 96 * VisualTreeHelper.GetDpi(window).DpiScaleX;
                    var content = new RenderTargetBitmap(r.Width, r.Height, dpi, dpi, PixelFormats.Pbgra32);
                    content.Render(menu.RootVisual);
                    dc.DrawImage(content, new Rect(r.Left - all.Left, r.Top - all.Top, r.Width, r.Height));
                }
            }
            var bitmap = new RenderTargetBitmap(all.Width, all.Height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(drawing);
            bitmap.Freeze();
            return bitmap;
        });
        Directory.CreateDirectory(_shotFolder);
        var encoder = new PngBitmapEncoder { Frames = { BitmapFrame.Create(whole) } };
        using FileStream file = File.Create(Path.Combine(_shotFolder, name + ".png"));
        encoder.Save(file);
        Line($"  picture {name}.png, {all.Width} x {all.Height}");
    }

    void Shots()
    {
        Opened();
        GoTo(137);
        Until(() => window.Side.FolderRows.Count == 20 && window.Side.FolderRows.All(r => r.Duration != ""));
        Shot("02-video-open");

        // Liked videos, one of them gone.
        string folder = Path.Combine(Work, "liked");
        Directory.CreateDirectory(folder);
        string here = Path.Combine(folder, "holiday at the lake.mp4"), gone = Path.Combine(folder, "deleted clip.mp4");
        foreach (string file in new[] { here, gone }) File.Copy(AppTestRunner.Clip, file, true);
        Ui(() => { window.Shelf.Like(here, TimeSpan.FromSeconds(30)); window.Shelf.Like(gone, TimeSpan.FromSeconds(30)); });
        File.Delete(gone);
        window.Shelf.RecheckAsync().Wait();
        Shot("09-missing-liked");

        Tap('S');
        Until(() => window.TopBar.Notices.Current?.Text == "Frame saved");
        Shot("06-notice");
        Tap(Comma, ctrl: true);
        Ui(() => window.OpenSettingsWindow!.Open(SettingsSection.Saving));
        Shot("07-settings-saving", Ui(() => window.OpenSettingsWindow));
        Ui(() => window.OpenSettingsWindow!.Open(SettingsSection.KeyboardShortcuts));
        Shot("08-settings-keys", Ui(() => window.OpenSettingsWindow));
        Ui(() => window.OpenSettingsWindow!.Close());

        Tap('B');
        Shot("03-side-menu-hidden");
        Tap('B');
        Win32.Rect before = WindowRect();
        double scale = Ui(() => VisualTreeHelper.GetDpi(window).DpiScaleX);
        Win32.SetWindowPos(window.Hwnd, 0, 0, 0, (int)(640 * scale), (int)(480 * scale), Win32.SwpNoMove | Win32.SwpNoZOrder | Win32.SwpNoActivate);
        Shot("04-narrow");
        Win32.SetWindowPos(window.Hwnd, 0, 0, 0, before.Width, before.Height, Win32.SwpNoMove | Win32.SwpNoZOrder | Win32.SwpNoActivate);
        Settle();

        Tap(FullscreenKey);
        Shot("05a-fullscreen-clean", Ui(() => window.FullscreenNotice));
        Tap('H');
        Shot("05-fullscreen-controls");
        Tap('H');
        Tap(Esc);
        Ui(() => window.WindowState = WindowState.Maximized);
        Shot("10-maximised");
        Ui(() => window.WindowState = WindowState.Normal);
        Settle();
        Ui(() => window.Open(Path.Combine(AppTestRunner.Root, "testclips", "formats", "README.txt")));
        Until(() => window.Message.TitleText.StartsWith("Can't"));
        Shot("11-cannot-open");
    }

    /// The window as 1.0.0 looks, for a person to compare with DESIGN.md: into app\out\shots.
    void Pictures()
    {
        _shotFolder = AppTestRunner.Pictures;
        Opened();
        WaitForCache();
        GoTo(437);
        Until(() => window.Side.FolderRows.Count > 1 && window.Side.FolderRows.All(r => r.Duration != ""));
        Set(s => s with { Bar = BarParts.Default });
        Ui(() => window.Shelf.Like(TestClips("av", "av_720p30_noaudio.mp4"), TimeSpan.FromSeconds(10)));
        Settle();
        Shot("1-dark-default");
        Set(s => s with { Theme = AppTheme.Light });
        Shot("2-light");

        Set(s => s with { Theme = AppTheme.Dark, Bar = new BarParts(true, true, true, true), Repeat = RepeatMode.All });
        string open = Ui(() => window.OpenPath!);
        Ui(() =>
        {
            string id = window.Playlists.CreateAndAdd("Slow motion", open)!.Id;
            window.Playlists.Add(id, TestClips("av", "av_720p30_noaudio.mp4"));
            window.Playlists.CreateAndAdd("To cut", TestClips("av", "av_720p30_vp9_opus51.webm"));
            window.Tags.Set(open, 0, true);
            window.Tags.Set(TestClips("av", "av_720p30_noaudio.mp4"), 1, true);
        });
        Tap('L');
        Win32.Rect v = VideoRect();
        Wheel(3, v.Width / 2, v.Height / 2, false);
        VideoMouse(Win32.WmLeftDown, 200, 200); VideoMouse(Win32.WmMouseMove, 240, 225, 1); VideoMouse(Win32.WmLeftUp, 240, 225);
        GoTo(300); Tap(LeftBracket);
        GoTo(520); Tap(RightBracket);
        GoTo(437);
        NoNotice();
        Shot("3-all-bar-parts-loop-range");

        Click(Bar.MoreButton);
        Tap(Down);
        Expect(Ui(() => window.More.IsOpen), "the … menu is open for its picture");
        Shot("4-more-menu");
        Tap(Esc);
        Click(Ui(() => window.Side.TabStrip.TabButtons[1]));
        Ui(() => window.Side.OpenPlaylists = [window.Playlists.Items[0].Id]);
        Settle();
        Shot("4b-playlists-tab");

        Tap(Comma, ctrl: true);
        SettingsWindow settings = Ui(() => window.OpenSettingsWindow!);
        Ui(() => { settings.Open(SettingsSection.Appearance); settings.OpenBarSetup(); });
        Settle();
        Ui(() => settings.BarPage.Point(BarPart.ClipOptions));
        Shot("5-settings-control-bar-setup-hover", settings);
        Ui(() => settings.BarPage.Point(null));
        Ui(() => settings.Open(SettingsSection.Performance));
        Shot("6-settings-performance", settings);
        Ui(settings.Close);
        Expect(Directory.GetFiles(_shotFolder, "*.png").Length >= 7, $"pictures are in {_shotFolder}");
    }
}
