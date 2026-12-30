// The construction sheet: the final state with the lines it was built on, to check the rules by eye.
using System.Globalization;
using System.Windows;
using System.Windows.Media;

static partial class Program
{
    static void Construction(string path, FontFamily roboto)
    {
        const double scale = 1.5;
        int w = (int)(Width * scale), h = (int)(Height * scale);
        var final = Frame(kind.End, w, h, scale);
        Save(Render(w, h, dc =>
        {
            dc.DrawImage(final, new Rect(0, 0, w, h));
            dc.PushTransform(new ScaleTransform(scale, scale));

            const string grid = "#28FFFFFF", letters = "#4FC3F7", gaps = "#F48FB1", canvas = "#FFD54F";
            double tileTop = Middle - unit / 2, tileRight = left + unit;

            Pen Pen(string colour, bool dashed = false) =>
                new(new SolidColorBrush(Parse(colour)), 1) { DashStyle = dashed ? new DashStyle([5, 4], 0) : DashStyles.Solid };
            void Across(double y, string colour, double from = 0, double to = Width, bool dashed = false) =>
                dc.DrawLine(Pen(colour, dashed), new Point(from, y), new Point(to, y));
            void Down(double x, string colour, double from = 0, double to = Height, bool dashed = false) =>
                dc.DrawLine(Pen(colour, dashed), new Point(x, from), new Point(x, to));
            void Note(string text, double x, double y, string colour) => // centred on x, or starting there when at the edge
                dc.DrawText(Label(text, colour), new Point(x < 20 ? x : x - Label(text, colour).Width / 2, y));
            FormattedText Label(string text, string colour) => new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(roboto, FontStyles.Normal, FontWeights.Medium, FontStretches.Normal), 13, new SolidColorBrush(Parse(colour)), 1);
            void Span(double from, double to, double y, string colour, string text)
            {
                Across(y, colour, from, to);
                Down(from, colour, y - 6, y + 6);
                Down(to, colour, y - 6, y + 6);
                Note(text, (from + to) / 2, y + 8, colour);
            }

            // U/4 grid, counted from the tile's corner.
            for (double x = left % (unit / 4); x < Width; x += unit / 4) Down(x, grid);
            for (double y = tileTop % (unit / 4); y < Height; y += unit / 4) Across(y, grid);

            // Letter lines of the S in the tile, carried across to the text.
            Across(capLine, letters);
            Across(baseLine, letters);
            Across(nameLine, letters, textLeft - 20, textRight + 20, true);
            Across(kindTop, letters, textLeft - 20, textRight + 20, true);
            Note("cap line of the S and of Scrubby", 8, capLine - 18, letters);
            Note("baseline of the S and of Player", 8, baseLine + 3, letters);
            void Tall(double from, double to, string text)
            {
                Down(textRight + 12, letters, from + 2, to - 2);
                dc.DrawText(Label(text, letters), new Point(textRight + 20, (from + to) / 2 - 8));
            }
            Tall(capLine, nameLine, "1.618");
            Tall(nameLine, kindTop, "1 (line gap)");
            Tall(kindTop, baseLine, "1");

            // The gap: S to tile, S to tile, tile to text.
            double below = tileTop + unit + 34, gap = letterBox.Left - left;
            foreach (double x in new[] { left, letterBox.Left, letterBox.Right, tileRight, textLeft }) Down(x, gaps, letterBox.Bottom + 6, below, true);
            Span(left, letterBox.Left, below, gaps, $"{gap:0.#}");
            Span(letterBox.Right, tileRight, below, gaps, $"{tileRight - letterBox.Right:0.#}");
            Span(tileRight, textLeft, below, gaps, $"{textLeft - tileRight:0.#}");

            // Canvas: its middle, the optical centre, the width of the lockup.
            Down(Width / 2, canvas, 90, dashed: true);
            Across(Height / 2, canvas, 0, textRight, true);
            Across(Middle, canvas);
            Note("optical centre", 8, Middle - 18, canvas);
            Note("geometric centre", 8, Height / 2 + 3, canvas);
            Span(left, textRight, 60, canvas, $"lockup {textRight - left:0} of {Width:0} = {(textRight - left) / Width:0.0 %}");
            Span(0, left, 60, canvas, $"{left:0}");
            Span(textRight, Width, 60, canvas, $"{Width - textRight:0}");
            Span(left, tileRight, tileTop - 34, "#FFFFFF", $"U = {unit:0.#}");
        }), path);
    }
}
