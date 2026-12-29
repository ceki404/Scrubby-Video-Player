namespace FramePlayer.Engine;

/// Window size and picture size in pixels. The picture is as the file wants it shown (its own rotation
/// and pixel shape applied), before the user's rotation.
public readonly record struct Sizes(int WindowW, int WindowH, int PictureW, int PictureH);

/// Where the picture lands in the window, in window pixels, and how far the user turned it.
public readonly record struct Placement(double X, double Y, double W, double H, int Rotation);

/// Zoom, pan and user rotation. Immutable: every operation returns the new state. Pure maths, no GPU.
/// Scale = screen pixels per picture pixel (1 = 100 %), or 0 for "whole frame fits the window", which
/// then keeps fitting when the window is resized. Pan = picture centre minus window centre, in screen pixels.
public readonly record struct View(double Scale, double PanX, double PanY, int Rotation)
{
    public const double MaxScale = 32; // 3200 %

    static (int W, int H) Turned(Sizes s, int rotation) => rotation % 180 == 0 ? (s.PictureW, s.PictureH) : (s.PictureH, s.PictureW);

    public double FitScale(Sizes s)
    {
        var (w, h) = Turned(s, Rotation);
        return Math.Min((double)s.WindowW / w, (double)s.WindowH / h);
    }

    /// The scale really used: never smaller than "fits the window".
    public double ActualScale(Sizes s) => Math.Max(Scale, FitScale(s));

    /// Zoom by a factor, keeping the picture point under (x, y) where it is. Zooming out all the way
    /// ends in the centred "fits the window" state.
    public View ZoomAt(Sizes s, double factor, double x, double y)
    {
        double fit = FitScale(s), from = ActualScale(s);
        double to = Math.Clamp(from * factor, fit, Math.Max(MaxScale, fit));
        if (to == from) return this;
        if (to <= fit * 1.000001) return ResetZoom();
        double dx = x - s.WindowW / 2.0, dy = y - s.WindowH / 2.0;
        return (this with { Scale = to, PanX = dx - (dx - PanX) * to / from, PanY = dy - (dy - PanY) * to / from }).Limited(s);
    }

    public View Pan(Sizes s, double dx, double dy) => (this with { PanX = PanX + dx, PanY = PanY + dy }).Limited(s);

    /// Turn clockwise by 90 degrees; whatever is in the middle of the window stays there.
    public View RotateCw(Sizes s) => (this with { Rotation = (Rotation + 90) % 360, PanX = -PanY, PanY = PanX }).Limited(s);

    public View ResetPan() => this with { PanX = 0, PanY = 0 };
    public View ResetZoom() => this with { Scale = 0, PanX = 0, PanY = 0 };

    /// Keep at least a quarter of the picture (or of the window, if that is smaller) in view.
    public View Limited(Sizes s)
    {
        var (w, h) = Turned(s, Rotation);
        double scale = ActualScale(s);
        return this with { PanX = Limit(PanX, w * scale, s.WindowW), PanY = Limit(PanY, h * scale, s.WindowH) };

        static double Limit(double pan, double picture, double window)
        {
            double most = (picture + window) / 2 - Math.Min(picture, window) / 4;
            return Math.Clamp(pan, -most, most);
        }
    }

    public Placement Place(Sizes s)
    {
        var (w, h) = Turned(s, Rotation);
        double scale = ActualScale(s), pw = w * scale, ph = h * scale;
        View v = Limited(s); // the window may have been resized since the pan was set
        // Whole-pixel position: at 100 % every video pixel is then exactly one screen pixel.
        return new Placement(Math.Round((s.WindowW - pw) / 2 + v.PanX), Math.Round((s.WindowH - ph) / 2 + v.PanY), pw, ph, Rotation);
    }
}
