using System.Buffers;
using System.Globalization;
using System.IO;
using System.Numerics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Vector = System.Numerics.Vector;

namespace FramePlayer.Engine;

/// Turns subtitle text into a picture: white Roboto Medium with a dark outline and a soft shadow, laid
/// out for a video area of a given size. Uses WPF's text layout, so it belongs to one thread (the
/// subtitle thread) and never to the render thread.
sealed class SubtitleRaster
{
    public const double LineShare = 0.045, WidthShare = 0.8, BottomShare = 0.05; // of the video area
    public const int MaxLines = 3;
    const double SmallestLine = 18, LargestLine = 96; // pixels

    readonly Typeface _face;
    RenderTargetBitmap? _bitmap;
    byte[] _drawn = [], _letters = [], _outline = [], _scaled = []; // work room, kept from picture to picture
    ushort[] _sums = [], _shadow = [];

    /// The font file really used, for reports.
    public readonly string Font;

    public SubtitleRaster()
    {
        string? folder = FontFolder();
        var family = folder != null ? new FontFamily(new Uri(folder + "\\"), "./#Roboto, Segoe UI") : new FontFamily("Segoe UI");
        _face = new Typeface(family, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal);
        Font = _face.TryGetGlyphTypeface(out GlyphTypeface? glyphs) ? Path.GetFileName(glyphs.FontUri.LocalPath) : "unknown";
    }

    /// The app's own fonts folder; when run from the build output, the one of the project.
    static string? FontFolder()
    {
        for (DirectoryInfo? d = new(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "fonts", "Roboto-Medium.ttf"))) return Path.Combine(d.FullName, "fonts");
        return null;
    }

    /// Height of one line of subtitles in a video area of this height, in pixels.
    public static double LineHeight(int areaHeight) => Math.Clamp(areaHeight * LineShare, SmallestLine, LargestLine);

    /// Draw the text for a video area of this size: wrapped to 80 % of the width, at most three lines.
    /// Returns premultiplied B, G, R, A rows from a shared pool (hand them back with Return), the size of
    /// the picture, and how many pixels around the text are room for outline and shadow. Null if there
    /// is nothing to see.
    ///
    /// WPF only draws the plain letters (about 2 ms). Outline and shadow are made here from the letters'
    /// coverage, because WPF needs about 30 ms to stroke the outlines of a line of text.
    public unsafe (byte[] Pixels, int Width, int Height, int Pad)? Draw(string text, int areaWidth, int areaHeight)
    {
        double em = Math.Round(LineHeight(areaHeight) / 1.172); // Roboto's line is 1.172 times its size
        double outline = Math.Max(1.5, em * 0.07);
        int soft = Math.Max(1, (int)Math.Round(em * 0.07)), drop = (int)Math.Round(em * 0.05);
        int pad = (int)Math.Ceiling(outline + 0.5) + soft + drop + 1;
        var layout = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _face, em, Brushes.White, 1)
        {
            MaxTextWidth = Math.Max(em, areaWidth * WidthShare),
            MaxLineCount = MaxLines,
            Trimming = TextTrimming.WordEllipsis,
            TextAlignment = TextAlignment.Center,
        };
        if (layout.Width <= 0) return null;

        // Sideways the picture is as wide as the widest line, so that centring it centres the text; top
        // to bottom it is the lines themselves, so that the baseline does not depend on the letters.
        int width = (int)Math.Ceiling(layout.Width) + 2 * pad, height = (int)Math.Ceiling(layout.Height) + 2 * pad, count = width * height;
        var visual = new DrawingVisual();
        using (DrawingContext dc = visual.RenderOpen())
            dc.DrawText(layout, new Point(pad - Math.Floor((layout.MaxTextWidth - layout.Width) / 2), pad));
        if (_bitmap == null || _bitmap.PixelWidth < width || _bitmap.PixelHeight < height)
            _bitmap = new RenderTargetBitmap(Math.Max(width, _bitmap?.PixelWidth ?? 0), Math.Max(height, _bitmap?.PixelHeight ?? 0), 96, 96, PixelFormats.Pbgra32);
        else _bitmap.Clear();
        _bitmap.Render(visual);
        if (_letters.Length < count)
            (_drawn, _letters, _outline, _scaled, _sums, _shadow) = (new byte[count * 4], new byte[count], new byte[count], new byte[count], new ushort[count], new ushort[count]);
        _bitmap.CopyPixels(new Int32Rect(0, 0, width, height), _drawn, width * 4, 0);
        fixed (byte* drawn = _drawn, letters = _letters)
            for (int i = 0; i < count; i++) letters[i] = drawn[i * 4 + 3];

        Spread(width, height, outline);
        Blur(width, height, soft);

        // Per pixel: the white letter over black, where black is the outline over the shadow (the blurred
        // outline, moved down, at most 60 % dark).
        byte[] pixels = ArrayPool<byte>.Shared.Rent(count * 4);
        uint toShadow = (uint)(153 * 65536 / ((2 * soft + 1) * (2 * soft + 1) * 255));
        fixed (byte* letters = _letters, outlines = _outline, to = pixels)
        fixed (ushort* shadows = _shadow)
            for (int i = 0; i < count; i++)
            {
                uint letter = letters[i], shadow = i >= drop * width ? shadows[i - drop * width] * toShadow >> 16 : 0u;
                uint black = 255 - ((255u - outlines[i]) * (255 - shadow) * 0x8081 >> 23); // * 0x8081 >> 23 divides by 255
                uint alpha = letter + ((255 - letter) * black * 0x8081 >> 23);
                ((uint*)to)[i] = letter * 0x010101 | alpha << 24;
            }
        return (pixels, width, height, pad);
    }

    public static void Return(byte[] pixels) => ArrayPool<byte>.Shared.Return(pixels);

    /// The outline: every pixel gets the strongest letter pixel within the radius, fading out over the last pixel.
    void Spread(int width, int height, double radius)
    {
        int count = width * height, reach = (int)Math.Ceiling(radius + 0.5), step = Vector<byte>.Count;
        Array.Clear(_outline, 0, count);
        for (int quarter = 4; quarter >= 1; quarter--) // neighbours that count fully, then those at 75, 50 and 25 %
        {
            byte[] source = _letters;
            if (quarter < 4)
            {
                source = _scaled;
                int i = 0;
                for (; i <= count - step; i += step)
                {
                    var v = new Vector<byte>(_letters, i);
                    Vector<byte> half = Vector.ShiftRightLogical(v, 1), fourth = Vector.ShiftRightLogical(v, 2);
                    (quarter == 3 ? half + fourth : quarter == 2 ? half : fourth).CopyTo(source, i);
                }
                for (; i < count; i++) source[i] = (byte)(_letters[i] * quarter / 4);
            }
            for (int dy = -reach; dy <= reach; dy++)
                for (int dx = -reach; dx <= reach; dx++)
                {
                    if ((int)Math.Round(Math.Clamp(radius + 0.5 - Math.Sqrt(dx * dx + dy * dy), 0, 1) * 4) != quarter) continue;
                    int x0 = Math.Max(0, -dx), length = Math.Min(width, width - dx) - x0;
                    for (int y = Math.Max(0, -dy); y < Math.Min(height, height - dy); y++)
                    {
                        Span<byte> to = _outline.AsSpan(y * width + x0, length);
                        ReadOnlySpan<byte> from = source.AsSpan((y + dy) * width + x0 + dx, length);
                        int i = 0;
                        for (; i <= length - step; i += step) Vector.Max(new Vector<byte>(to[i..]), new Vector<byte>(from[i..])).CopyTo(to[i..]);
                        for (; i < length; i++) to[i] = Math.Max(to[i], from[i]);
                    }
                }
        }
    }

    /// The soft shadow: the outline blurred over a square of 2 * radius + 1 pixels, as sums (not yet
    /// divided), into _shadow. Down the columns, then along the rows, each as a window that slides.
    unsafe void Blur(int width, int height, int radius)
    {
        for (int y = 0; y < height; y++)
        {
            Span<ushort> to = _sums.AsSpan(y * width, width);
            if (y > 0) _sums.AsSpan((y - 1) * width, width).CopyTo(to);
            else
            {
                to.Clear();
                for (int k = 0; k < Math.Min(radius, height); k++) Add(to, _outline.AsSpan(k * width, width), 1);
            }
            if (y + radius < height) Add(to, _outline.AsSpan((y + radius) * width, width), 1);
            if (y - radius - 1 >= 0) Add(to, _outline.AsSpan((y - radius - 1) * width, width), -1);
        }
        fixed (ushort* sums = _sums, shadow = _shadow)
            for (int y = 0; y < height; y++)
            {
                ushort* row = sums + y * width, to = shadow + y * width;
                uint sum = 0;
                for (int x = 0; x < Math.Min(radius, width); x++) sum += row[x];
                for (int x = 0; x < width; x++)
                {
                    if (x + radius < width) sum += row[x + radius];
                    if (x - radius - 1 >= 0) sum -= row[x - radius - 1];
                    to[x] = (ushort)sum;
                }
            }

        static void Add(Span<ushort> to, ReadOnlySpan<byte> row, int sign)
        {
            for (int i = 0; i < to.Length; i++) to[i] = (ushort)(to[i] + sign * row[i]);
        }
    }
}
