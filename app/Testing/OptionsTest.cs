using System.Diagnostics;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows.Input;
using System.Windows.Threading;
using FramePlayer.Core;
using FramePlayer.Engine;
using FramePlayer.Ui;

namespace FramePlayer.Testing;

/// Tests for the view as a value, the "view in HDR" setting and the save modes:
///   --viewstate        read the view and set it back, the resets, pan and zoom switched off
///   --hdrview DIR      "view in HDR" off shows the pixels of the saved standard picture; flipping it while
///                      paused, playing and stepping
///   --savemodes DIR    standard / HDR / both, 8 and 16 bits: files, names, bit depths, contents, failures
///   --saveboth DIR     are steps late while both pictures are saved?
sealed class OptionsTest(BareWindow window, TestHooks test)
{
    public static bool ViewState;
    public static string? HdrViewDir, ModesDir, BothDir;
    public static bool Any => ViewState || (HdrViewDir ?? ModesDir ?? BothDir) != null;

    public static bool TakeSwitch(string[] args, ref int i)
    {
        switch (args[i])
        {
            case "--viewstate": ViewState = true; return true;
            case "--hdrview": HdrViewDir = Path.GetFullPath(args[++i]); return true;
            case "--savemodes": ModesDir = Path.GetFullPath(args[++i]); return true;
            case "--saveboth": BothDir = Path.GetFullPath(args[++i]); return true;
            default: return false;
        }
    }

    readonly Player _player = window.Player;
    readonly string _path = window.Player.Index!.Path;
    int _viewChanges;

    public void Run()
    {
        test.Line(test.FileInfo());
        test.Line();
        _player.ViewChanged += () => Interlocked.Increment(ref _viewChanges);
        if (ViewState) CheckViewState();
        if (HdrViewDir != null) CheckHdrView(Fresh(HdrViewDir));
        if (ModesDir != null) CheckModes(ModesDir);
        if (BothDir != null) CheckBoth(BothDir);
    }

    static string Fresh(string folder, params string[] names)
    {
        string path = Path.Combine([folder, .. names]);
        if (Directory.Exists(path)) foreach (string file in Directory.GetFiles(path, "*.png")) File.Delete(file);
        Directory.CreateDirectory(path);
        return path;
    }

    /// Everything posted to the window so far has been handled, and the events that followed have arrived.
    void Settle()
    {
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
        Thread.Sleep(30);
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
    }

    // ---- the view as a value ----

    /// A real wheel message to the video, as Windows sends it; x and y in the video's own pixels.
    void Wheel(int notches, int x, int y)
    {
        var at = new Win32.Point { X = x, Y = y };
        Win32.ClientToScreen(window.Video.Handle, ref at);
        Win32.PostMessage(window.Video.Handle, Win32.WmMouseWheel, unchecked((notches * 120) << 16), (at.Y << 16) | (at.X & 0xFFFF));
        Settle();
    }

    /// A real drag with the left button.
    void Drag(int x, int y, int dx, int dy)
    {
        IntPtr video = window.Video.Handle;
        Win32.PostMessage(video, Win32.WmLeftDown, 1, (y << 16) | x);
        for (int i = 1; i <= 5; i++) Win32.PostMessage(video, Win32.WmMouseMove, 1, ((y + dy * i / 5) << 16) | (x + dx * i / 5));
        Win32.PostMessage(video, Win32.WmLeftUp, 0, ((y + dy) << 16) | (x + dx));
        Settle();
    }

    void CheckViewState()
    {
        test.Line("The view as a value:");
        int frame = _player.FrameCount / 2;
        test.GoTo(frame);
        _player.ResetView();
        Settle();
        Placement whole = _player.Placement;
        byte[] wholePicture = test.Capture(frame, asShownInWindow: true).Bgrx;
        int centreX = (int)(whole.X + whole.W / 2), centreY = (int)(whole.Y + whole.H / 2);

        // What the user does counts as a touch, each kind by itself.
        ViewTouches t0 = _player.ViewTouches;
        Wheel(3, centreX - 100, centreY + 40);
        ViewTouches t1 = _player.ViewTouches;
        Drag(centreX, centreY, 130, -70);
        ViewTouches t2 = _player.ViewTouches;
        _player.RotateCw();
        ViewTouches t3 = _player.ViewTouches;
        View user = _player.View;
        test.Expect(t1 == t0 with { Zoom = t0.Zoom + 1 } && t2.Zoom == t1.Zoom && t2.Pan > t1.Pan && t2.Rotation == t1.Rotation && t3 == t2 with { Rotation = t2.Rotation + 1 },
            $"wheel, drag and rotate key count as the user's zoom, pan and rotation: {t0} -> {t1} -> {t2} -> {t3}");
        test.Expect(user.Scale > 0 && (user.PanX != 0 || user.PanY != 0) && user.Rotation == 90, $"the view after them: {user}");

        // Read, change, set back
        Placement placed = _player.Placement;
        byte[] picture = test.Capture(frame, asShownInWindow: true).Bgrx;
        _player.ResetView();
        Settle();
        int events = _viewChanges;
        _player.SetView(user);
        Settle();
        test.Expect(_player.View == user && _player.Placement == placed && _viewChanges == events + 1, "SetView puts back exactly the view that was read (same numbers, same place in the window), ViewChanged raised once");
        test.Expect(test.Capture(frame, asShownInWindow: true).Bgrx.AsSpan().SequenceEqual(picture), "  and the window shows the same picture again, byte for byte");
        _player.SetView(user);
        Settle();
        test.Expect(_viewChanges == events + 1, "  setting the view it already has raises nothing");
        bool exact = true;
        int tried = 0;
        foreach (double scale in new[] { 0, 0.37, 1, 2.5, 7.123456789012345, 32 })
            foreach (var (x, y) in new[] { (0.0, 0.0), (123.456789, -77.7), (-1e4, 3e3) })
                foreach (int rotation in new[] { 0, 90, 180, 270 })
                {
                    var view = new View(scale, x, y, rotation);
                    _player.SetView(view);
                    exact &= _player.View == view;
                    tried++;
                }
        test.Expect(exact, $"  {tried} other views (fit to 3200 %, any pan, all four rotations) come back from View exactly as set");
        _player.SetView(new View(double.NaN, double.PositiveInfinity, 5, 450 + 37));
        test.Expect(_player.View == new View(0, 0, 5, 90), $"  nonsense is brought into line: {_player.View}");
        test.Expect(_player.ViewTouches == t3, "  none of this counts as the user's doing");

        // The resets
        _player.SetView(user);
        _player.ResetPan();
        bool pan = _player.View == user with { PanX = 0, PanY = 0 };
        _player.SetView(user);
        _player.ResetZoom();
        bool zoom = _player.View == new View(0, 0, 0, user.Rotation);
        _player.SetView(user);
        _player.ResetPanAndZoom();
        bool panAndZoom = _player.View == new View(0, 0, 0, user.Rotation) && _player.IsPanReset && _player.IsZoomReset;
        _player.SetView(user);
        _player.ResetView();
        Settle();
        bool all = _player.View == default && _player.Placement == whole;
        test.Expect(pan, "reset pan: centred, zoom and rotation kept");
        test.Expect(zoom && panAndZoom, "reset pan and zoom: the whole picture, centred, rotation kept");
        test.Expect(all && test.Capture(frame, asShownInWindow: true).Bgrx.AsSpan().SequenceEqual(wholePicture),
            $"reset zoom, pan and rotation: the whole picture as the file wants it shown (file rotation {_player.Index!.RotationCw}), byte-identical to the picture straight after opening");
        test.Expect(_player.ViewTouches == t3, "  the resets do not count as the user's doing");

        // Pan and zoom switched off
        _player.SetView(user);
        Settle();
        events = _viewChanges;
        _player.PanZoomEnabled = false;
        Settle();
        test.Expect(_player.View == new View(0, 0, 0, user.Rotation) && _viewChanges == events + 1, "pan and zoom switched off while zoomed in: back to the whole picture at once (rotation kept), ViewChanged raised");
        View off = _player.View;
        Placement offPlaced = _player.Placement;
        byte[] offPicture = test.Capture(frame, asShownInWindow: true).Bgrx;
        Wheel(4, centreX - 50, centreY);
        Wheel(-2, centreX, centreY);
        Drag(centreX, centreY, 200, 100);
        _player.ZoomAt(3, 10, 10);
        _player.Pan(50, 50);
        Settle();
        test.Expect(_player.View == off && _player.Placement == offPlaced && _viewChanges == events + 1 && _player.ViewTouches == t3
            && test.Capture(frame, asShownInWindow: true).Bgrx.AsSpan().SequenceEqual(offPicture),
            "  wheel up, wheel down, a drag and direct zoom and pan requests: ignored, no event, the same whole picture on screen");
        _player.RotateCw();
        Settle();
        test.Expect(_player.View == new View(0, 0, 0, 180) && _player.ViewTouches.Rotation == t3.Rotation + 1, "  rotation still works");
        _player.SetView(user);
        test.Expect(_player.View == new View(0, 0, 0, 90), "  SetView takes only the rotation");
        VideoIndex before = _player.Index!;
        _player.Open(_path);
        TestHooks.WaitUntil(() => _player.Index is { } now && now != before && _player.ShownFrame >= 0, "opening the file");
        Wheel(4, centreX, centreY);
        test.Expect(!_player.PanZoomEnabled && _player.View == default, "  still off after another file was opened");
        _player.PanZoomEnabled = true;
        Wheel(4, centreX, centreY);
        test.Expect(_player.View.Scale > 0, "  switched on again: the wheel zooms");
        _player.ResetView();
        test.Line();
    }

    // ---- view in HDR ----

    /// The window's pixels inside the picture as 8-bit values with decimals, next to the same pixels of a saved
    /// standard picture. On an HDR screen the window holds light (1 = 80 nits): a standard-colour value v is
    /// shown as v^2.2 times the brightness Windows gives SDR white, exactly as an SDR video is.
    static (double Worst, double Average, int Pixels) Difference(WindowPicture shown, Placement place, int w, int h, byte[] rgb, int bits)
    {
        double worst = 0, sum = 0;
        int pixels = 0, bytes = bits / 8;
        for (int y = Math.Max(0, (int)place.Y); y < Math.Min(shown.Height, (int)place.Y + h); y++)
            for (int x = Math.Max(0, (int)place.X); x < Math.Min(shown.Width, (int)place.X + w); x++, pixels++)
                for (int c = 0; c < 3; c++)
                {
                    double value = shown.Rgb[(y * shown.Width + x) * 3 + c];
                    if (shown.Hdr) value = Math.Pow(Math.Max(value, 0) * 80 / shown.SdrWhiteNits, 1 / 2.2);
                    int at = (((y - (int)place.Y) * w + x - (int)place.X) * 3 + c) * bytes;
                    double saved = bits == 8 ? rgb[at] : (rgb[at] | rgb[at + 1] << 8) / 257.0;
                    double d = Math.Abs(value * 255 - saved);
                    (worst, sum) = (Math.Max(worst, d), sum + d);
                }
        return (worst, sum / Math.Max(1, pixels * 3), pixels);
    }

    void CheckHdrView(string folder)
    {
        VideoIndex index = _player.Index!;
        test.Line($"View in HDR (video is {(index.IsHdr ? "HDR" : "not HDR")}, screen {(_player.Hdr ? "HDR" : "SDR")}):");
        int frame = _player.FrameCount / 2;
        test.GoTo(frame);
        // 100 %: one video pixel is one screen pixel, so the window can be compared with the file pixel by pixel.
        _player.SetView(new View(1, 0, 0, 0));
        Placement place = _player.Placement;
        WindowPicture on = _player.ReadWindow().Result!;
        _player.ViewInHdr = false;
        WindowPicture off = _player.ReadWindow().Result!;
        FrameSave save8 = _player.SaveFrame(SavePictures.Standard, 8, folder, folder).Result, save16 = _player.SaveFrame(SavePictures.Standard, 16, folder, folder).Result;
        var (w, h, rgb8) = SaveTest.ReadWpf(save8.Pictures[0].Path!);
        byte[] rgb16 = SaveTest.ReadWpf(save16.Pictures[0].Path!).Rgb;
        bool actualSize = Math.Abs(place.W - w) < 0.001 && Math.Abs(place.H - h) < 0.001; // a video smaller than the window cannot be shown at 100 %: it always fills it
        var d16 = actualSize ? Difference(off, place, w, h, rgb16, 16) : default;
        var d8 = actualSize ? Difference(off, place, w, h, rgb8, 8) : default;
        float top = 0, topOn = 0;
        foreach (float v in off.Rgb) top = Math.Max(top, v);
        foreach (float v in on.Rgb) topOn = Math.Max(topOn, v);
        bool differs = !on.Rgb.AsSpan().SequenceEqual(off.Rgb);
        test.Line($"  frame {frame} at 100 %, window {off.Width}x{off.Height} ({(off.Hdr ? $"HDR buffer, SDR white {off.SdrWhiteNits:F0} nits" : "8-bit buffer")}), {d16.Pixels} pixels compared");
        // The window's HDR buffer keeps 11 bits behind the leading one; through the 2.2 curve that is well under 0.1 of
        // an 8-bit step. The 8-bit file adds its own rounding of up to 0.6 of a step (Direct3D's tolerance).
        if (actualSize)
        {
            test.Expect(d16.Pixels > 100_000 && d16.Worst <= 0.25, $"off: the window against the saved 16-bit standard picture: largest difference {d16.Worst:F3} of 255 (limit 0.25), average {d16.Average:F4}");
            test.Expect(d8.Worst <= 0.75, $"off: against the saved 8-bit standard picture: largest difference {d8.Worst:F3} of 255 (limit 0.75: the rounding in the 8-bit file), average {d8.Average:F4}");
        }
        else test.Line("  (the video is smaller than the window, so it cannot be shown pixel for pixel: no comparison with the saved picture)");
        if (index.IsHdr && off.Hdr)
        {
            test.Expect(differs && top <= off.SdrWhiteNits / 80 * 1.001, $"off: nothing brighter than SDR white ({top * 80:F0} nits at most); on: up to {topOn * 80:F0} nits");
            test.Expect(_player.WindowDrawn.Mode == 5, "off: the window is drawn as standard colours on the HDR screen");
        }
        else test.Expect(!differs, "the setting changes nothing here: the window holds the same values either way");
        _player.ViewInHdr = true;
        test.Expect(_player.ReadWindow().Result!.Rgb.AsSpan().SequenceEqual(on.Rgb), "on again: the window holds exactly the values it had before");
        _player.ResetView();
        Thread.Sleep(200);

        // Paused: the picture changes at once, the frame does not.
        int mode = _player.WindowDrawn.Mode;
        bool redrawn = true, still = true;
        double slowest = 0;
        for (int i = 0; i < 20; i++)
        {
            int draws = _player.WindowDrawn.Draws;
            long before = Stopwatch.GetTimestamp();
            _player.ViewInHdr = i % 2 != 0;
            TestHooks.WaitUntil(() => _player.WindowDrawn.Draws > draws, "the redraw", 2);
            slowest = Math.Max(slowest, Stopwatch.GetElapsedTime(before).TotalMilliseconds);
            redrawn &= !index.IsHdr || !_player.Hdr || _player.WindowDrawn.Mode == (i % 2 != 0 ? mode : 5);
            still &= _player.ShownFrame == frame && _player.CurrentFrame == frame && !_player.IsPlaying;
            Thread.Sleep(20);
        }
        test.Expect(redrawn && still, $"paused, flipped 20 times: each time the window is drawn afresh the other way (at most {slowest:F1} ms later), the frame stays {frame}, no reopening");

        // Playing
        _player.Muted = true;
        Sound sound = _player.Sound!;
        foreach (bool flipping in new[] { false, true })
        {
            test.GoTo(frame);
            TestHooks.WaitUntil(() => _player.Cache!.Idle, "the cache to fill", 90);
            WaitAlone();
            var shown = new List<(int Frame, double Late)>();
            (int skipped, int misses) = (_player.Skipped, _player.Misses);
            _player.StepDrawn = d => { long now = Stopwatch.GetTimestamp(); shown.Add((d.Frame, (sound.Time(now, out _) - index.TimeOf(d.Frame)) * 1000)); };
            _player.Play();
            int flips = Flip(flipping, 3, 50);
            _player.Pause();
            Thread.Sleep(50);
            _player.StepDrawn = null;
            var late = shown.Skip(1).Select(s => s.Late).Order().ToList();
            bool inOrder = shown.Zip(shown.Skip(1), (a, b) => b.Frame == a.Frame + 1).All(x => x);
            bool alone = Alone();
            test.Expect(inOrder && _player.Skipped == skipped && _player.Misses == misses,
                $"playing 3 s, {(flipping ? $"flipped {flips} times" : "not flipped (for comparison)")}: {shown.Count} frames, {(inOrder ? "every one in order" : "NOT in order")}, {_player.Skipped - skipped} skipped, {_player.Misses - misses} misses, {(alone ? "alone on the graphics card" : "NOT alone on the graphics card")}; shown after its time on the sound clock avg {late.Average():F2}, p95 {late[(int)(late.Count * 0.95)]:F2}, max {late[^1]:F2} ms");
        }

        // Held stepping
        test.Line("  held stepping, 4 s each. issued = step to draw call. late = issued after more than 5 ms.");
        _player.MeasureGpu = true;
        foreach (bool scrub in new[] { false, true })
            foreach (bool flipping in new[] { false, true })
            {
                test.GoTo(_player.FrameCount / 3);
                TestHooks.WaitUntil(() => _player.Cache!.Idle, "the cache to fill", 90);
                bool alone = WaitAlone();
                Thread.Sleep(500);
                var drawn = new List<DrawnStep>();
                int misses = _player.Misses, from = _player.CurrentFrame;
                _player.StepDrawn = drawn.Add;
                window.Dispatcher.Invoke(() => window.Commands.KeyDown(Key.Right, scrub, false));
                int flips = Flip(flipping, 4, 35);
                window.Dispatcher.Invoke(() => window.Commands.KeyUp(Key.Right));
                TestHooks.WaitUntil(() => _player.ShownFrame == _player.CurrentFrame, "the last step");
                Thread.Sleep(200);
                _player.StepDrawn = null;
                var issued = drawn.Select(d => d.Issued).Order().ToList();
                double p95 = issued[(int)Math.Ceiling(issued.Count * 0.95) - 1];
                int lateSteps = issued.Count(i => i > 5);
                bool unbroken = drawn.Select((d, i) => d.Frame == from + i + 1).All(x => x);
                test.Expect(unbroken && _player.Misses == misses && lateSteps == 0 && p95 < 2,
                    $"{(scrub ? "Ctrl 90/s" : "held 30/s")}, {(flipping ? $"flipped {flips} times" : "not flipped        ")}: {drawn.Count} steps, every frame in order, {_player.Misses - misses} misses, {lateSteps} late; issued avg {issued.Average():F2}, p95 {p95:F2}, max {issued[^1]:F2} ms; gpu max {drawn.Max(d => d.GpuDone):F2} ms; {(alone && Alone() ? "alone on the graphics card" : "NOT alone on the graphics card")}");
            }
        _player.MeasureGpu = false;
        _player.ViewInHdr = true;
        test.Line();

        int Flip(bool flipping, double seconds, int every)
        {
            int flips = 0;
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed.TotalSeconds < seconds)
            {
                Thread.Sleep(every);
                if (flipping) { _player.ViewInHdr = flips % 2 != 0; flips++; }
            }
            return flips;
        }
    }

    // ---- save modes ----

    static (int Bits, int ColourType, bool HdrMarked) PngKind(string path)
    {
        byte[] file = File.ReadAllBytes(path);
        return (file[24], file[25], file.AsSpan(0, Math.Min(file.Length, 4096)).IndexOf("cICP"u8) > 0);
    }

    static bool SameFile(string a, string b) => File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));

    static string[] Names(string folder) => [.. Directory.GetFiles(folder).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal)];

    void CheckModes(string root)
    {
        VideoIndex index = _player.Index!;
        bool hdrVideo = index.IsHdr;
        test.Line($"Save modes (video is {(hdrVideo ? "HDR" : "not HDR")}):");
        int frame = _player.FrameCount / 3;
        test.GoTo(frame);
        string stem = $"{Path.GetFileNameWithoutExtension(index.Path)}_{_player.Label(frame)}";
        var standard = new Dictionary<int, string>();
        string? hdrFile = null;
        foreach (SavePictures pictures in Enum.GetValues<SavePictures>())
            foreach (int bits in new[] { 8, 16 })
            {
                string std = Fresh(root, $"{pictures}{bits}", "standard"), hdr = Fresh(root, $"{pictures}{bits}", "hdr");
                FrameSave save = _player.SaveFrame(pictures, bits, std, hdr).Result;
                bool wantStandard = !hdrVideo || pictures != SavePictures.Hdr, wantHdr = hdrVideo && pictures != SavePictures.Standard;
                string[] inStd = Names(std), inHdr = Names(hdr);
                bool files = inStd.SequenceEqual(wantStandard ? [$"{stem}.png"] : []) && inHdr.SequenceEqual(wantHdr ? [$"{stem}_hdr.png"] : []);
                bool result = save.Frame == frame && save.AllSaved && save.Pictures.Select(p => p.Hdr).SequenceEqual(new[] { false, true }.Where(isHdr => isHdr ? wantHdr : wantStandard))
                    && save.Pictures.All(p => p.Path == Path.Combine(p.Hdr ? hdr : std, $"{stem}{(p.Hdr ? "_hdr" : "")}.png"));
                bool kinds = true, same = true;
                if (wantStandard && files)
                {
                    string path = Path.Combine(std, inStd[0]);
                    var kind = PngKind(path);
                    kinds &= kind == (bits, 2, false);
                    // The standard picture is the same file whatever else is saved with it.
                    if (standard.TryGetValue(bits, out string? first)) same &= SameFile(first, path); else standard[bits] = path;
                }
                if (wantHdr && files)
                {
                    string path = Path.Combine(hdr, inHdr[0]);
                    kinds &= PngKind(path) == (16, 2, true);
                    if (hdrFile != null) same &= SameFile(hdrFile, path); else hdrFile = path;
                }
                test.Expect(files && result && kinds && same,
                    $"{pictures,-8} {bits,2} bits: standard folder [{string.Join(", ", inStd)}], HDR folder [{string.Join(", ", inHdr)}]{(files && kinds ? $"; {(wantStandard ? $"standard picture {bits}-bit RGB" : "")}{(wantStandard && wantHdr ? ", " : "")}{(wantHdr ? "HDR picture 16-bit RGB marked as HDR (cICP)" : "")}" : " WRONG")}{(same ? "" : "; NOT the same file as in the other modes")}");
            }
        if (standard.Count == 2)
        {
            // The two depths are the same picture: the 16-bit one rounded gives the 8-bit one. Direct3D rounds to within
            // 0.6 of a step where exact rounding would be within 0.5 (D3D11_FLOAT32_TO_INTEGER_TOLERANCE_IN_ULP).
            byte[] eight = SaveTest.ReadWpf(standard[8]).Rgb, sixteen = SaveTest.ReadWpf(standard[16]).Rgb;
            double worst = 0;
            for (int i = 0; i < eight.Length; i++) worst = Math.Max(worst, Math.Abs(eight[i] - (sixteen[i * 2] | sixteen[i * 2 + 1] << 8) / 257.0));
            test.Expect(worst <= 0.61, $"the 8-bit standard picture is the 16-bit one rounded: largest difference {worst:F3} of 255 (limit 0.61: the graphics card's rounding)");
        }
        test.Line("  (what the pictures hold is checked against FFmpeg and BT.2100 by --savecompare and --savelevels, which use the same code)");

        // Names: never over a file that is there, and the two pictures of one press carry the same number.
        string both = Fresh(root, "names", "standard"), bothHdr = Fresh(root, "names", "hdr");
        var names = new List<string>();
        for (int i = 0; i < 3; i++) names.Add(Pair(_player.SaveFrame(SavePictures.Both, 8, both, bothHdr).Result));
        File.WriteAllText(Path.Combine(hdrVideo ? bothHdr : both, $"{stem}_4{(hdrVideo ? "_hdr" : "")}.png"), "someone else's");
        File.WriteAllText(Path.Combine(both, $"{stem}_5.png"), "someone else's");
        names.Add(Pair(_player.SaveFrame(SavePictures.Both, 8, both, bothHdr).Result));
        FrameSave[] burst = [.. Enumerable.Range(0, 5).Select(_ => _player.SaveFrame(SavePictures.Both, 16, both, bothHdr)).ToArray().Select(t => t.Result)];
        names.AddRange(burst.Select(Pair));
        string[] wanted = [.. new[] { "", "_2", "_3", "_6", "_7", "_8", "_9", "_10", "_11" }.Select(n => hdrVideo ? $"{stem}{n}.png + {stem}{n}_hdr.png" : $"{stem}{n}.png")];
        test.Expect(names.SequenceEqual(wanted), $"9 presses of 'both' on the same frame, with files of others in the way (_4 in the {(hdrVideo ? "HDR" : "standard")} folder, _5 in the standard folder): {string.Join("; ", names.Select(n => n.Replace(stem, "~")))}");
        test.Expect(File.ReadAllText(Path.Combine(both, $"{stem}_5.png")) == "someone else's" && Directory.GetFiles(both).Length + Directory.GetFiles(bothHdr).Length == (hdrVideo ? 20 : 11), "  the files of others are untouched, nothing else was written");
        string one = Fresh(root, "names", "one");
        test.Expect(Pair(_player.SaveFrame(SavePictures.Both, 8, one, one).Result) == (hdrVideo ? $"{stem}.png + {stem}_hdr.png" : $"{stem}.png") && Directory.GetFiles(one).Length == (hdrVideo ? 2 : 1), "one folder for both pictures: side by side, told apart by _hdr");

        // Both pictures show the same frame, also when the key is pressed during a scrub.
        string moving = Fresh(root, "moving", "standard"), movingHdr = Fresh(root, "moving", "hdr");
        test.GoTo(_player.FrameCount / 2);
        TestHooks.WaitUntil(() => _player.Cache!.Idle, "the cache to fill", 90);
        var saves = new List<(int Before, int After, Task<FrameSave> Task)>();
        window.Dispatcher.Invoke(() => window.Commands.KeyDown(Key.Right, true, false));
        // Small pictures: so many presses that some fall into the moment in which the next step is being drawn.
        (int presses, int pause) = index.Width <= 1280 ? (100, 12) : (12, 240);
        for (int i = 0; i < presses; i++)
        {
            Thread.Sleep(pause + i % 5);
            int before = _player.ShownFrame;
            Task<FrameSave> task = _player.SaveFrame(SavePictures.Both, 8, moving, movingHdr);
            saves.Add((before, _player.ShownFrame, task));
        }
        window.Dispatcher.Invoke(() => window.Commands.KeyUp(Key.Right));
        _player.WaitForSaves();
        TestHooks.WaitUntil(() => _player.ShownFrame == _player.CurrentFrame, "the last step");
        bool right = saves.All(s => s.Task.Result.AllSaved && (s.Task.Result.Frame == s.Before || s.Task.Result.Frame == s.After));
        bool labelled = saves.All(s => s.Task.Result.Pictures.All(p => Path.GetFileName(p.Path)!.StartsWith($"{Path.GetFileNameWithoutExtension(index.Path)}_{_player.Label(s.Task.Result.Frame)}")));
        string still = Fresh(root, "moving", "still"), stillHdr = Fresh(root, "moving", "still_hdr");
        bool identical = true;
        foreach (FrameSave moved in saves.Select(s => s.Task.Result).DistinctBy(s => s.Frame))
        {
            test.GoTo(moved.Frame);
            FrameSave standing = _player.SaveFrame(SavePictures.Both, 8, still, stillHdr).Result;
            identical &= standing.Pictures.Count == moved.Pictures.Count && standing.Pictures.Zip(moved.Pictures, (a, b) => a.Hdr == b.Hdr && SameFile(a.Path!, b.Path!)).All(x => x);
        }
        test.Expect(right && labelled && identical, $"{presses} presses of 'both' during a Ctrl scrub (frames {saves[0].Before} to {saves[^1].After}; in {saves.Count(s => s.Before != s.After)} the picture changed during the call): every press saved the frame on screen at that moment, its {(hdrVideo ? "two pictures are named for the same frame and each is" : "picture is")} byte-identical to that frame saved standing still");

        // One of the two folders cannot be written to: the other picture is saved all the same.
        test.GoTo(frame);
        string good = Fresh(root, "failures", "good"), nowhere = "QXYZWVU".First(c => !DriveInfo.GetDrives().Any(d => d.Name[0] == c)) + @":\pictures";
        var denied = Directory.CreateDirectory(Path.Combine(root, "failures", "denied"));
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
        DirectorySecurity security = denied.GetAccessControl();
        security.AddAccessRule(rule);
        denied.SetAccessControl(security);
        try
        {
            foreach (var (std, hdr, what) in new[] { (good, nowhere, "HDR folder on a drive that does not exist"), (nowhere, good, "standard folder on a drive that does not exist"),
                (good, denied.FullName, "HDR folder without permission to write"), (denied.FullName, good, "standard folder without permission to write"), (nowhere, denied.FullName, "neither folder usable") })
            {
                foreach (string file in Directory.GetFiles(good)) File.Delete(file);
                FrameSave save = _player.SaveFrame(SavePictures.Both, 8, std, hdr).Result;
                bool ok = save.Frame == frame && save.Pictures.Count == (hdrVideo ? 2 : 1) && denied.GetFiles().Length == 0;
                var text = new List<string>();
                foreach (SavedPicture picture in save.Pictures)
                {
                    string into = picture.Hdr ? hdr : std;
                    if (into == good) ok &= picture.Path == Path.Combine(good, $"{stem}{(picture.Hdr ? "_hdr" : "")}.png") && picture.Problem == null && SameFile(picture.Path, picture.Hdr ? hdrFile! : standard[8]);
                    else ok &= picture.Path == null && picture.Problem!.Failure == (into == nowhere ? SaveFailure.FolderUnreachable : SaveFailure.NoPermission);
                    text.Add($"{(picture.Hdr ? "HDR" : "standard")} picture: {(picture.Path != null ? "saved, complete" : picture.Problem!.Reason)}");
                }
                ok &= Directory.GetFiles(good).Length == save.Pictures.Count(p => p.Path != null);
                test.Expect(ok, $"{what}: {string.Join("; ", text)}");
            }
        }
        finally
        {
            security.RemoveAccessRule(rule);
            denied.SetAccessControl(security);
        }
        FrameSave odd = _player.SaveFrame((SavePictures)7, 12, good, good).Result;
        test.Expect(odd.AllSaved && odd.Pictures.Count >= 1 && PngKind(odd.Pictures[0].Path!).Bits == 8, "values the settings cannot hold (mode 7, 12 bits) still save a picture, the standard one with 8 bits");
        _player.Close();
        TestHooks.WaitUntil(() => _player.Index == null, "closing");
        FrameSave none = _player.SaveFrame(SavePictures.Both, 8, good, good).Result;
        test.Expect(none is { Frame: -1, Pictures: [{ Path: null, Problem: not null }] }, $"no video open: {none.Pictures[0].Problem?.Reason}; no file");
        _player.Open(_path);
        TestHooks.WaitUntil(() => _player.ShownFrame >= 0, "opening the file");
        test.Line();

        static string Pair(FrameSave save) => string.Join(" + ", save.Pictures.Select(p => p.Path != null ? Path.GetFileName(p.Path) : $"({p.Problem!.Reason})"));
    }

    // ---- does saving both delay steps? ----

    void CheckBoth(string root)
    {
        string std = Fresh(root, "load", "standard"), hdr = Fresh(root, "load", "hdr");
        test.Line("Step latency while saving every 0.5 s for 5 s. issued = step to draw call; gpu = step to picture finished on the graphics card; late = issued after more than 5 ms.");
        test.Line("'alone' = no other Scrubby was using the graphics card before and after. 'ready' = from the key press until every file of that press is complete on disk.");
        test.Line("steps      saving      steps misses late | issued avg    p95    max | gpu avg    p95    max | longest gap | alone | ready avg / max     files per press");
        _player.MeasureGpu = true;
        foreach (bool scrub in new[] { false, true })
            foreach (var (pictures, bits) in new (SavePictures?, int)[] { (null, 0), (SavePictures.Standard, 8), (SavePictures.Hdr, 16), (SavePictures.Both, 8), (SavePictures.Both, 16), (null, 0) })
            {
                test.GoTo(_player.FrameCount / 3);
                TestHooks.WaitUntil(() => _player.Cache!.Idle, "the cache to fill", 90);
                for (int i = 0; i < 10 && !Alone(); i++) Thread.Sleep(1000);
                Thread.Sleep(500);
                bool alone = Alone();
                var drawn = new List<DrawnStep>();
                int missesBefore = _player.Misses, from = _player.CurrentFrame;
                _player.StepDrawn = drawn.Add;
                var saves = new List<Task<(double Ms, FrameSave Result)>>();
                window.Dispatcher.Invoke(() => window.Commands.KeyDown(Key.Right, scrub, false));
                var pacer = new Pacer(2);
                for (int i = 0; i < 10; i++)
                {
                    pacer.WaitNext();
                    if (pictures is { } p) saves.Add(Timed(p, bits));
                }
                window.Dispatcher.Invoke(() => window.Commands.KeyUp(Key.Right));
                _player.WaitForSaves();
                TestHooks.WaitUntil(() => _player.ShownFrame == _player.CurrentFrame, "the last step");
                Thread.Sleep(50);
                _player.StepDrawn = null;
                int misses = _player.Misses - missesBefore, late = drawn.Count(d => d.Issued > 5);
                alone &= Alone();
                var steady = drawn.Skip(scrub ? 3 : 1).ToList();
                double gap = steady.Zip(steady.Skip(1), (a, b) => Stopwatch.GetElapsedTime(a.Time, b.Time).TotalMilliseconds).Max();
                bool unbroken = drawn.Select((d, i) => d.Frame == from + i + 1).All(x => x);
                string files = saves.Count == 0 ? "" : $"{saves.Average(s => s.Result.Ms),6:F0} / {saves.Max(s => s.Result.Ms),4:F0} ms  {string.Join(" + ", saves[0].Result.Result.Pictures.Select(p => $"{(p.Hdr ? "HDR" : "standard")} {new FileInfo(p.Path!).Length / 1e6:F1} MB"))}";
                string name = pictures is { } q ? $"{q}{(q == SavePictures.Hdr ? "" : $" {bits}")}" : "none";
                test.Line($"{(scrub ? "Ctrl 90/s" : "held 30/s"),-10} {name,-11} {drawn.Count,5} {misses,6} {late,4} |    {Stats(drawn, d => d.Issued)} | {Stats(drawn, d => d.GpuDone)} | {gap,8:F1} ms | {(alone ? "yes" : "NO"),5} | {files}");
                test.Expect(misses == 0 && late == 0 && unbroken && saves.All(s => s.Result.Result.AllSaved), "no misses, no late step, every frame in order, all saved");
            }
        _player.MeasureGpu = false;
        test.Line();

        async Task<(double, FrameSave)> Timed(SavePictures pictures, int bits)
        {
            var clock = Stopwatch.StartNew();
            FrameSave result = await _player.SaveFrame(pictures, bits, std, hdr);
            return (clock.Elapsed.TotalMilliseconds, result);
        }
    }

    static bool Alone() => Process.GetProcessesByName("Scrubby").Length == 1;
    static bool WaitAlone() { for (int i = 0; i < 5 && !Alone(); i++) Thread.Sleep(1000); return Alone(); }

    static string Stats(List<DrawnStep> steps, Func<DrawnStep, double> value)
    {
        double[] sorted = [.. steps.Select(value).Order()];
        return $"{sorted.Average(),7:F2}{sorted[(int)Math.Ceiling(sorted.Length * 0.95) - 1],7:F2}{sorted[^1],7:F2}";
    }
}
