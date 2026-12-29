using System.Diagnostics;
using System.IO;
using System.Text;
using FramePlayer.Engine;
using FramePlayer.Ui;

namespace FramePlayer.Testing;

/// Tests for subtitles:
///   --subtest DIR   run with testclips\formats\h264_bframes_aac.mp4. Makes its material in testclips\subs
///                   with the bundled ffmpeg.exe, then checks track lists, cue reading, and the subtitles in
///                   the real window. Pictures and material notes go to DIR.
///   --subpace DIR   run with any video (meant for the real clip): short blocks of paced steps inside the decoded
///                   buffer, in turn without subtitles and with a different subtitle on every frame. Because the
///                   blocks alternate every few seconds, load from other programs hits both kinds alike.
///   --substep DIR   run with any video (meant for the real clip): the stepping self-test twice, without
///                   subtitles and with a different subtitle on every single frame, and the comparison.
sealed class SubTest(BareWindow window, TestHooks test)
{
    public static string? CheckDir, StepDir, PaceDir;
    public static bool Any => (CheckDir ?? StepDir ?? PaceDir) != null;

    public static bool TakeSwitch(string[] args, ref int i)
    {
        switch (args[i])
        {
            case "--subtest": CheckDir = Path.GetFullPath(args[++i]); return true;
            case "--substep": StepDir = Path.GetFullPath(args[++i]); return true;
            case "--subpace": PaceDir = Path.GetFullPath(args[++i]); return true;
            default: return false;
        }
    }

    readonly record struct Cue(double Start, double End, string Written, string Clean)
    {
        public Cue(double start, double end, string text) : this(start, end, text, text) { }
        public SubtitleCue Expected => new((long)Math.Round(Start * 1e6), (long)Math.Round(End * 1e6), Clean);
    }

    readonly record struct Box(int Count, int Left, int Top, int Right, int Bottom)
    {
        public int Width => Count == 0 ? 0 : Right - Left + 1;
        public int Height => Count == 0 ? 0 : Bottom - Top + 1;
        public override string ToString() => Count == 0 ? "nothing" : $"{Width}x{Height} at ({Left}, {Top})";
    }

    const string Slovenian = "Čas je, da greš. Šola že čaka: žaba, češnja, ŠČŽ.";
    const string Slovenian2 = "Žužek šviga čez cesto.\nŠe ČŠŽ in čšž, đ in ć.";
    const string Long = "This is a very long subtitle that goes on and on, far past anything a sensible subtitle writer would ever put on a single line, so that it has to be wrapped onto several lines and, because even three lines are not enough for all of it, cut off at the end of the third line with three dots, which is what this test is looking for, and it still goes on after that for a while.";

    // Times are whole frames at 60 and at 30 frames per second.
    static readonly Cue[] Cues =
    [
        new(1, 2, "First cue"),
        new(2.5, 3.5, "<i>Second cue</i>, <b>line one</b>\n<font color=\"#ff0000\">line two</font>", "Second cue, line one\nline two"),
        new(4, 5, "{\\an8}Line one of three\nLine two of three\nLine three of three", "Line one of three\nLine two of three\nLine three of three"),
        new(5.5, 6.5, Long),
        new(7, 8, "Earlier cue"),
        new(7.5, 8.5, "Later cue"),
        new(9, 9.5, Slovenian),
    ];
    static readonly Cue[] SlovenianCues = [new(1, 2, Slovenian), new(2.5, 3.5, Slovenian2)];
    static readonly Cue[] AssCues =
    [
        new(1, 2, @"{\an8\b1}Styled{\b0} {\i1}first{\i0} cue", "Styled first cue"),
        new(2.5, 3.5, @"{\pos(100,200)\c&H0000FF&}Red, placed\Nsecond line\hwith hard space", "Red, placed\nsecond line with hard space"),
        new(4, 5, @"{\p1}m 0 0 l 100 0 100 100 0 100{\p0}After the drawing", "After the drawing"),
        new(5.5, 6.5, @"Commas, in, the text {\fs20}stay", "Commas, in, the text stay"),
    ];
    static readonly Cue[] SlovenianAssCues = [new(1, 2, @"{\i1}" + Slovenian + @"{\i0}", Slovenian), new(2.5, 3.5, Slovenian2.Replace("\n", @"\N"), Slovenian2)];
    static readonly Cue[] VttCues =
    [
        new(1, 2, "<v Speaker>First <b>cue</b></v>", "First cue"),
        new(2.5, 3.5, "<c.yellow>Second cue</c>\nline two &amp; more", "Second cue\nline two & more"),
    ];

    static readonly Cue[] CyrillicCues = [new(1, 2, "Привет, как дела?"), new(2.5, 3.5, "Всё хорошо, спасибо.")];
    static readonly Cue[] WesternCues = [new(1, 2, "Où est le café ?"), new(2.5, 3.5, "Ça va très bien, garçon.")];
    static readonly Cue[] EverySecond = [.. Enumerable.Range(0, 30).Select(i => new Cue(i, i + 0.5, $"Second {i}"))];

    readonly Player _player = window.Player;
    string _material = "", _out = "";
    Subtitles Subs => _player.Subtitles;

    public void Run()
    {
        if (CheckDir != null) Check(CheckDir);
        if (PaceDir != null) ComparePaced(PaceDir);
        if (StepDir != null) CompareStepping(StepDir);
    }

    void Check(string folder)
    {
        _out = folder;
        Directory.CreateDirectory(folder);
        test.Line(test.FileInfo());
        test.Line();
        MakeMaterial();
        CheckLists();
        CheckCues();
        CheckLookup();
        CheckWindow();
        CheckLegibility();
        CheckHdr();
        CheckHuge();
    }

    // ---- material ----

    static string Stamp(double seconds, char comma, int digits = 3)
    {
        var t = TimeSpan.FromSeconds(seconds);
        string fraction = digits == 3 ? $"{t.Milliseconds:000}" : $"{t.Milliseconds / 10:00}";
        return $"{(int)t.TotalHours:00}:{t.Minutes:00}:{t.Seconds:00}{comma}{fraction}";
    }

    static string Srt(IEnumerable<Cue> cues) => string.Concat(cues.Select((c, i) =>
        $"{i + 1}\r\n{Stamp(c.Start, ',')} --> {Stamp(c.End, ',')}\r\n{c.Written.Replace("\n", "\r\n")}\r\n\r\n"));

    static string Ass(IEnumerable<Cue> cues) => """
        [Script Info]
        ScriptType: v4.00+
        PlayResX: 1280
        PlayResY: 720

        [V4+ Styles]
        Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
        Style: Default,Comic Sans MS,60,&H0000FFFF,&H000000FF,&H00000000,&H00000000,0,0,0,0,100,100,0,0,1,2,2,8,10,10,10,1

        [Events]
        Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text

        """ + string.Concat(cues.Select(c => $"Dialogue: 0,{Stamp(c.Start, '.', 2)[1..]},{Stamp(c.End, '.', 2)[1..]},Default,,0,0,0,,{c.Written}\n"));

    static string Vtt(IEnumerable<Cue> cues) => "WEBVTT\n\nNOTE a comment that is not a subtitle\n\n" + string.Concat(cues.Select((c, i) =>
        $"{(i == 0 ? "first\n" : "")}{Stamp(c.Start, '.')} --> {Stamp(c.End, '.')}{(i == 0 ? " line:0 position:50%" : "")}\n{c.Written}\n\n"));

    /// A Blu-ray picture subtitle stream with two (empty) screens: enough to be listed as a picture track.
    static byte[] Pgs()
    {
        var file = new MemoryStream();
        foreach (int seconds in new[] { 1, 2 })
        {
            Segment(0x16, [0x05, 0x00, 0x02, 0xD0, 0x10, 0x00, (byte)seconds, 0x80, 0x00, 0x00, 0x00]); // presentation: 1280x720, no objects
            Segment(0x80, []);                                                                           // end of the screen

            void Segment(byte kind, byte[] body)
            {
                uint pts = (uint)seconds * 90000;
                file.Write([(byte)'P', (byte)'G', (byte)(pts >> 24), (byte)(pts >> 16), (byte)(pts >> 8), (byte)pts, 0, 0, 0, 0, kind, (byte)(body.Length >> 8), (byte)body.Length]);
                file.Write(body);
            }
        }
        return file.ToArray();
    }

    void Ffmpeg(string arguments)
    {
        var info = new ProcessStartInfo(Path.Combine(ClipTest.FindUp(@"tools\ffmpeg\bin"), "ffmpeg.exe"), "-hide_banner -loglevel error -y " + arguments)
        {
            WorkingDirectory = _material, UseShellExecute = false, RedirectStandardError = true, CreateNoWindow = true,
        };
        using Process process = Process.Start(info)!;
        string errors = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException($"ffmpeg {arguments}\n{errors}");
    }

    void MakeMaterial()
    {
        string formats = Path.GetDirectoryName(test.FilePath)!, slow = Path.Combine(formats, "h264_nob_30fps.mkv");
        _material = Path.GetFullPath(Path.Combine(formats, "..", "subs"));
        Directory.CreateDirectory(_material);
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Encoding plain = new UTF8Encoding(false), marked = new UTF8Encoding(true), central = Encoding.GetEncoding(1250);

        Write("sub60.srt", Srt(Cues), plain);
        Write("sub60.bom.srt", Srt(Cues), marked);
        Write("sub60.sl.srt", Srt(SlovenianCues), central);      // the language in the name says which code page
        Write("sub60.cp1250.srt", Srt(SlovenianCues), central);  // only the bytes can tell
        Write("sub60.styled.ass", Ass(AssCues), plain);
        Write("sub60.en.vtt", Vtt(VttCues), plain);
        foreach (string decoy in new[] { "sub60_other.srt", "sub60.txt", "sub6.srt", "sub60.srt.bak" }) Write(decoy, Srt(Cues), plain); // must not be listed
        Write("slovenian.ass", Ass(SlovenianAssCues), plain);
        Write("utf16.srt", Srt(SlovenianCues), Encoding.Unicode); // with its mark, as Windows Notepad saves "Unicode"
        Write("cyrillic.srt", Srt(CyrillicCues), Encoding.GetEncoding(1251));
        Write("western.srt", Srt(WesternCues), Encoding.GetEncoding(1252));
        File.WriteAllBytes(Path.Combine(_material, "pictures.sup"), Pgs());
        var legible = new Cue[] { new(0.5, 2.5, "The quick brown fox jumps over the lazy dog\nČŠŽ čšž 0123456789, white on anything?") };
        Write("dark.srt", Srt(legible), plain);
        Write("bright.srt", Srt(legible), plain);
        // Far more subtitles than any film has: one every 40 ms for more than two hours.
        static IEnumerable<Cue> Many(int count) => Enumerable.Range(0, count).Select(i => new Cue(i * 0.04, i * 0.04 + 0.04, $"Subtitle number {i} of very many"));
        Write("every_second.srt", Srt(EverySecond), plain);
        Write("huge.srt", Srt(Many(200_000)), plain);
        Write("embed100k.srt", Srt(Many(100_000)), plain);

        Ffmpeg($"-i \"{test.FilePath}\" -i sub60.srt -map 0:v -map 1 -c copy -c:s mov_text -metadata:s:s:0 language=eng sub60.mp4");
        Ffmpeg($"-i \"{slow}\" -i sub60.srt -i slovenian.ass -f sup -i pictures.sup -map 0:v -map 1 -map 2 -map 3 -c copy -c:s:0 srt -c:s:1 ass -c:s:2 copy " +
            "-metadata:s:s:0 language=eng -metadata:s:s:0 title=English -metadata:s:s:1 language=slv -metadata:s:s:1 title=Slovenščina -metadata:s:s:2 language=ger sub30.mkv");
        Ffmpeg($"-i \"{Path.Combine(formats, "..", "av", "av_720p30_h264_mp3mono_44k.mkv")}\" -i every_second.srt -map 0:v -map 1 -c copy -c:s srt long30.mkv");
        Ffmpeg("-f lavfi -i color=c=black:s=1280x720:r=60:d=3 -c:v libopenh264 -pix_fmt yuv420p dark.mp4");
        Ffmpeg("-f lavfi -i color=c=white:s=1280x720:r=60:d=3 -c:v libopenh264 -pix_fmt yuv420p bright.mp4");
        // In two steps: in one, this ffmpeg sometimes gives up with "Cannot allocate memory" when the PC is busy.
        Ffmpeg("-i embed100k.srt -c:s srt embed100k.mkv");
        Ffmpeg($"-i \"{test.FilePath}\" -i embed100k.mkv -map 0:v -map 1 -c copy -metadata:s:s:0 language=eng huge.mkv");
        test.Line($"Material made in {_material}: {Directory.GetFiles(_material).Length} files");
        test.Line();

        void Write(string name, string text, Encoding encoding) => File.WriteAllText(Path.Combine(_material, name), text, encoding);
    }

    string Material(string name) => Path.Combine(_material, name);

    // ---- reading ----

    void CheckLists()
    {
        test.Line("Track lists:");
        Listed("sub60.mp4",
            "English|eng||mov_text|True|in",
            "sub60.srt|||srt|True|file", "sub60.bom.srt|||srt|True|file", "sub60.cp1250.srt|||srt|True|file",
            "sub60.en.vtt|en||vtt|True|file", "sub60.sl.srt|sl||srt|True|file", "sub60.styled.ass|||ass|True|file");
        Listed("sub30.mkv",
            "English|eng|English|subrip|True|in", "Slovenian - Slovenščina|slv|Slovenščina|ass|True|in", "German|ger||hdmv_pgs_subtitle|False|in");
        Listed("dark.mp4", "dark.srt|||srt|True|file");
        test.Expect(SubtitleReader.List(test.FilePath, default).Count == 0, "a video without subtitles has an empty list");

        void Listed(string video, params string[] expected)
        {
            var found = SubtitleReader.List(Material(video), default)
                .Select(t => $"{t.Name}|{t.Language}|{t.Title}|{t.Codec}|{t.Supported}|{(t.External ? "file" : "in")}").ToList();
            foreach (string line in found) test.Line($"    {video}: {line}");
            test.Expect(found.SequenceEqual(expected), $"{video}: {expected.Length} tracks, as expected (name|language|title|kind|can be shown|where)");
        }
    }

    static List<SubtitleCue> Read(string file, int stream = -1, string? language = null, long near = 0)
    {
        var cues = new SubtitleCues();
        SubtitleReader.Read(file, stream, language, near, cues.Add, default);
        return [.. cues.All];
    }

    void CheckCues()
    {
        test.Line("Cues:");
        SubtitleCue[] all = [.. Cues.Select(c => c.Expected)], slovenian = [.. SlovenianCues.Select(c => c.Expected)];
        Same("sub60.srt (UTF-8)", Read(Material("sub60.srt")), all);
        Same("sub60.bom.srt (UTF-8 with mark)", Read(Material("sub60.bom.srt")), all);
        Same("sub60.sl.srt (Windows-1250, language in the name)", Read(Material("sub60.sl.srt"), language: "sl"), slovenian);
        Same("sub60.cp1250.srt (Windows-1250, told from its bytes)", Read(Material("sub60.cp1250.srt")), slovenian);
        Same("sub60.styled.ass", Read(Material("sub60.styled.ass")), [.. AssCues.Select(c => c.Expected)]);
        Same("sub60.en.vtt", Read(Material("sub60.en.vtt")), [.. VttCues.Select(c => c.Expected)]);
        Same("sub30.mkv track 1 (SRT)", Read(Material("sub30.mkv"), 1), all);
        Same("sub30.mkv track 2 (ASS, Slovenian)", Read(Material("sub30.mkv"), 2), [.. SlovenianAssCues.Select(c => c.Expected)]);
        // An MP4 text track cannot hold two subtitles at once: FFmpeg ended "Earlier cue" where "Later cue" begins when it wrote the file.
        SubtitleCue[] oneAtATime = [.. all.Select((c, i) => i + 1 < all.Length && all[i + 1].Start < c.End ? c with { End = all[i + 1].Start } : c)];
        Same("sub60.mp4 track 1 (MP4 text)", Read(Material("sub60.mp4"), 1), oneAtATime);
        // A longer video, read as if the viewer were at 20 s: that part comes first, the result is the same.
        var order = new List<SubtitleCue>();
        SubtitleReader.Read(Material("long30.mkv"), 1, null, 20_000_000, order.Add, default);
        Same("long30.mkv read from 20 s", Read(Material("long30.mkv"), 1, near: 20_000_000), [.. EverySecond.Select(c => c.Expected)]);
        test.Expect(order.Count > 0 && order[0].Start is >= 10_000_000 and <= 20_000_000 && order[^1].Start < order[0].Start,
            $"read from 20 s: the first cue to arrive is the one at {order[0].Start / 1e6:F0} s, the last one the one at {order[^1].Start / 1e6:F0} s");

        Same("utf16.srt (UTF-16 with mark)", Read(Material("utf16.srt")), slovenian);
        Same("cyrillic.srt (Windows-1251, told from its bytes)", Read(Material("cyrillic.srt")), [.. CyrillicCues.Select(c => c.Expected)]);
        string western = SubtitleReader.LegacyCharset(Material("western.srt"), null)!;
        if (western == "CP1252") Same("western.srt (Windows-1252, as this PC is set up)", Read(Material("western.srt")), [.. WesternCues.Select(c => c.Expected)]);
        else test.Line($"    western.srt (Windows-1252, no letter that settles it): read as {western}, the code page this PC is set to; not checked");

        string text = string.Join(" ", slovenian.Select(c => c.Text));
        test.Expect("čšžČŠŽđć".All(text.Contains), "the Slovenian letters č š ž Č Š Ž đ ć are all there");
        test.Expect(SubtitleReader.LegacyCharset(Material("sub60.srt"), null) == null && SubtitleReader.LegacyCharset(Material("sub60.bom.srt"), null) == null
            && SubtitleReader.LegacyCharset(Material("sub60.cp1250.srt"), null) == "CP1250", "UTF-8 files are left alone, the Windows-1250 one is recognised");
        bool refused;
        try { Read(Material("sub30.mkv"), 3); refused = false; }
        catch (PlayerException) { refused = true; }
        test.Expect(refused, "the picture track is refused, not decoded");

        void Same(string what, List<SubtitleCue> found, SubtitleCue[] expected)
        {
            bool ok = found.SequenceEqual(expected);
            test.Expect(ok, $"{what}: {found.Count} cues with exact times and clean text");
            if (ok) return;
            for (int i = 0; i < Math.Max(found.Count, expected.Length); i++)
                if (i >= found.Count || i >= expected.Length || found[i] != expected[i])
                    test.Line($"      cue {i}: found {(i < found.Count ? Show(found[i]) : "nothing")}, expected {(i < expected.Length ? Show(expected[i]) : "nothing")}");
        }

        static string Show(SubtitleCue c) => $"[{c.Start}..{c.End} \"{c.Text.Replace("\n", "\\n")}\"]";
    }

    void CheckLookup()
    {
        test.Line("Lookup:");
        var cues = new SubtitleCues();
        foreach (Cue c in Cues.Reverse()) cues.Add(c.Expected); // out of order on purpose
        foreach (Cue c in Cues) cues.Add(c.Expected);           // and everything twice
        test.Expect(cues.Count == Cues.Length && cues.All.SequenceEqual(Cues.Select(c => c.Expected)), "cues added in any order end up sorted, repeats are dropped");
        test.Expect(cues.At(999_999) == (long.MinValue, 1_000_000, "") && cues.At(1_000_000) == (1_000_000, 2_000_000, "First cue")
            && cues.At(1_999_999) == (1_000_000, 2_000_000, "First cue") && cues.At(2_000_000) == (2_000_000, 2_500_000, ""),
            "a cue shows from its start time up to, not including, its end time");
        test.Expect(cues.At(7_250_000) == (7_000_000, 7_500_000, "Earlier cue") && cues.At(7_750_000) == (7_500_000, 8_000_000, "Earlier cue\nLater cue")
            && cues.At(8_250_000) == (8_000_000, 8_500_000, "Later cue"), "cues that overlap are stacked, the earlier one above");
        test.Expect(cues.At(9_600_000) == (9_500_000, long.MaxValue, "") && cues.At(3_600_000_000) is (> 9_500_000 and < 3_600_000_000, long.MaxValue, ""), "after the last cue nothing shows");
    }

    // ---- in the window ----

    void Open(string path, Func<SubtitleTrack, bool>? choose = null)
    {
        VideoIndex? before = _player.Index;
        _player.Open(path);
        TestHooks.WaitUntil(() => _player.Index is { } now && now != before && now.Path == path && _player.ShownFrame >= 0 && _player.SubtitlesListed, "opening " + path);
        if (choose != null) Select(_player.SubtitleTracks.First(choose));
    }

    void Select(SubtitleTrack? track)
    {
        _player.SelectSubtitles(track);
        TestHooks.WaitUntil(() => _player.SubtitleState != SubtitleLoadState.Loading, "the subtitles to be read");
    }

    void Settle() => TestHooks.WaitUntil(() => Subs.Settled, "the subtitle thread");

    void StepTo(int frame)
    {
        if (Math.Abs(frame - _player.ShownFrame) > 5) test.GoTo(Math.Max(0, frame - 3));
        while (_player.ShownFrame != frame)
        {
            int next = _player.ShownFrame + Math.Sign(frame - _player.ShownFrame);
            _player.Step(next - _player.ShownFrame);
            TestHooks.WaitUntil(() => _player.ShownFrame == next, $"frame {next}");
        }
    }

    /// The window's picture as Capture gives it (8-bit, standard colours), with the subtitles switched on or off.
    PictureData Picture(int frame, bool on)
    {
        _player.SubtitlesOn = on;
        Settle();
        return test.Capture(frame, asShownInWindow: true);
    }

    /// What really goes to the screen, read back from the window's back buffer.
    (int Width, int Height, float[] Rgba, float SdrWhite) Screen(bool on)
    {
        _player.SubtitlesOn = on;
        Settle();
        return _player.ReadWindowRgba().Result ?? throw new InvalidOperationException("Nothing on screen");
    }

    /// Where two pictures of the window differ at all: every pixel the subtitles touch (as far as the picture under them lets it show).
    static Box Changed(PictureData with, PictureData without) =>
        Extent(with.Width, with.Height, i => with.Bgrx[i * 4] != without.Bgrx[i * 4] || with.Bgrx[i * 4 + 1] != without.Bgrx[i * 4 + 1] || with.Bgrx[i * 4 + 2] != without.Bgrx[i * 4 + 2]);

    /// Where the letters themselves are: white with subtitles, something else without.
    static Box Letters(PictureData with, PictureData without) =>
        Extent(with.Width, with.Height, i => Math.Min(with.Bgrx[i * 4], Math.Min(with.Bgrx[i * 4 + 1], with.Bgrx[i * 4 + 2])) >= 250
            && Math.Min(without.Bgrx[i * 4], Math.Min(without.Bgrx[i * 4 + 1], without.Bgrx[i * 4 + 2])) < 250);

    static Box Extent(int width, int height, Func<int, bool> counts)
    {
        int count = 0, left = int.MaxValue, top = int.MaxValue, right = -1, bottom = -1;
        for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                if (counts(y * width + x))
                {
                    count++;
                    (left, top, right, bottom) = (Math.Min(left, x), Math.Min(top, y), Math.Max(right, x), Math.Max(bottom, y));
                }
        return new Box(count, left, top, right, bottom);
    }

    /// Step to a frame and look at it with and without subtitles: in the captured picture and in what goes to the screen.
    (Box Changed, Box Letters, PictureData With) Look(int frame, string? save = null)
    {
        StepTo(frame);
        var (off, screenOff) = (Picture(frame, false), Screen(false));
        var (on, screenOn) = (Picture(frame, true), Screen(true));
        if (save != null) TestHooks.SavePng(on, Path.Combine(_out, save + ".png"));
        Box changed = Changed(on, off);
        Box onScreen = Extent(screenOn.Width, screenOn.Height, i => Enumerable.Range(0, 3).Any(c => Math.Abs(screenOn.Rgba[i * 4 + c] - screenOff.Rgba[i * 4 + c]) > 1e-3));
        if ((changed.Count > 0) != (onScreen.Count > 0) || Math.Abs(changed.Left - onScreen.Left) > 12 || Math.Abs(changed.Bottom - onScreen.Bottom) > 12)
            test.Expect(false, $"frame {frame}: the screen ({onScreen}) and the captured picture ({changed}) disagree");
        return (changed, Letters(on, off), on);
    }

    /// The frames just outside and just inside a cue: nothing, subtitle, subtitle, nothing.
    void Edges(string what, int first, int last, string? save = null)
    {
        Box before = Look(first - 1).Changed, start = Look(first, save).Changed, end = Look(last).Changed, after = Look(last + 1).Changed;
        test.Expect(before.Count == 0 && start.Count > 0 && end.Count > 0 && after.Count == 0,
            $"{what}: frame {first - 1} {before}, frame {first} {start}, frame {last} {end}, frame {last + 1} {after}");
    }

    void CheckWindow()
    {
        test.Line($"In the window (subtitle font: {Subs.Font}):");
        test.Expect(Subs.Font.Equals("Roboto-Medium.ttf", StringComparison.OrdinalIgnoreCase), "the subtitle font is the app's own Roboto Medium");

        // A file next to the video, at 60 frames per second: 1 s = frame 60.
        Open(Material("sub60.mp4"));
        test.Expect(_player.SelectedSubtitles == null && _player.SubtitleDelayMs == 0, "a newly opened video has no track selected and delay 0");
        test.Expect(_player.DefaultSubtitles is { Name: "sub60.srt" }, "the default track is the subtitle file with the video's name");
        StepTo(60);
        PictureData none = Picture(60, true);
        Select(_player.DefaultSubtitles);
        test.Expect(_player.SubtitleState == SubtitleLoadState.Ready && Subs.Cues!.Count == Cues.Length, "the file is read: 7 cues");
        Edges("sub60.srt, cue 1 s to 2 s", 60, 119, "01_first_frame_of_cue");
        _player.SubtitleDelayMs = 250;
        Edges("delay +250 ms (15 frames later)", 75, 134);
        _player.SubtitleDelayMs = -250;
        Edges("delay -250 ms (15 frames earlier)", 45, 104);
        _player.SubtitleDelayMs = 0;

        StepTo(60);
        PictureData off = Picture(60, false), on = Picture(60, true);
        test.Expect(off.Bgrx.AsSpan().SequenceEqual(none.Bgrx) && !on.Bgrx.AsSpan().SequenceEqual(none.Bgrx), "switched off, the picture is exactly the one without any track");

        // Where and how big. The letters of "First cue" stand on the baseline and reach up to capital height.
        int w = on.Width, h = on.Height;
        double line = SubtitleRaster.LineHeight(h), bottom = h - Math.Round(h * SubtitleRaster.BottomShare);
        var (changed, letters, _) = Look(60);
        test.Line($"    window {w}x{h}: one line is {line:F1} px, the text's lower edge is at y = {bottom}");
        test.Expect(Math.Abs((letters.Left + letters.Right + 1) / 2.0 - w / 2.0) <= 3, $"one line: centred (letters {letters})");
        test.Expect(letters.Bottom < bottom && letters.Bottom > bottom - 0.4 * line && letters.Height > 0.45 * line && letters.Height < 0.9 * line,
            $"one line: the letters are {letters.Height} px high and stand {bottom - letters.Bottom - 1} px above the lower edge");
        test.Expect(Inside(changed, w, h) && changed.Bottom < bottom + 0.3 * line, $"one line: outline and shadow included it is {changed}, inside the video area");

        var two = Look(165, "02_two_lines");
        test.Expect(two.Letters.Height > 1.4 * line && two.Letters.Height < 2 * line, $"two lines: letters {two.Letters}");
        var three = Look(270, "03_three_lines");
        test.Expect(three.Letters.Height > 2.4 * line && three.Letters.Height < 3 * line && Math.Abs(three.Letters.Bottom - letters.Bottom) <= line * 0.3,
            $"three lines: letters {three.Letters}, the last line where a single line stands");
        var longCue = Look(360, "04_very_long_cue");
        test.Expect(longCue.Letters.Height > 2.4 * line && longCue.Letters.Height < 3 * line && longCue.Letters.Width <= w * SubtitleRaster.WidthShare + 2
            && longCue.Letters.Width > w * 0.6 && Inside(longCue.Changed, w, h),
            $"very long cue: wrapped to three lines within 80 % of the width ({w * SubtitleRaster.WidthShare:F0} px): letters {longCue.Letters}");
        var stacked = Look(465, "05_two_cues_at_once");
        test.Expect(stacked.Letters.Height > 1.4 * line && stacked.Letters.Height < 2 * line, $"two cues at once: two lines, letters {stacked.Letters}");
        var slovenian = Look(550, "06_slovenian");
        test.Expect(slovenian.Letters.Count > 0, $"Slovenian cue: letters {slovenian.Letters}");

        // Zoom, pan and rotation move the picture, never the subtitles.
        Box fit = Look(360).Letters;
        PictureData fitPicture = Picture(360, false);
        _player.ChangeView((v, s) => v.ZoomAt(s, 3 / v.ActualScale(s), s.WindowW / 2.0, s.WindowH / 2.0));
        _player.Pan(240, -130);
        var zoomed = Look(360, "07_zoomed_and_panned");
        bool moved = !Picture(360, false).Bgrx.AsSpan().SequenceEqual(fitPicture.Bgrx);
        _player.RotateCw();
        var turned = Look(360, "08_zoomed_panned_rotated");
        _player.ResetZoom();
        var upright = Look(360, "09_rotated");
        for (int i = 0; i < 3; i++) _player.RotateCw();
        test.Expect(moved && Near(zoomed.Letters, fit) && Near(turned.Letters, fit) && Near(upright.Letters, fit),
            $"zoomed 300 % and panned {zoomed.Letters}, also rotated {turned.Letters}, rotated only {upright.Letters}: the subtitle stays where it is ({fit})");

        // A step onto a subtitle: is its picture there with the frame's first draw?
        StepTo(56);
        Settle();
        var draws = new List<(int Frame, bool Subtitle)>();
        _player.StepDrawn = d => draws.Add((d.Frame, Subs.Showing));
        for (int frame = 57; frame <= 62; frame++)
        {
            _player.Step(1);
            TestHooks.WaitUntil(() => _player.ShownFrame == frame, $"frame {frame}");
            Thread.Sleep(50);
        }
        _player.StepDrawn = null;
        test.Expect(draws.SequenceEqual([(57, false), (58, false), (59, false), (60, true), (61, true), (62, true)]),
            $"stepping 57 to 62, subtitle on the first draw of each frame: {string.Join(" ", draws.Select(d => $"{d.Frame}:{(d.Subtitle ? "yes" : "no")}"))}");

        // Playing: frames 60 to 119 carry the first cue, 150 to 209 the second.
        test.GoTo(0);
        Settle();
        var played = new List<(int Frame, bool Subtitle)>();
        _player.Muted = true;
        _player.StepDrawn = d => played.Add((d.Frame, Subs.Showing));
        _player.Play();
        TestHooks.WaitUntil(() => _player.ShownFrame >= 230, "playing to frame 230");
        _player.Pause();
        Thread.Sleep(50);
        _player.StepDrawn = null;
        static bool Due(int frame) => frame is >= 60 and < 120 or >= 150 and < 210;
        int wrongly = played.Count(p => p.Subtitle && !Due(p.Frame)), late = played.Count(p => !p.Subtitle && Due(p.Frame));
        test.Expect(wrongly == 0 && late <= 2, $"playing frames 0 to {played[^1].Frame} ({played.Count} shown): {late} frames drawn without the subtitle that was due (limit 2), {wrongly} with one that was not");

        // A narrow window, and a low one where the smallest size applies.
        Resize(430, 900);
        var narrow = Look(360, "10_narrow_window");
        (w, h) = (narrow.With.Width, narrow.With.Height);
        line = SubtitleRaster.LineHeight(h);
        test.Expect(narrow.Letters.Width <= w * SubtitleRaster.WidthShare + 2 && narrow.Letters.Height < 3 * line && narrow.Letters.Height > 2.4 * line && Inside(narrow.Changed, w, h),
            $"narrow window {w}x{h}: letters {narrow.Letters}, all of it {narrow.Changed}: three lines inside the video area");
        Resize(700, 260);
        var low = Look(270, "11_low_window");
        (w, h) = (low.With.Width, low.With.Height);
        test.Expect(SubtitleRaster.LineHeight(h) == 18 && low.Letters.Height > 2.4 * 18 && low.Letters.Height < 3 * 18 && Inside(low.Changed, w, h),
            $"low window {w}x{h}: lines of the smallest size (18 px), letters {low.Letters}, all of it {low.Changed}");
        Resize(1600, 900);

        // Tracks inside the files.
        Select(_player.SubtitleTracks.First(t => t.Codec == "mov_text"));
        Edges("sub60.mp4, text track inside the MP4", 60, 119);
        Select(null);
        test.Expect(Look(60).Changed.Count == 0, "track 'none': nothing is drawn");
        Open(Material("sub30.mkv"));
        test.Expect(_player.DefaultSubtitles is { Language: "eng", External: false }, "sub30.mkv: the default is the first text track");
        Select(_player.SubtitleTracks.First(t => !t.Supported));
        test.Expect(_player.SelectedSubtitles == null, "the picture track cannot be selected");
        Select(_player.DefaultSubtitles);
        Edges("sub30.mkv SRT track at 30 frames per second, cue 1 s to 2 s", 30, 59);
        _player.SubtitleDelayMs = 250;
        Edges("the same with delay +250 ms (first frame at or after 1.25 s is 38, last before 2.25 s is 67)", 38, 67);
        Select(_player.SubtitleTracks[1]);
        test.Expect(_player.SubtitleDelayMs == 250, "the delay stays when the track is changed");
        _player.SubtitleDelayMs = 0;
        Edges("sub30.mkv ASS track (Slovenian)", 30, 59, "12_mkv_ass_track_slovenian");

        static bool Inside(Box box, int width, int height) => box.Count > 0 && box.Left >= 0 && box.Top >= 0 && box.Right < width && box.Bottom < height;
        static bool Near(Box a, Box b) => Math.Abs(a.Left - b.Left) <= 1 && Math.Abs(a.Top - b.Top) <= 1 && Math.Abs(a.Right - b.Right) <= 1 && Math.Abs(a.Bottom - b.Bottom) <= 1;
    }

    void Resize(int width, int height)
    {
        (int, int) Size() { PictureData p = _player.Capture(asShownInWindow: true).Result!.Value.Picture; return (p.Width, p.Height); }
        var before = Size();
        window.Dispatcher.Invoke(() => (window.Width, window.Height) = (width, height));
        TestHooks.WaitUntil(() => Size() != before, $"the window to be {width} x {height}");
        Thread.Sleep(300);
    }

    void CheckLegibility()
    {
        test.Line("On a black and on a white picture:");
        foreach (string name in new[] { "dark", "bright" })
        {
            Open(Material(name + ".mp4"), t => t.External);
            var (changed, letters, with) = Look(60, $"13_on_{name}_picture");
            // Around the letters: how dark is the darkest pixel (the outline), how bright the brightest (the letters)?
            int darkest = 255, brightest = 0;
            for (int y = changed.Top; y <= changed.Bottom; y++)
                for (int x = changed.Left; x <= changed.Right; x++)
                {
                    int i = (y * with.Width + x) * 4, level = (with.Bgrx[i] + with.Bgrx[i + 1] + with.Bgrx[i + 2]) / 3;
                    (darkest, brightest) = (Math.Min(darkest, level), Math.Max(brightest, level));
                }
            test.Expect(changed.Count > 0 && darkest < 30 && brightest > 245, $"{name} picture: within the subtitle the darkest pixel is {darkest} and the brightest {brightest} of 255 (letters {letters}, all of it {changed})");
        }
    }

    // ---- HDR ----

    void CheckHdr()
    {
        test.Line($"HDR ({_player.OutputInfo}):");
        if (!_player.Hdr)
        {
            test.Line("  NOT VERIFIED: the monitor is not in HDR mode, so the window is drawn in standard colours.");
            return;
        }
        string hdrClip = Path.GetFullPath(Path.Combine(_material, "..", "..", "proof", "out", "test_4k60_hlg_tagged.mov"));
        foreach (string video in new[] { Material("dark.mp4"), Material("sub60.mp4"), hdrClip }.Where(File.Exists))
        {
            Open(video);
            Select(_player.AddSubtitleFile(Material("dark.srt")));
            StepTo(60);
            PictureData off = Picture(60, false), on = Picture(60, true);
            var screenOff = Screen(false);
            var screenOn = Screen(true);
            // The middle of the letters: fully white in the 8-bit capture. What is there on the real HDR screen?
            float white = screenOn.SdrWhite, lowest = float.MaxValue, highest = 0, brightestSubtitle = 0, brightestVideo = 0;
            int letters = 0, tooBright = 0;
            for (int i = 0; i < on.Width * on.Height; i++)
            {
                bool touched = on.Bgrx[i * 4] != off.Bgrx[i * 4] || on.Bgrx[i * 4 + 1] != off.Bgrx[i * 4 + 1] || on.Bgrx[i * 4 + 2] != off.Bgrx[i * 4 + 2];
                bool letter = on.Bgrx[i * 4] == 255 && on.Bgrx[i * 4 + 1] == 255 && on.Bgrx[i * 4 + 2] == 255 && touched;
                for (int c = 0; c < 3; c++)
                {
                    float value = screenOn.Rgba[i * 4 + c];
                    brightestVideo = Math.Max(brightestVideo, screenOff.Rgba[i * 4 + c]);
                    // Where the video under a half-transparent edge is brighter than white, it shines through: that is the video, not the subtitle.
                    if (touched && value > Math.Max(white, screenOff.Rgba[i * 4 + c]) * 1.01f) tooBright++;
                    if (touched && Math.Abs(value - screenOff.Rgba[i * 4 + c]) > 1e-3) brightestSubtitle = Math.Max(brightestSubtitle, value);
                    if (letter) (lowest, highest) = (Math.Min(lowest, value), Math.Max(highest, value));
                }
                if (letter) letters++;
            }
            test.Line($"    {Path.GetFileName(video)}: window {screenOn.Width}x{screenOn.Height}; standard white is {white * 80:F0} nits = {white:F3} on the screen's scale; " +
                $"the video itself reaches {brightestVideo:F3} ({brightestVideo * 80:F0} nits)");
            test.Expect(letters > 500 && Math.Abs(lowest / white - 1) < 0.01 && Math.Abs(highest / white - 1) < 0.01,
                $"{Path.GetFileName(video)}: {letters} pixels inside the letters, all between {lowest:F3} and {highest:F3} = standard white");
            test.Expect(tooBright == 0, $"{Path.GetFileName(video)}: {tooBright} pixels are brighter with the subtitle than both standard white and the video under it (brightest pixel the subtitle touches: {brightestSubtitle:F3})");
        }
    }

    // ---- a huge track ----

    void CheckHuge()
    {
        test.Line("A video with a huge subtitle track (huge.mkv: 100,000 cues inside, 200,000 in huge.srt next to it):");
        string video = Material("huge.mkv");
        var results = new Dictionary<string, List<(double First, double Step)>> { ["no track"] = [], ["track inside"] = [], ["file"] = [] };
        double firstCue = 0, allCues = 0;
        for (int round = 0; round < 6; round++)
            foreach (string kind in results.Keys)
            {
                VideoIndex? before = _player.Index;
                var clock = Stopwatch.StartNew();
                _player.Open(video);
                if (kind != "no track")
                {
                    // As the main window does for "show subtitles when a video has them": choose the moment the list is there.
                    TestHooks.WaitUntil(() => _player.Index != before && _player.SubtitlesListed, "the track list");
                    _player.SelectSubtitles(_player.SubtitleTracks.First(t => t.External == (kind == "file")));
                }
                TestHooks.WaitUntil(() => _player.Index is { } now && now != before && _player.ShownFrame >= 0, "the first frame");
                double first = clock.Elapsed.TotalMilliseconds;
                clock.Restart();
                var drawn = new List<DrawnStep>(); // the player's own clock, from the step asked for to its draw call
                _player.StepDrawn = drawn.Add;
                _player.Step(1, Stopwatch.GetTimestamp());
                TestHooks.WaitUntil(() => _player.ShownFrame == 1 && drawn.Count > 0, "the first step");
                _player.StepDrawn = null;
                double step = drawn[0].Issued;
                if (round > 0) results[kind].Add((first, step)); // the first round warms up the file cache
                if (kind == "track inside" && round == 5)
                {
                    TestHooks.WaitUntil(() => Subs.Cues is { Count: > 0 }, "the first cue");
                    firstCue = first + step + clock.Elapsed.TotalMilliseconds;
                    TestHooks.WaitUntil(() => _player.SubtitleState == SubtitleLoadState.Ready, "all cues", 120);
                    allCues = first + step + clock.Elapsed.TotalMilliseconds;
                    test.Expect(Subs.Cues!.Count == 100_000, $"all 100,000 cues read; first one there {firstCue:F0} ms after Open, all {allCues:F0} ms after Open");
                }
                if (kind == "file" && round == 5)
                {
                    TestHooks.WaitUntil(() => _player.SubtitleState == SubtitleLoadState.Ready, "all cues", 120);
                    test.Expect(Subs.Cues!.Count == 200_000, $"all 200,000 cues of the file read {first + step + clock.Elapsed.TotalMilliseconds:F0} ms after Open");
                    StepTo(60);
                    Settle();
                    test.Expect(Look(60, "14_huge_track").Changed.Count > 0, "and they show");
                }
            }
        foreach (var (kind, times) in results)
            test.Line($"    {kind,-13} Open to first frame: median {Median(times.Select(t => t.First)):F1} ms (min {times.Min(t => t.First):F1}, max {times.Max(t => t.First):F1});" +
                $" first step: median {Median(times.Select(t => t.Step)):F1} ms (max {times.Max(t => t.Step):F1})");
        double plain = Median(results["no track"].Select(t => t.First)), plainStep = Median(results["no track"].Select(t => t.Step));
        foreach (string kind in new[] { "track inside", "file" })
        {
            double first = Median(results[kind].Select(t => t.First)), step = Median(results[kind].Select(t => t.Step));
            test.Expect(first < plain * 1.15 + 5 && step < plainStep + 5,
                $"{kind} selected at once: first frame {first - plain:+0.0;-0.0} ms, first step {step - plainStep:+0.0;-0.0} ms against no track (limits: 15 % + 5 ms, 5 ms)");
        }

        static double Median(IEnumerable<double> values) { var sorted = values.Order().ToList(); return sorted[sorted.Count / 2]; }
    }

    // ---- stepping with and without ----

    /// Other builders' tests use the same graphics card: how many are running?
    static int Others() => Process.GetProcesses().Count(p => p.ProcessName is "FramePlayer" or "Scrubby" or "ffmpeg") - 1;

    /// A subtitle file with one cue per frame of the open video, each with other words, so that every single step needs a new subtitle picture.
    string EveryFrame(string folder)
    {
        _out = folder;
        Directory.CreateDirectory(folder);
        VideoIndex index = _player.Index!;
        string file = Path.Combine(folder, "every_frame.srt");
        var cues = Enumerable.Range(0, index.Count).Select(i => new Cue(index.TimeOf(i) - index.TimeOf(0),
            i + 1 < index.Count ? index.TimeOf(i + 1) - index.TimeOf(0) : index.TimeOf(i) - index.TimeOf(0) + 0.04, $"Frame {i} of {index.Count}: a new subtitle on every frame\n{index.Label(i)}"));
        File.WriteAllText(file, Srt(cues), new UTF8Encoding(false));
        return file;
    }

    void ComparePaced(string folder)
    {
        const int Blocks = 48; // of each kind, at each rate
        test.Line(test.FileInfo());
        Select(_player.AddSubtitleFile(EveryFrame(folder)));
        int middle = _player.FrameCount / 2;
        test.GoTo(middle);
        TestHooks.WaitUntil(() => _player.Cache!.Idle, "the cache to fill");
        test.Line();
        test.Line($"Paced steps inside the decoded buffer around frame {middle}, 20 forward and 20 back; blocks of 40 steps, in turn without and with subtitles,");
        test.Line("so that whatever else the PC is doing hits both alike.");
        test.Line("'key to draw' = step asked for until its draw call is issued. 'drawing' = the part of that in which the render thread works on the frame.");
        foreach (int rate in new[] { 30, 60, 90 })
        {
            var all = new[] { new List<DrawnStep>(), new List<DrawnStep>() };
            int[] misses = new int[2], asked = new int[2], ready = new int[2], made = new int[2], busy = new int[2];
            double[] drawMs = new double[2], uploadMs = new double[2];
            for (int block = 0; block < 2 * Blocks; block++)
            {
                int with = block % 2;
                _player.SubtitlesOn = with == 1;
                Thread.Sleep(150);
                var drawn = new List<DrawnStep>();
                (int missed, int a, int r, int m, double d, double u) = (_player.Misses, Subs.Asked, Subs.ReadyAtOnce, Subs.Made, Subs.DrawMs, Subs.UploadMs);
                _player.StepDrawn = drawn.Add;
                var pacer = new Pacer(rate);
                for (int i = 0; i < 40; i++)
                {
                    pacer.WaitNext();
                    _player.Step(i / 20 % 2 == 0 ? 1 : -1, Stopwatch.GetTimestamp());
                }
                TestHooks.WaitUntil(() => _player.ShownFrame == _player.CurrentFrame, "the last step");
                Thread.Sleep(20);
                _player.StepDrawn = null;
                all[with].AddRange(drawn);
                misses[with] += _player.Misses - missed;
                (asked[with], ready[with], made[with]) = (asked[with] + Subs.Asked - a, ready[with] + Subs.ReadyAtOnce - r, made[with] + Subs.Made - m);
                (drawMs[with], uploadMs[with]) = (drawMs[with] + Subs.DrawMs - d, uploadMs[with] + Subs.UploadMs - u);
                if (Others() > 0) busy[with]++;
            }
            for (int with = 0; with < 2; with++)
                test.Line($"  {rate}/s {(with == 1 ? "with   " : "without")} {all[with].Count,5} steps, {misses[with]} misses | key to draw: {Spread(all[with], s => s.Issued)} | drawing: {Spread(all[with], s => s.Issued - s.PickedUp)}" +
                    $" | other FramePlayer/ffmpeg programs running in {busy[with]} of {Blocks} blocks");
            test.Line($"  {rate}/s subtitles: {ready[1]} of {asked[1]} frames had theirs on the very first draw; {made[1]} pictures made, on average {drawMs[1] / Math.Max(1, made[1]):F1} ms to draw and {uploadMs[1] / Math.Max(1, made[1]):F2} ms to hand to the graphics card");
            test.Expect(misses[1] <= misses[0], $"{rate}/s: {misses[1]} misses with subtitles, {misses[0]} without");
            Compare("the render thread's own work on a step, 95 %", s => s.Issued - s.PickedUp, 0.95);
            Compare("key to draw, median", s => s.Issued, 0.5);
            double plain = Percentile(all[0], s => s.Issued, 0.95);
            if (plain < 2) Compare("key to draw, 95 %", s => s.Issued, 0.95);
            else test.Expect(false, $"{rate}/s: key to draw, 95 %: NOT JUDGED. Without subtitles it is {plain:F2} ms (the player's own limit is 2 ms), so other programs are holding this PC up; measure again when it is quiet");

            void Compare(string what, Func<DrawnStep, double> value, double part)
            {
                double without = Percentile(all[0], value, part), withSubs = Percentile(all[1], value, part);
                test.Expect(withSubs < without + 0.3, $"{rate}/s: {what}: {withSubs:F2} ms with a new subtitle on every frame, {without:F2} ms without (limit: 0.3 ms more)");
            }
        }
        _player.SubtitlesOn = true;
        StepTo(middle);
        TestHooks.SavePng(Picture(middle, true), Path.Combine(folder, $"real_clip_frame_{middle}.png"));
        test.Expect(Subs.Made - Subs.Released <= 15, $"subtitle pictures do not pile up on the graphics card: {Subs.Made} made, {Subs.Released} given back, {Subs.Made - Subs.Released} kept ready");

        static double Percentile(List<DrawnStep> steps, Func<DrawnStep, double> value, double part) => steps.Select(value).Order().ElementAt((int)Math.Ceiling(steps.Count * part) - 1);
        static string Spread(List<DrawnStep> steps, Func<DrawnStep, double> value) =>
            $"avg {steps.Average(value):F2}, median {Percentile(steps, value, 0.5):F2}, 95 % {Percentile(steps, value, 0.95):F2}, 99 % {Percentile(steps, value, 0.99):F2}, max {steps.Max(value):F2} ms; {steps.Count(s => value(s) > 2)} over 2 ms";
    }

    void CompareStepping(string folder)
    {
        string file = EveryFrame(folder);
        VideoIndex index = _player.Index!;

        var results = new List<List<(string Name, int Steps, int Misses, double Avg, double P95, double Max)>>();
        foreach (bool subtitles in new[] { false, true, false, true })
        {
            test.Line();
            test.Line(subtitles ? "======== WITH a subtitle change on every frame ========" : "======== WITHOUT subtitles ========");
            Select(subtitles ? _player.AddSubtitleFile(file) : null);
            _player.SubtitlesOn = true;
            if (subtitles) test.Line($"{Subs.Cues!.Count} cues read from {file}");
            int asked = Subs.Asked, ready = Subs.ReadyAtOnce, made = Subs.Made;
            double drawMs = Subs.DrawMs, uploadMs = Subs.UploadMs;
            int others = Others();
            var steps = new SelfTest(window, test);
            steps.Run();
            results.Add(steps.Phases);
            test.Line($"Other FramePlayer/ffmpeg programs running on this PC: {others} at the start of this run, {Others()} at its end");
            if (!subtitles) continue;
            made = Subs.Made - made;
            test.Line($"Subtitles: {Subs.Asked - asked} frames drawn, {Subs.ReadyAtOnce - ready} of them with their subtitle on the very first draw; {made} subtitle pictures made, " +
                $"each on average {(Subs.DrawMs - drawMs) / made:F1} ms to draw and {(Subs.UploadMs - uploadMs) / made:F2} ms to hand to the graphics card (both on the subtitle thread)");
            StepTo(index.Count / 2);
            TestHooks.SavePng(Picture(index.Count / 2, true), Path.Combine(folder, $"real_clip_frame_{index.Count / 2}_run{results.Count / 2}.png"));
        }

        test.Line();
        test.Line("Step to draw call in ms (avg / 95 % / max) and misses: without subtitles, run 1 and 2 | with, run 1 and 2");
        bool noMisses = true, noSlower = true;
        int held = 0; // phases in which the player without subtitles missed its own limit in both runs
        for (int i = 0; i < results[0].Count; i++)
        {
            test.Line($"  {results[0][i].Name,-31} {string.Join(" | ", new[] { 0, 2, 1, 3 }.Select(r => results[r][i]).Select(p => $"{p.Avg,5:F2} {p.P95,5:F2} {p.Max,6:F2} {p.Misses,3}"))}");
            if (results[0][i].Name.Contains("no pacing")) continue; // as fast as the decoder goes: the self-test does not judge these phases either
            double without = Math.Max(results[0][i].P95, results[2][i].P95), with = Math.Min(results[1][i].P95, results[3][i].P95);
            noMisses &= results[1][i].Misses <= Math.Max(results[0][i].Misses, results[2][i].Misses) && results[3][i].Misses <= Math.Max(results[0][i].Misses, results[2][i].Misses);
            noSlower &= with < without + 0.3;
            if (Math.Min(results[0][i].P95, results[2][i].P95) >= 2) held++;
        }
        test.Expect(held == 0, held == 0 ? "without subtitles every phase kept the player's own limit (95 % under 2 ms) in at least one run, so the comparison counts"
            : $"NOT A FAIR COMPARISON: without subtitles {held} of {results[0].Count} phases missed the player's own limit (95 % under 2 ms) in both runs; other programs are holding this PC up, measure again when it is quiet");
        test.Expect(noMisses, "with subtitles no phase has more misses than without");
        test.Expect(noSlower, "with subtitles the 95 % step-to-draw time of every phase is within 0.3 ms of the one without (better run against worse run)");
    }
}
