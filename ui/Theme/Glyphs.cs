using System.Windows;
using System.Windows.Media;

namespace FramePlayer.Ui;

/// <summary>
/// Text drawn letter by letter from the font file: about 20 times faster than WPF's own text layout, for lines that
/// change per frame and for list rows. No kerning, and only for plain Latin, Greek and Cyrillic text.
/// </summary>
internal static class Glyphs
{
    /// <summary>Whether every character is plain and in the font.</summary>
    public static bool CanDraw(GlyphTypeface? face, string text)
    {
        if (face is null) return false;
        foreach (char c in text)
            if ((c >= 0x300 && c < 0x370) || (c >= 0x530 && c is not ('–' or '—' or '…' or '’' or '‘' or '“' or '”')) || !face.CharacterToGlyphMap.ContainsKey(c)) return false;
        return true;
    }

    public static double Width(GlyphTypeface face, double size, ReadOnlySpan<char> text)
    {
        double width = 0;
        foreach (char c in text) width += Advance(face, c);
        return width * size;
    }

    /// <summary>Draws one line, centred in the given height.</summary>
    public static void Draw(DrawingContext dc, GlyphTypeface face, double size, string text, Brush brush, double height, double pixelsPerDip)
    {
        if (text.Length == 0) return;
        var glyphs = new ushort[text.Length];
        var advances = new double[text.Length];
        for (int i = 0; i < glyphs.Length; i++)
        {
            face.CharacterToGlyphMap.TryGetValue(text[i], out glyphs[i]);
            advances[i] = face.AdvanceWidths[glyphs[i]] * size;
        }
        double baseline = (height - face.Height * size) / 2 + face.Baseline * size;
        dc.DrawGlyphRun(brush, new GlyphRun(face, 0, false, size, (float)pixelsPerDip, glyphs, new Point(0, baseline), advances,
            null, null, null, null, null, null));
    }

    private static double Advance(GlyphTypeface face, char c) =>
        face.CharacterToGlyphMap.TryGetValue(c, out ushort glyph) ? face.AdvanceWidths[glyph] : 1;
}
