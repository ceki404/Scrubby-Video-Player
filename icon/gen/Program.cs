// Draws the Scrubby icon and writes Scrubby.ico, plus a preview picture into a second folder.
// The logo: a tile in the app's background grey with the app's first letter in Roboto Bold in the accent colour.
// Usage: IconGen <output folder> <fonts folder> <preview folder>
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static class Program
{
    const string Letter = "S", Background = "#FF191919", Accent = "#FFB5A088";
    const double LetterHeight = 0.54; // of the icon's side, as in the chosen draft
    static readonly int[] Sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];

    [STAThread]
    static void Main(string[] args)
    {
        string folder = args[0];
        var roboto = new Typeface(new FontFamily(new Uri(Path.GetFullPath(args[1]) + Path.DirectorySeparatorChar), "./#Roboto"),
            FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
        var letter = new FormattedText(Letter, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, roboto, 200, Brushes.Black, 1)
            .BuildGeometry(new Point(0, 0));

        string ico = Path.Combine(folder, "Scrubby.ico");
        WriteIco(ico, Sizes.Select(size => (size, Png(Render(size, size, dc => DrawIcon(dc, size, letter))))).ToList());

        // The preview is made from the images read back out of the .ico, so it also proves the file is readable.
        using var stream = File.OpenRead(ico);
        var frames = new IconBitmapDecoder(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad)
            .Frames.OrderBy(f => f.PixelWidth).ToList();
        foreach (var f in frames) Console.WriteLine($"{f.PixelWidth} x {f.PixelHeight}  {f.Format}");
        File.WriteAllBytes(Path.Combine(args[2], "preview.png"), Png(Preview(frames)));
    }

    static void DrawIcon(DrawingContext dc, int size, Geometry letter)
    {
        double margin = Math.Max(1, Math.Round(size / 16.0)), tile = size - 2 * margin;
        dc.DrawGeometry(Solid(Background), null, Squircle(margin, margin, tile, tile * 0.225));

        // The letter by its own outline, so it sits in the exact middle whatever the font's line spacing.
        Rect box = letter.Bounds;
        double scale = size * LetterHeight / box.Height;
        var placed = letter.Clone();
        placed.Transform = new MatrixTransform(scale, 0, 0, scale,
            size / 2.0 - (box.X + box.Width / 2) * scale, size / 2.0 - (box.Y + box.Height / 2) * scale);
        dc.DrawGeometry(Solid(Accent), null, placed);
    }

    // Square whose corners ease into the sides (continuous curvature) instead of starting abruptly like a plain arc.
    static Geometry Squircle(double x, double y, double size, double r)
    {
        // One corner, as distances (along the incoming side, away from it) in units of the radius.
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

    static BitmapSource Preview(List<BitmapFrame> frames)
    {
        const int gap = 24, zoomed = 192;
        var small = frames.Where(f => f.PixelWidth <= 32).ToList();
        int width = gap + frames.Sum(f => f.PixelWidth + gap);
        int rowHeight = 256 + 3 * gap + zoomed;
        return Render(width, 2 * rowHeight, dc =>
        {
            string[] backgrounds = ["#FF202020", "#FFF3F3F3"];
            for (int row = 0; row < 2; row++)
            {
                double top = row * rowHeight;
                dc.DrawRectangle(Solid(backgrounds[row]), null, new Rect(0, top, width, rowHeight));
                double x = gap;
                foreach (var f in frames)
                {
                    dc.DrawImage(f, new Rect(x, top + gap + 256 - f.PixelHeight, f.PixelWidth, f.PixelHeight));
                    x += f.PixelWidth + gap;
                }
                // The small sizes again, enlarged without smoothing, to judge the pixels.
                x = gap;
                foreach (var f in small)
                {
                    int side = zoomed / f.PixelWidth * f.PixelWidth;
                    var group = new DrawingGroup();
                    RenderOptions.SetBitmapScalingMode(group, BitmapScalingMode.NearestNeighbor);
                    group.Children.Add(new ImageDrawing(f, new Rect(x, top + 2 * gap + 256, side, side)));
                    dc.DrawDrawing(group);
                    x += side + gap;
                }
            }
        });
    }

    static BitmapSource Render(int width, int height, Action<DrawingContext> draw)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) draw(dc);
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        return new FormatConvertedBitmap(target, PixelFormats.Bgra32, null, 0);
    }

    static byte[] Png(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    static void WriteIco(string path, List<(int Size, byte[] Png)> images)
    {
        using var w = new BinaryWriter(File.Create(path));
        w.Write((ushort)0);
        w.Write((ushort)1); // icon
        w.Write((ushort)images.Count);
        int offset = 6 + 16 * images.Count;
        foreach (var (size, png) in images)
        {
            w.Write((byte)size); // 256 is stored as 0
            w.Write((byte)size);
            w.Write((ushort)0);  // no palette, reserved
            w.Write((ushort)1);  // planes
            w.Write((ushort)32); // bits per pixel
            w.Write(png.Length);
            w.Write(offset);
            offset += png.Length;
        }
        foreach (var (_, png) in images) w.Write(png);
    }

    static Color Parse(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    static Brush Solid(string hex) => new SolidColorBrush(Parse(hex));
}
