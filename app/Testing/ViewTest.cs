using System.IO;
using FramePlayer.Engine;
using FramePlayer.Ui;

namespace FramePlayer.Testing;

/// Checks the zoom/pan/rotate maths on a table of cases, then writes pictures of the window in a fixed
/// list of view states.
sealed class ViewTest(BareWindow window, TestHooks test)
{
    readonly Player _player = window.Player;

    public void Run(string folder)
    {
        Directory.CreateDirectory(folder);
        test.Line(test.FileInfo());
        test.Line();
        CheckMaths();
        test.Line();
        CheckWindow(folder);
    }

    // ---- pure maths ----

    void CheckMaths()
    {
        test.Line("View maths:");
        Sizes[] sizes = [new(1600, 900, 3840, 2160), new(3440, 1440, 1080, 1920), new(900, 1600, 1920, 1080), new(1000, 1000, 320, 240)];
        double worstDrift = 0, worstFollow = 0;
        int zooms = 0;
        bool limits = true, inView = true, turns = true, resets = true;
        foreach (Sizes s in sizes)
            for (int rotation = 0; rotation < 360; rotation += 90)
            {
                View start = default(View) with { Rotation = rotation };
                double fit = start.FitScale(s);
                foreach (var (x, y) in new[] { (s.WindowW / 2.0, s.WindowH / 2.0), (s.WindowW * 0.4, s.WindowH * 0.55), (s.WindowW * 0.6, s.WindowH * 0.45) })
                    foreach (double factor in new[] { 1.25, 1.03 })
                    {
                        View v = start;
                        for (int i = 0; i < 400; i++)
                        {
                            // in to the limit and most of the way out again, always around (x, y)
                            View next = v.ZoomAt(s, i < 200 ? factor : 1 / factor, x, y);
                            if (next.Scale == 0 && i >= 200) break;
                            var (ax, ay) = PictureAt(v, s, x, y);
                            var (bx, by) = PictureAt(next, s, x, y);
                            double drift = Math.Max(Math.Abs(ax - bx), Math.Abs(ay - by)) * next.ActualScale(s); // in screen pixels
                            worstDrift = Math.Max(worstDrift, drift);
                            limits &= next.ActualScale(s) >= fit && next.ActualScale(s) <= Math.Max(View.MaxScale, fit);
                            v = next;
                            zooms++;
                        }
                    }

                View zoomed = start.ZoomAt(s, 5, s.WindowW * 0.5, s.WindowH * 0.5);
                View dragged = zoomed.Pan(s, 37, -21);
                worstFollow = Math.Max(worstFollow, Math.Max(Math.Abs(dragged.PanX - zoomed.PanX - 37), Math.Abs(dragged.PanY - zoomed.PanY + 21)));
                foreach (View v in new[] { start, zoomed })
                    foreach (var (dx, dy) in new[] { (1e6, 0.0), (-1e6, 0), (0, 1e6), (0, -1e6), (1e6, 1e6), (-1e6, -1e6) })
                    {
                        Placement p = v.Pan(s, dx, dy).Place(s);
                        double seenW = Math.Min(p.X + p.W, s.WindowW) - Math.Max(p.X, 0), seenH = Math.Min(p.Y + p.H, s.WindowH) - Math.Max(p.Y, 0);
                        inView &= seenW >= Math.Min(p.W, s.WindowW) / 4 - 1 && seenH >= Math.Min(p.H, s.WindowH) / 4 - 1;
                    }
                View four = dragged.RotateCw(s).RotateCw(s).RotateCw(s).RotateCw(s);
                turns &= Math.Abs(four.PanX - dragged.PanX) < 1e-9 && Math.Abs(four.PanY - dragged.PanY) < 1e-9 && four.Rotation == rotation;
                resets &= dragged.ResetZoom() == start && dragged.ResetPan() == zoomed.ResetPan() && dragged.ResetPan().Scale == dragged.Scale;
            }
        test.Expect(worstDrift < 1e-6, $"zoom keeps the picture point under the cursor fixed: {zooms} zoom steps, worst drift {worstDrift:E1} screen pixels");
        test.Expect(limits, "zoom stays between 'whole frame fits' and 3200 %");
        test.Expect(worstFollow < 1e-9, "a drag moves the picture by exactly the mouse distance");
        test.Expect(inView, "however far it is dragged, at least a quarter of the picture (or window) stays in view");
        test.Expect(turns, "four quarter turns come back to the same view");
        test.Expect(resets, "reset zoom restores the starting view; reset pan centres and keeps the zoom");
        var tiny = new Sizes(3440, 1440, 32, 24);
        test.Expect(default(View).ZoomAt(tiny, 2, 5, 5) == default, "a picture that needs more than 3200 % to fill the window stays fitted");
    }

    /// Picture coordinates (in turned picture pixels, from the picture's centre) under a window point.
    static (double X, double Y) PictureAt(View v, Sizes s, double x, double y) =>
        ((x - s.WindowW / 2.0 - v.PanX) / v.ActualScale(s), (y - s.WindowH / 2.0 - v.PanY) / v.ActualScale(s));

    // ---- in the window ----

    void CheckWindow(string folder)
    {
        int frame = _player.FrameCount / 2, number = 0;
        test.GoTo(frame);
        var numbers = new List<string>();
        test.Line($"Window states (frame {frame}):");

        Placement initial = Shot("fit");
        Percent(2);
        Placement centred = Shot("200pct_centred");
        Percent(8);
        _player.Pan(-_player.Placement.X, -_player.Placement.Y);
        Shot("800pct_top_left_corner");
        Percent(2);
        _player.Pan(300, -150);
        Placement panned = Shot("200pct_panned");
        test.Expect(panned.X - centred.X == 300 && panned.Y - centred.Y == -150, "the pan moved the picture by 300, -150");
        _player.ResetPan();
        test.Expect(Shot("after_reset_pan") == centred, "reset pan restores exactly the centred 200 % placement");
        _player.Pan(300, -150);
        _player.ResetZoom();
        test.Expect(Shot("after_reset_zoom") == initial, "reset zoom restores exactly the initial placement");
        for (int turn = 90; turn <= 360; turn += 90)
        {
            _player.RotateCw();
            Placement p = Shot($"rotated_{turn % 360}");
            test.Expect(p.Rotation == turn % 360, $"rotation is {turn % 360}");
            if (turn == 360) test.Expect(p == initial, "four turns restore exactly the initial placement");
        }
        File.WriteAllLines(Path.Combine(folder, "transforms.txt"), numbers);

        void Percent(double scale)
        {
            _player.ResetZoom();
            _player.ChangeView((v, s) => v.ZoomAt(s, scale / v.ActualScale(s), s.WindowW / 2.0, s.WindowH / 2.0));
        }

        Placement Shot(string name)
        {
            PictureData picture = test.Capture(frame, asShownInWindow: true);
            TestHooks.SavePng(picture, Path.Combine(folder, $"{++number:00}_{name}.png"));
            Placement p = _player.Placement;
            View v = _player.View;
            string line = $"{name,-24} window {picture.Width}x{picture.Height}  picture at ({p.X:F1}, {p.Y:F1}) size {p.W:F1} x {p.H:F1}  user rotation {p.Rotation}  scale {(v.Scale == 0 ? "fit" : v.Scale.ToString("F3"))}  pan ({v.PanX:F1}, {v.PanY:F1})";
            numbers.Add(line);
            test.Line("  " + line);
            return p;
        }
    }
}
