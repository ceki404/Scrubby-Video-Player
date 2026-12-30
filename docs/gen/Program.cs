// Draws the Scrubby banner: logo.svg (plays once, then rests), logo-still.svg (its final state)
// and storyboard.png, five moments of the animation drawn off screen from the same numbers.
// Construction.cs adds construction.png, the final state with its guide lines.
// Usage: LogoGen <docs folder> <fonts folder> <storyboard folder>
//
// No size, distance or time is set by eye: each is a fraction of the tile's side (U), a letter
// measurement, or a whole number of beats, and its comment names the rule.
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static partial class Program
{
    // Colours of the design system: bg, block, accent, text-muted.
    const string Bg = "#191919", Block = "#303030", Accent = "#B5A088", Muted = "#ABABAB";

    // The one named ratio: text sizes, line gap, width on the canvas and the light's movement all use it.
    const double Golden = 1.618;

    const double Width = 1280, Height = 640;
    // The lockup takes the golden section of the canvas width; U follows from this.
    const double LockupWidth = Width / Golden;
    // Optical centre: 1.5 % of the height above the geometric one.
    const double Middle = Height / 2 - 0.015 * Height;

    // The app icon has a 1/16 margin around its tile and a letter 54 % of the whole icon high.
    const double LetterHeight = 0.54 * 16 / 14, Corner = 0.225;

    // The light comes from the upper left at 45 degrees: the gradient runs that way, from the light
    // corner of the canvas to the dark one, and every shadow falls equally far right and down.
    const double LightAt = 0, DarkAt = (Width + Height) / 2;

    // Blur is the standard deviation, half of what CSS calls blur: equal to the offset, it is a blur of twice the offset.
    record Shadow(string Id, double Offset, double Blur, double Opacity);
    static Shadow[] tileShadows = [], textShadows = [];

    // One movement: from this offset, scale and opacity to the final state. Times in seconds.
    record Move(string Name, double Start, double Length, double[] Ease, double Dx = 0, double Scale = 1, double Opacity = 1)
    {
        public double End => Start + Length;
        public double Left(double time) => 1 - Eased((time - Start) / Length, Ease); // how much of the way is still to go
    }
    static Move settle = null!, glide = null!, light = null!, name = null!, kind = null!;

    // Entrances only slow down; what is already on screen speeds up and slows down. Neither overshoots.
    static readonly double[] Arrive = [0, 0, 0.2, 1], Travel = [0.4, 0, 0.2, 1];

    // Where everything rests, for the drawing and the construction sheet.
    static double unit, left, centre, textLeft, textRight, capLine, nameLine, kindTop, baseLine;
    static Rect letterBox;
    static double[] moments = [];
    static string tilePath = "", letterPath = "", namePath = "", kindPath = "";

    [STAThread]
    static void Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var roboto = new FontFamily(new Uri(Path.GetFullPath(args[1]) + Path.DirectorySeparatorChar), "./#Roboto");
        Layout(roboto);
        Motion();
        Directory.CreateDirectory(args[2]);
        File.WriteAllText(Path.Combine(args[0], "logo.svg"), Svg(true));
        File.WriteAllText(Path.Combine(args[0], "logo-still.svg"), Svg(false));
        Storyboard(Path.Combine(args[2], "storyboard.png"));
        Construction(Path.Combine(args[2], "construction.png"), roboto);
    }

    static void Layout(FontFamily roboto)
    {
        const string first = "Scrubby", second = "Video Player";
        var s = Outline("S", roboto, FontWeights.Bold);
        double cap = Outline("P", roboto, FontWeights.Bold).Bounds.Height; // capital height, at size 1000

        // Letter lines, for U = 1. The S in the tile has a baseline and a cap line of its own (its curves
        // overshoot both a little). The two text lines fill exactly that height:
        // name + gap + second line, where the name is golden times the second line and the gap repeats the second line.
        double letterScale = LetterHeight / s.Bounds.Height, letterCap = cap * letterScale;
        double kindCap = letterCap / (Golden + 1 + 1), nameCap = kindCap * Golden, lineGap = kindCap;
        double nameScale = nameCap / cap, kindScale = kindCap / cap;

        // The large bold line keeps its natural spacing. The small light one is opened until both lines
        // end on the same edge; that has to come out as the +2 to +4 % small light text wants.
        // (Golden does, at about +3 %. A perfect fifth, 1.5, would need the letters squeezed by about 1 %.)
        var nameShape = Line(first, roboto, FontWeights.Bold, 0);
        double textWidth = nameShape.Bounds.Width * nameScale;
        double tracking = (textWidth / kindScale - Line(second, roboto, FontWeights.Regular, 0).Bounds.Width) / (second.Length - 1);
        if (tracking is < 20 or > 40) throw new InvalidOperationException($"tracking {tracking / 10:0.##} %");
        var kindShape = Line(second, roboto, FontWeights.Regular, tracking);

        // The gap beside the tile repeats the one inside it, from the S to the tile's edge.
        double gap = (1 - s.Bounds.Width * letterScale) / 2;

        // U makes the whole lockup as wide as it should be; from here on everything is in drawing units.
        unit = LockupWidth / (1 + gap + textWidth);
        left = (Width - LockupWidth) / 2;
        centre = left + unit / 2;
        textLeft = left + (1 + gap) * unit;
        textRight = left + LockupWidth;

        letterBox = new Rect(centre - s.Bounds.Width * letterScale * unit / 2, Middle - LetterHeight * unit / 2,
            s.Bounds.Width * letterScale * unit, LetterHeight * unit);
        baseLine = letterBox.Bottom - s.Bounds.Bottom * letterScale * unit;
        capLine = baseLine - letterCap * unit;
        nameLine = capLine + nameCap * unit;
        kindTop = nameLine + lineGap * unit;

        tilePath = Data(Squircle(left, Middle - unit / 2, unit, unit * Corner));
        letterPath = Place(s, letterScale * unit, letterBox.X, baseLine);
        namePath = Place(nameShape, nameScale * unit, textLeft, nameLine);
        kindPath = Place(kindShape, kindScale * unit, textLeft, baseLine);

        // Shadows. The tile floats 1/16 U above the background. Key shadow: offset by that height, blurred
        // twice as much, weak. Contact shadow: a quarter of it, stronger. The text floats at 1/8 of the
        // tile's height, with the key shadow only: its contact shadow would be thinner than a pixel.
        double height = unit / 16;
        tileShadows = [new("key", height, height, 0.35), new("contact", height / 4, height / 4, 0.45)];
        textShadows = [new("text", height / 8, height / 8, 0.35)];

        Console.WriteLine($"U {unit:0.##}, gap {gap:0.###} U = {gap * unit:0.#}, lockup {left:0.#} to {textRight:0.#}, middle {Middle:0.#}");
        Console.WriteLine($"sizes {nameScale * unit * 1000:0.#} and {kindScale * unit * 1000:0.#}, capitals {nameCap * unit:0.#} and {kindCap * unit:0.#}, line gap {lineGap * unit:0.#}, tracking {tracking / 10:0.##} %");
        Console.WriteLine($"lines: cap {capLine:0.#}, name {nameLine:0.#}, second cap {kindTop:0.#}, base {baseLine:0.#}; S {letterBox.Top:0.#} to {letterBox.Bottom:0.#}");
        Console.WriteLine($"shadow offsets {height:0.#}, {height / 4:0.#}, text {height / 8:0.#}");
        foreach (var (text, weight) in new[] { (first, FontWeights.Bold), (second, FontWeights.Regular), ("AV", FontWeights.Bold) })
            Console.WriteLine($"kerning in {text}: {string.Join(" ", Enumerable.Range(1, text.Length - 1).Select(i => N(Advance(text[..(i + 1)], roboto, weight) - Advance(text[..i], roboto, weight) - Advance(text[i..(i + 1)], roboto, weight))))}");
    }

    static void Motion()
    {
        // One beat is 0.1 s and every time is a whole number of beats.
        const double beat = 0.1;
        // The tile comes in over 6 beats, growing by 1/16, and is held alone for 8 so the mark can be read.
        settle = new("settle", 1 * beat, 6 * beat, Arrive, Scale: 15 / 16.0, Opacity: 0);
        // The glide is the longest single move, because it covers the longest distance.
        glide = new("glide", settle.End + 8 * beat, 9 * beat, Travel, Dx: Width / 2 - centre);
        // The text starts a little over half way through the glide, the second line a beat after the first.
        // Both slide out of the tile's side by U/10.
        name = new("name", glide.Start + 5 * beat, 6 * beat, Arrive, Dx: -unit / 10, Opacity: 0);
        kind = name with { Name = "kind", Start = name.Start + beat };
        // The background is far behind the tile, so its light follows by the smaller golden part of the
        // glide only, and comes to rest together with the last line of text.
        light = new("light", glide.Start, kind.End - glide.Start, Travel, Dx: glide.Dx * (1 - 1 / Golden));

        // The text must never touch the tile while it can be seen.
        double nearest = Enumerable.Range(0, 1000).Select(i => name.Start + i * name.Length / 1000)
            .Min(t => textLeft + name.Dx * name.Left(t) - (left + unit + glide.Dx * glide.Left(t)));
        if (nearest < 0) throw new InvalidOperationException($"the text overlaps the tile by {-nearest:0.#}");

        // Coming in, alone, gliding as the text appears, text on its way, at rest.
        moments = [settle.Start + beat, glide.Start, name.Start + beat, kind.Start + beat, kind.End];
        Console.WriteLine($"glide {glide.Dx:0.#} from {glide.Start:0.#} s, text from {name.Start:0.#} s, rest at {kind.End:0.#} s, text stays {nearest:0.#} clear of the tile");
    }

    // ---- Shapes ----

    static FormattedText Set(string text, FontFamily family, FontWeight weight) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(family, FontStyles.Normal, weight, FontStretches.Normal), 1000, Brushes.Black, 1);

    static double Advance(string text, FontFamily family, FontWeight weight) =>
        Set(text, family, weight).WidthIncludingTrailingWhitespace;

    // Text as an outline at size 1000, with its baseline at 0.
    static Geometry Outline(string text, FontFamily family, FontWeight weight)
    {
        var ft = Set(text, family, weight);
        return ft.BuildGeometry(new Point(0, -ft.Baseline));
    }

    // The same letter by letter, each where the font's kerning puts it plus the tracking (in 1/1000 of the size).
    static Geometry Line(string text, FontFamily family, FontWeight weight, double tracking)
    {
        var line = new GeometryGroup { FillRule = FillRule.Nonzero };
        for (int i = 0; i < text.Length; i++)
        {
            string letter = text[i..(i + 1)];
            if (letter == " ") continue;
            var shape = Outline(letter, family, weight).Clone();
            double x = Advance(text[..(i + 1)], family, weight) - Advance(letter, family, weight) + i * tracking;
            shape.Transform = new TranslateTransform(x, 0);
            line.Children.Add(shape);
        }
        return line;
    }

    // Scaled, with the left edge of the ink at x and the baseline at y.
    static string Place(Geometry shape, double scale, double x, double y)
    {
        var placed = shape.Clone();
        placed.Transform = new MatrixTransform(scale, 0, 0, scale, x - shape.Bounds.X * scale, y);
        return Data(placed);
    }

    // As SVG path data, two decimals. WPF starts it with a fill rule mark that SVG does not know.
    static string Data(Geometry shape)
    {
        string d = PathGeometry.CreateFromGeometry(shape).ToString(CultureInfo.InvariantCulture);
        d = Regex.Replace(d, "^F[01]", "");
        return Regex.Replace(d, @"-?\d+(\.\d+)?(E[-+]?\d+)?",
            m => N(double.Parse(m.Value, CultureInfo.InvariantCulture)));
    }

    // Same tile shape as the app icon (icon/gen): corners that ease into the sides.
    static Geometry Squircle(double x, double y, double size, double r)
    {
        (double, double)[] corner =
        [
            (1.52866, 0), (1.08849, 0), (0.86841, 0), (0.66993, 0.06550), (0.63149, 0.07491),
            (0.37282, 0.16906), (0.16906, 0.37282), (0.07491, 0.63149), (0.06550, 0.66993),
            (0, 0.86841), (0, 1.08849), (0, 1.52866),
        ];
        var g = new StreamGeometry();
        using var c = g.Open();
        for (int k = 0; k < 4; k++)
        {
            Point At(int i)
            {
                double u = size - corner[i].Item1 * r, v = corner[i].Item2 * r;
                for (int t = 0; t < k; t++) (u, v) = (size - v, u);
                return new Point(x + u, y + v);
            }
            if (k == 0) c.BeginFigure(At(0), true, true);
            else c.LineTo(At(0), true, true);
            c.BezierTo(At(1), At(2), At(3), true, true);
            c.LineTo(At(4), true, true);
            c.BezierTo(At(5), At(6), At(7), true, true);
            c.LineTo(At(8), true, true);
            c.BezierTo(At(9), At(10), At(11), true, true);
        }
        return g;
    }

    // ---- SVG ----

    static string Svg(bool animated)
    {
        var b = new StringBuilder();
        void L(string s) => b.Append(s).Append('\n');
        string Cls(Move m) => animated ? $" class=\"{m.Name}\"" : "";
        string Blur(Shadow s) =>
            $"<filter id=\"{s.Id}\" filterUnits=\"userSpaceOnUse\" x=\"-200\" y=\"0\" width=\"1680\" height=\"640\" color-interpolation-filters=\"sRGB\"><feGaussianBlur stdDeviation=\"{N(s.Blur)}\"/></filter>";
        string Cast(string shape, Shadow[] shadows) => string.Concat(shadows.Select(s =>
            $"<use href=\"#{shape}\" transform=\"translate({N(s.Offset)} {N(s.Offset)})\" opacity=\"{N(s.Opacity)}\" filter=\"url(#{s.Id})\"/>"));

        L($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {N(Width)} {N(Height)}\" width=\"{N(Width)}\" height=\"{N(Height)}\" role=\"img\" aria-label=\"Scrubby Video Player\">");
        if (animated)
        {
            // The drawing itself is the final state; the keyframes only say where each part comes from.
            L("<style>");
            foreach (var m in new[] { settle, glide, light, name, kind })
            {
                string move = m.Scale != 1 ? $"transform:scale({N(m.Scale)});" : $"transform:translate({N(m.Dx)}px,0);";
                string fade = m.Opacity != 1 ? $"opacity:{N(m.Opacity)};" : "";
                L($"@keyframes {m.Name}{{from{{{move}{fade}}}}}");
                L($".{m.Name}{{animation:{m.Name} {N(m.Length)}s cubic-bezier({string.Join(",", m.Ease.Select(N))}) {N(m.Start)}s backwards}}");
            }
            L($".settle{{transform-origin:{N(centre)}px {N(Middle)}px}}");
            L("@media (prefers-reduced-motion:reduce){.settle,.glide,.light,.name,.kind{animation:none}}");
            L("</style>");
        }
        L("<defs>");
        L($"<linearGradient id=\"bg\" gradientUnits=\"userSpaceOnUse\" x1=\"{N(LightAt)}\" y1=\"{N(LightAt)}\" x2=\"{N(DarkAt)}\" y2=\"{N(DarkAt)}\"><stop offset=\"0\" stop-color=\"{Block}\"/><stop offset=\"1\" stop-color=\"{Bg}\"/></linearGradient>");
        foreach (var s in tileShadows.Concat(textShadows)) L(Blur(s));
        L($"<path id=\"tile\" d=\"{tilePath}\"/>");
        L($"<path id=\"scrubby\" d=\"{namePath}\"/>");
        L($"<path id=\"player\" d=\"{kindPath}\"/>");
        L("</defs>");
        L($"<rect{Cls(light)} x=\"-{N(Width)}\" width=\"{N(2 * Width)}\" height=\"{N(Height)}\" fill=\"url(#bg)\"/>");
        L($"<g{Cls(name)}>{Cast("scrubby", textShadows)}<use href=\"#scrubby\" fill=\"{Accent}\"/></g>");
        L($"<g{Cls(kind)}>{Cast("player", textShadows)}<use href=\"#player\" fill=\"{Muted}\"/></g>");
        L($"<g{Cls(glide)}><g{Cls(settle)}>{Cast("tile", tileShadows)}<use href=\"#tile\" fill=\"{Bg}\"/><path fill=\"{Accent}\" d=\"{letterPath}\"/></g></g>");
        L("</svg>");
        return b.ToString();
    }

    static string N(double v) => Math.Round(v, 2).ToString("0.##", CultureInfo.InvariantCulture) is var s && s == "-0" ? "0" : s;

    // ---- Storyboard ----

    static void Storyboard(string path)
    {
        const double scale = 0.75;
        const int gap = 16;
        int w = (int)(Width * scale), h = (int)(Height * scale);
        var frames = moments.Select(t => Frame(t, w, h, scale)).ToList();
        var sheet = Render(frames.Count * (w + gap) - gap, h, dc =>
        {
            for (int i = 0; i < frames.Count; i++) dc.DrawImage(frames[i], new Rect(i * (w + gap), 0, w, h));
        });
        Save(sheet, path);
        for (int i = 0; i < frames.Count; i++)
            Save(frames[i], Path.Combine(Path.GetDirectoryName(path)!, $"frame{i + 1}.png"));
    }

    static BitmapSource Frame(double time, int w, int h, double scale) => Render(w, h, dc =>
    {
        dc.PushTransform(new ScaleTransform(scale, scale));

        var gradient = new LinearGradientBrush(Parse(Block), Parse(Bg), new Point(LightAt, LightAt), new Point(DarkAt, DarkAt))
            { MappingMode = BrushMappingMode.Absolute };
        Part(dc, time, [light], _ => dc.DrawRectangle(gradient, null, new Rect(-Width, 0, 2 * Width, Height)));
        Part(dc, time, [name], m => { Cast(dc, namePath, textShadows, m); Fill(dc, namePath, Accent); });
        Part(dc, time, [kind], m => { Cast(dc, kindPath, textShadows, m); Fill(dc, kindPath, Muted); });
        Part(dc, time, [glide, settle], m =>
        {
            Cast(dc, tilePath, tileShadows, m);
            Fill(dc, tilePath, Bg);
            Fill(dc, letterPath, Accent);
        });

        void Cast(DrawingContext d, string shape, Shadow[] shadows, Matrix m)
        {
            // Blurred as a picture of the whole frame, then laid down without the movement it already contains.
            var back = m;
            back.Invert();
            foreach (var s in shadows)
            {
                var full = Matrix.Identity;
                full.Translate(s.Offset, s.Offset);
                full.Append(m);
                full.Scale(scale, scale);
                var picture = Blurred(Render(w, h, x =>
                {
                    x.PushTransform(new MatrixTransform(full));
                    Fill(x, shape, "#000000");
                }), s.Blur * scale);
                d.PushTransform(new MatrixTransform(back));
                d.PushOpacity(s.Opacity);
                d.DrawImage(picture, new Rect(0, 0, Width, Height));
                d.Pop();
                d.Pop();
            }
        }
    });

    // Draws one part with its movements (outermost first) as they stand at this time.
    static void Part(DrawingContext dc, double time, Move[] moves, Action<Matrix> draw)
    {
        var matrix = Matrix.Identity;
        double opacity = 1;
        foreach (var m in moves.Reverse())
        {
            double left = m.Left(time);
            double scale = 1 + (m.Scale - 1) * left;
            matrix.ScaleAt(scale, scale, centre, Middle);
            matrix.Translate(m.Dx * left, 0);
            opacity *= 1 + (m.Opacity - 1) * left;
        }
        dc.PushOpacity(opacity);
        dc.PushTransform(new MatrixTransform(matrix));
        draw(matrix);
        dc.Pop();
        dc.Pop();
    }

    // The CSS cubic-bezier curve.
    static double Eased(double x, double[] ease)
    {
        if (x <= 0) return 0;
        if (x >= 1) return 1;
        static double At(double a, double b, double t) => 3 * a * t * (1 - t) * (1 - t) + 3 * b * t * t * (1 - t) + t * t * t;
        double lo = 0, hi = 1;
        for (int i = 0; i < 40; i++)
        {
            double mid = (lo + hi) / 2;
            if (At(ease[0], ease[2], mid) < x) lo = mid; else hi = mid;
        }
        return At(ease[1], ease[3], lo);
    }

    static void Fill(DrawingContext dc, string shape, string colour) =>
        dc.DrawGeometry(new SolidColorBrush(Parse(colour)), null, Geometry.Parse("F1" + shape));

    // Gaussian blur of a black picture: only its transparency matters.
    static BitmapSource Blurred(BitmapSource image, double sigma)
    {
        int w = image.PixelWidth, h = image.PixelHeight, reach = (int)Math.Ceiling(sigma * 3);
        var pixels = new byte[w * h * 4];
        image.CopyPixels(pixels, w * 4, 0);
        var a = new double[w * h];
        for (int i = 0; i < a.Length; i++) a[i] = pixels[i * 4 + 3];
        var weights = Enumerable.Range(-reach, 2 * reach + 1).Select(i => Math.Exp(-i * i / (2 * sigma * sigma))).ToArray();
        double sum = weights.Sum();
        double[] Pass(double[] from, int dx, int dy)
        {
            var to = new double[from.Length];
            Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    double v = 0;
                    for (int i = -reach; i <= reach; i++)
                    {
                        int px = x + i * dx, py = y + i * dy;
                        if (px >= 0 && py >= 0 && px < w && py < h) v += from[py * w + px] * weights[i + reach];
                    }
                    to[y * w + x] = v / sum;
                }
            });
            return to;
        }
        a = Pass(Pass(a, 1, 0), 0, 1);
        Array.Clear(pixels);
        for (int i = 0; i < a.Length; i++) pixels[i * 4 + 3] = (byte)Math.Round(a[i]);
        return BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, pixels, w * 4);
    }

    static BitmapSource Render(int width, int height, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) draw(dc);
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        return target;
    }

    static void Save(BitmapSource image, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);
}
