using System.Diagnostics;
using System.IO;
using System.Numerics;
using System.Security.AccessControl;
using System.Security.Principal;
using FFmpeg.AutoGen;
using FramePlayer.Core;
using FramePlayer.Engine;

namespace FramePlayer.Testing;

static unsafe partial class ClipTest
{
    // ---- 1. frame exactness ----

    static void CheckExact()
    {
        Line("Each clip must have exactly end-start+1 frames, and frame i of the clip must be frame start+i of the source,");
        Line($"both decoded by the app's own path. Floor: luma PSNR {Floor} dB on every frame, and closer to its own source frame than to either neighbour.");
        Ranges("H.264 60 fps with drawn frame numbers", Cfr, true);
        Ranges("variable frame rate with drawn frame numbers", Vfr, true, n => n + n / 4 + 1);
        Ranges("the real clip (4K 120 fps HEVC 10-bit HLG)", Real, false);
        Line("A short file, saved whole:");
        int last;
        using (var frames = new ClipFrames(Short)) last = frames.Index.Count - 1;
        Range(Short, 0, last, "whole file", true, null);
    }

    static void Ranges(string what, string source, bool codes, Func<int, int>? code = null)
    {
        int count, key;
        using (var frames = new ClipFrames(source))
        {
            VideoIndex index = frames.Index;
            count = index.Count;
            key = index.Keys.Select(k => k.Frame).Where(k => k >= 2 && k + 50 < count).DefaultIfEmpty(-1).MinBy(k => Math.Abs(k - count / 2));
            Line($"{what}: {Path.GetFileName(source)}, {count} frames, {index.Keys.Length} keyframes, using the keyframe at frame {key}");
        }
        if (key < 0) { Expect(false, "no keyframe in the middle of the file"); return; }
        Range(source, key, key + 45, "starts on a keyframe", codes, code);
        Range(source, key + 1, key + 40, "starts one frame after a keyframe", codes, code);
        Range(source, key - 1, key + 30, "starts one frame before a keyframe", codes, code);
        Range(source, key + 7, key + 7, "a single frame", codes, code);
        Range(source, key, key, "a single frame that is a keyframe", codes, code);
        Range(source, 0, 24, "the first frames of the file", codes, code);
        Range(source, count - 25, count - 1, "the last frames of the file", codes, code);
    }

    static bool Range(string source, int start, int end, string what, bool codes, Func<int, int>? code)
    {
        string output = Out($"{Path.GetFileNameWithoutExtension(source)}_{start}-{end}.mp4");
        ClipResult result = Save(source, start, end, output);
        if (result.Outcome != ClipOutcome.Saved) return Expect(false, $"{what} ({start}..{end}): {result.Outcome} {result.Message}");
        Compared c = Compare(source, start, end, output, codes, expectedCode: code);
        return Expect(c.Good(codes), $"{what} ({start}..{end}): {c.Text(codes)}");
    }

    // ---- 2. timing ----

    static void CheckTiming()
    {
        Line("Each frame of the clip must have its source frame's time minus the start frame's time, exactly (compared as fractions, not rounded).");
        Timing("constant 60 fps", Cfr, 37, 200, true);
        Timing("variable frame rate", Vfr, 41, 230, true);
        Timing("Matroska (times rounded to 1 ms in the file)", Mkv, 37, 200, true);
        Timing("transport stream (does not start at 0)", Ts, 37, 200, true);
        Timing("23.976 fps", Clips(@"formats\h264_23976.mp4"), 30, 150, true);
        Timing("AVI without display times", Clips(@"formats\mpeg4_mp3.avi"), 30, 150, false);
        Timing("the real clip", Real, 500, 800, true);
    }

    static void Timing(string what, string source, int start, int end, bool withFfprobe)
    {
        string output = Out($"timing_{Path.GetFileNameWithoutExtension(source)}.mp4");
        ClipResult result = Save(source, start, end, output);
        if (result.Outcome != ClipOutcome.Saved) { Expect(false, $"{what}: {result.Outcome} {result.Message}"); return; }
        using var from = new ClipFrames(source);
        using var to = new ClipFrames(output);
        VideoIndex a = from.Index, b = to.Index;
        if (!Expect(b.Count == end - start + 1, $"{what}: {b.Count} frames")) return;
        int wrong = 0;
        var gaps = new SortedSet<double>();
        for (int i = 0; i < b.Count; i++)
        {
            // a's time difference in a's ticks against b's time in b's ticks: cross-multiplied, so no rounding.
            BigInteger mine = (BigInteger)b.PtsOf(i) * b.TimeBase.num * a.TimeBase.den;
            BigInteger source0 = (BigInteger)(a.PtsOf(start + i) - a.PtsOf(start)) * a.TimeBase.num * b.TimeBase.den;
            if (mine != source0) wrong++;
            if (i > 0) gaps.Add(Math.Round((b.TimeOf(i) - b.TimeOf(i - 1)) * 1000, 3));
        }
        string spacing = gaps.Count <= 4 ? string.Join(" / ", gaps) : $"{gaps.Min} to {gaps.Max} ({gaps.Count} different)";
        Expect(wrong == 0 && b.PtsOf(0) == 0, $"{what}: {b.Count - wrong} of {b.Count} frames at exactly the source's time, first frame at {b.TimeOf(0):F6} s; "
            + $"time base {a.TimeBase.num}/{a.TimeBase.den} -> {b.TimeBase.num}/{b.TimeBase.den}; frame spacing {spacing} ms");
        if (!withFfprobe) return;
        double[] theirs = PacketTimes(source), ours = PacketTimes(output);
        // ffprobe lists every packet, also ones the index trims off the start; the index's first frame tells where to begin.
        int offset = Array.FindIndex(theirs, t => Math.Abs(t - a.TimeOf(0)) < 1e-6);
        double worst = ours.Length != b.Count || offset < 0 ? double.NaN
            : Enumerable.Range(0, ours.Length).Max(i => Math.Abs(ours[i] - (theirs[offset + start + i] - theirs[offset + start])));
        Expect(worst < 2e-6, $"  ffprobe agrees: {ours.Length} packets, largest difference {worst * 1e6:F1} microseconds (ffprobe prints 6 decimals)");
    }

    // ---- 3. colour ----

    static void CheckColour()
    {
        Line("ffprobe must show the same colour description on the source and on the clip; the clip is HEVC tagged hvc1.");
        Colour("SDR 8-bit", Cfr);
        Colour("SDR 10-bit", Clips(@"formats\hevc_10bit_sdr.mkv"));
        Colour("SDR 8-bit, full range (Motion JPEG)", Clips(@"formats\mjpeg.avi"));
        Colour("HLG 10-bit", Hlg);
        Colour("HLG with Dolby Vision (the real clip)", Real);
        Colour("PQ 10-bit, tags only", Clips(@"formats\hevc_pq_hdr10.mp4"));
        Colour("PQ 10-bit with mastering display and light level (AV1 source)", PqAv1);
        Line("The same through Windows' own route to the encoder (the fallback), which writes less of this by itself:");
        Colour("SDR 8-bit, fallback encoder", Cfr, "!hevc_nvenc");
        Colour("SDR 8-bit full range, fallback encoder", Clips(@"formats\mjpeg.avi"), "!hevc_nvenc");
    }

    static readonly string[] HdrFigures = ["red_x", "red_y", "green_x", "green_y", "blue_x", "blue_y", "white_point_x", "white_point_y", "min_luminance", "max_luminance",
        "max_content", "max_average", "ambient_illuminance", "ambient_light_x", "ambient_light_y"];

    /// First picture's facts merged over the track's: HDR figures can sit in either place.
    static Dictionary<string, string> AllFacts(string file)
    {
        Dictionary<string, string> facts = Facts(file);
        foreach (string line in Tool("ffprobe.exe", "-v", "error", "-select_streams", "v:0", "-read_intervals", "%+#1", "-show_frames", "-of", "default=nw=1", file)
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            int cut = line.IndexOf('=');
            if (cut < 0) continue;
            string key = line[..cut], value = line[(cut + 1)..];
            if (key == "side_data_type") { if (!Fact(facts, key).Split('|').Contains(value)) facts[key] = Fact(facts, key) + "|" + value; }
            else if (HdrFigures.Contains(key)) facts.TryAdd(key, value);
        }
        return facts;
    }

    static void Colour(string what, string source, string? encoder = null)
    {
        string output = Out($"colour_{Path.GetFileNameWithoutExtension(source)}{(encoder == null ? "" : "_fallback")}.mp4");
        ClipResult result = Save(source, 30, 60, output, encoder: encoder);
        if (result.Outcome != ClipOutcome.Saved) { Expect(false, $"{what}: {result.Outcome} {result.Message}"); return; }
        Dictionary<string, string> a = AllFacts(source), b = AllFacts(output), track = Facts(output);
        VideoIndex before = new(source), after = new(output);

        Line($"{what}: {Path.GetFileName(source)}, encoder {result.Encoder}");
        string Show(Dictionary<string, string> f) => $"{Fact(f, "codec_name")} {Fact(f, "profile")} {Fact(f, "pix_fmt")}, range {Fact(f, "color_range")}, primaries {Fact(f, "color_primaries")}, transfer {Fact(f, "color_transfer")}, matrix {Fact(f, "color_space")}, chroma {Fact(f, "chroma_location")}";
        Line($"    source: {Show(a)}");
        Line($"    clip:   {Show(b)}");
        Expect(Fact(b, "codec_name") == "hevc" && Fact(b, "codec_tag_string") == "hvc1" && Fact(b, "profile") == (before.TenBit ? "Main 10" : "Main"),
            $"HEVC {Fact(b, "profile")}, tagged {Fact(b, "codec_tag_string")}");
        // ffprobe calls full-range 8-bit "yuvj420p". A source that names no range is limited range, which the clip then says outright.
        string Range(Dictionary<string, string> f) => Fact(f, "color_range") is "pc" ? "pc" : "tv";
        Expect(Fact(b, "pix_fmt").Replace("yuvj", "yuv") == (before.TenBit ? "yuv420p10le" : "yuv420p") && after.TenBit == before.TenBit, $"{(after.TenBit ? 10 : 8)} bits per sample stay {(before.TenBit ? 10 : 8)}");
        Expect(Range(a) == Range(b) && Fact(a, "color_primaries") == Fact(b, "color_primaries") && Fact(a, "color_transfer") == Fact(b, "color_transfer") && Fact(a, "color_space") == Fact(b, "color_space"),
            "range, primaries, transfer and matrix are the same");
        string Chroma(Dictionary<string, string> f) => Fact(f, "chroma_location") is "unspecified" or "-" ? "left" : Fact(f, "chroma_location"); // left is what unspecified means for 4:2:0
        Expect(before.PixelFormat.Contains("420") ? Chroma(a) == Chroma(b) : true, $"chroma position: source {Fact(a, "chroma_location")}, clip {Fact(b, "chroma_location")}");

        string[] kinds = ["Mastering display metadata", "Content light level metadata", "Ambient viewing environment"];
        string[] Has(Dictionary<string, string> f) => [.. kinds.Where(k => Fact(f, "side_data_type").Split('|').Contains(k))];
        // The same figure can be written as different fractions (AV1 and HEVC count in different units).
        static double Number(string text) => text.Split('/') is [var n, var d] ? double.Parse(n) / double.Parse(d) : double.Parse(text);
        bool sameFigures = HdrFigures.All(k => a.ContainsKey(k) == b.ContainsKey(k) && (!a.ContainsKey(k) || Math.Abs(Number(a[k]) - Number(b[k])) <= 0.002 * Math.Abs(Number(a[k]))));
        Expect(Has(a).SequenceEqual(Has(b)) && sameFigures && Has(a).All(k => Fact(track, "side_data_type").Split('|').Contains(k)),
            Has(a).Length == 0 ? "no brightness figures in the source, none in the clip"
            : $"brightness figures carried over, in the file header and in the pictures: {string.Join(", ", Has(b))} ({string.Join(", ", HdrFigures.Where(a.ContainsKey).Select(k => $"{k} {Number(b[k]):0.####}"))})");
        Expect(!Fact(b, "side_data_type").Contains("DOVI") && !Fact(b, "side_data_type").Contains("Dolby"),
            Fact(a, "side_data_type").Contains("DOVI") ? "Dolby Vision data of the source is not in the clip" : "no Dolby Vision data");
        Expect(after.IsHdr == before.IsHdr && after.IsHlg == before.IsHlg && after.IsPq == before.IsPq && after.Primaries == before.Primaries && after.Transfer == before.Transfer
            && after.Matrix == before.Matrix && after.FullRange == before.FullRange && after.ContentPeakNits == before.ContentPeakNits,
            $"the app's own engine opens the clip as {(after.IsHlg ? "HDR (HLG)" : after.IsPq ? $"HDR (PQ, content peak {after.ContentPeakNits:F0} nits)" : "standard colours")}, {(after.FullRange ? "full" : "limited")} range, like the source");
        Compared c = Compare(source, 30, 60, output);
        Expect(c.Good(false), c.Text(false));
    }

    // ---- 4. rotation ----

    static void CheckRotation()
    {
        Line("The clip must be marked with the file's own rotation plus the user's quarter turns, and placed by the app the same way up as the source was shown.");
        Rotation("stored on its side, marked 90", Turned, 0, true);
        Rotation("stored on its side, marked 90, user turned it once more", Turned, 1, true);
        Rotation("stored on its side, marked 90, user turned it three times (upright pixels again)", Turned, 3, true);
        Rotation("not rotated, user turned it once", Cfr, 1, true);
        Rotation("not rotated, user turned it twice", Cfr, 2, true);
        Rotation("marked 180 in the file", Clips(@"formats\h264_rot180.mp4"), 0, false);
        Rotation("marked 180, user turned it twice (no rotation left)", Clips(@"formats\h264_rot180.mp4"), 2, false);
        Rotation("1080p marked 270 clockwise, user turned it once", Clips("test_1080p60_sdr_rot90.mov"), 1, false);
    }

    /// Where the app puts a picture in a 1920x1080 window: the same sums as Player.Sizes and the renderer.
    static (Placement Place, int Total) PlaceOf(VideoIndex i, int userRotation)
    {
        var sizes = i.RotationCw % 180 == 0 ? new Sizes(1920, 1080, i.DisplayWidth, i.DisplayHeight) : new Sizes(1920, 1080, i.DisplayHeight, i.DisplayWidth);
        Placement place = new View(0, 0, 0, userRotation).Place(sizes);
        return (place, (i.RotationCw + place.Rotation) % 360);
    }

    static void Rotation(string what, string source, int turns, bool codes)
    {
        const int start = 20, end = 50, looked = 25;
        string output = Out($"rotation_{Path.GetFileNameWithoutExtension(source)}_{turns}.mp4");
        ClipResult result = Save(source, start, end, output, turns);
        if (result.Outcome != ClipOutcome.Saved) { Expect(false, $"{what}: {result.Outcome} {result.Message}"); return; }
        using var from = new ClipFrames(source);
        using var to = new ClipFrames(output);
        VideoIndex a = from.Index, b = to.Index;
        int wanted = (a.RotationCw + turns * 90) % 360;
        Dictionary<string, string> facts = Facts(output);
        string mark = Fact(facts, "rotation"); // ffprobe: counter-clockwise
        Line($"{what}: {Path.GetFileName(source)} (file says {a.RotationCw} clockwise) + {turns} quarter turns");
        Expect(b.RotationCw == wanted && b.Count == end - start + 1 && b.Width == a.Width && b.Height == a.Height,
            $"the app reads the clip's rotation as {b.RotationCw} clockwise (wanted {wanted}); stored pixels stay {b.Width}x{b.Height}");
        Expect(wanted == 0 ? mark == "-" : mark != "-" && ((-int.Parse(mark)) % 360 + 360) % 360 == wanted,
            wanted == 0 ? "ffprobe: no rotation mark on the clip" : $"ffprobe: display matrix, rotation {mark} (counter-clockwise)");
        var (placeA, totalA) = PlaceOf(a, turns * 90);
        var (placeB, totalB) = PlaceOf(b, 0);
        Expect(totalA == totalB && (placeA.X, placeA.Y, placeA.W, placeA.H) == (placeB.X, placeB.Y, placeB.W, placeB.H),
            $"placement in a 1920x1080 window: source as the user saw it {placeA.W:F0}x{placeA.H:F0} at ({placeA.X:F0},{placeA.Y:F0}) turned {totalA}; clip {placeB.W:F0}x{placeB.H:F0} at ({placeB.X:F0},{placeB.Y:F0}) turned {totalB}");

        AVFrame* p = from.NewPicture(), q = to.NewPicture();
        try
        {
            from.Read(looked, p);
            to.Read(looked - start, q);
            byte[] shownA = Placed(p, a, totalA, out int wa, out int ha), shownB = Placed(q, b, totalB, out int wb, out int hb);
            double sum = 0;
            if (wa == wb && ha == hb) for (int i = 0; i < shownA.Length; i++) { int d = shownA[i] - shownB[i]; sum += d * d; }
            double psnr = wa != wb || ha != hb ? 0 : sum == 0 ? 99 : 10 * Math.Log10(255.0 * 255 * shownA.Length / sum);
            Expect(psnr >= Floor, $"frame {looked} placed: source {wa}x{ha}, clip {wb}x{hb}, luma PSNR {psnr:F1} dB");
            if (!codes) return;
            // Turned back by what the user added, the picture must stand upright: the frame number is readable along the bottom edge.
            int code = ReadCode(Placed(q, b, b.RotationCw - turns * 90, out int w, out int h), w, h);
            int own = ReadCode(Placed(p, a, a.RotationCw, out w, out h), w, h);
            Expect(code == looked && own == looked, $"upright (the user's turns undone) the clip shows frame number {code}, the source shown as its file asks shows {own}");
        }
        finally { ffmpeg.av_frame_free(&p); ffmpeg.av_frame_free(&q); }
    }

    // ---- 5. sound ----

    static void CheckSound()
    {
        Line("The clip's sound must be the source's sound of the same frames, within one sound frame (21 ms). Measured two ways, without a sound device:");
        Line("the shift that lines the clip's decoded sound up best with the source's, and where the test clips' beeps (at whole seconds of the source) fall against their frames.");
        Sound("AAC stereo 48 kHz in mp4 (copied)", Clips(@"av\av_1080p60_h264_aac.mp4"), 100, 400, true, true);
        Sound("AAC in a 4K60 HLG mov (copied)", Clips(@"av\av_4k60_hlg_aac.mov"), 130, 400, true, true);
        Sound("Opus 5.1 in WebM (made into AAC)", Clips(@"av\av_720p30_vp9_opus51.webm"), 50, 200, true, false);
        Sound("MP3 mono 44.1 kHz in Matroska (made into AAC)", Clips(@"av\av_720p30_h264_mp3mono_44k.mkv"), 50, 200, true, false);
        Sound("AAC, a clip from the very first frame (the sound's own lead-in packets are there)", Clips(@"av\av_1080p60_h264_aac.mp4"), 0, 150, true, true);
        Sound("AAC, a clip up to the very last frame", Clips(@"av\av_1080p60_h264_aac.mp4"), 1650, 1799, true, true);
        Line("Clips with noise as sound (a plain tone fits itself at many shifts, noise only at the right one):");
        Sound("AAC in FLV, times in whole milliseconds (copied)", Noise("noise_aac.flv", "-c:a", "aac", "-b:a", "128k", "-ar", "44100"), 40, 160, false, true);
        Sound("AAC 5.1 in mp4 (copied, stays 5.1)", Noise("noise_aac51.mp4", "-af", "pan=5.1|c0=c0|c1=c0|c2=c0|c3=c0|c4=c0|c5=c0", "-c:a", "aac", "-b:a", "384k"), 40, 160, false, true);
        Sound("AC-3 in a transport stream that does not start at 0 (made into AAC)", Noise("noise_ac3.ts", "-c:a", "ac3", "-b:a", "192k"), 40, 160, false, false);
        Sound("AAC in a transport stream, no settings in the header (made into AAC)", Noise("noise_aac.ts", "-c:a", "aac", "-b:a", "128k"), 40, 160, false, false);
        Sound("PCM in mov (made into AAC)", Noise("noise_pcm.mov", "-c:a", "pcm_s16le"), 40, 160, false, false);
        Sound("the real clip, AAC (copied; its second, undecodable track is left out)", Real, 700, 1300, false, true);

        string silent = Out("sound_none.mp4");
        ClipResult result = Save(Clips(@"av\av_720p30_noaudio.mp4"), 30, 120, silent);
        Expect(result.Outcome == ClipOutcome.Saved && result.Sound == "none" && Facts(silent, "a").Count == 0 && Facts(silent).Count > 0, $"a source without sound gives a clip without a sound track ({result.Outcome}, sound: {result.Sound})");
    }

    /// A small video with pink noise as its sound.
    static string Noise(string name, params string[] sound) => Make(name,
        ["-f", "lavfi", "-i", "testsrc2=s=640x360:r=30:d=6", "-f", "lavfi", "-i", "anoisesrc=color=pink:amplitude=0.5:sample_rate=48000:d=6", "-c:v", "h264_nvenc", "-g", "30", "-bf", "0", .. sound]);

    /// Both channels of a stretch of a file's sound as one, read the way the player reads it, at the given rate.
    static float[] Mono(string file, double from, double seconds, int rate)
    {
        using SoundReader reader = SoundReader.Open(file) ?? throw new InvalidOperationException("no sound in " + file);
        var stereo = new float[(int)(seconds * rate) * 2];
        reader.Seek(from, rate);
        reader.Read(stereo);
        var mono = new float[stereo.Length / 2];
        for (int i = 0; i < mono.Length; i++) mono[i] = (stereo[2 * i] + stereo[2 * i + 1]) / 2;
        return mono;
    }

    /// Time and fingerprint of every packet of a sound track, as ffprobe sees them.
    static (double Time, string Hash)[] SoundPackets(string file, string track) =>
        [.. Tool("ffprobe.exe", "-v", "error", "-select_streams", track, "-show_entries", "packet=pts_time,data_hash", "-show_data_hash", "md5", "-of", "csv=p=0", file)
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(',')).Where(c => c.Length >= 2 && c[0] != "N/A")
            .Select(c => (double.Parse(c[0]), c[1]))];

    /// By how many samples b lags behind a: the shift at which the two fit best, within +-range.
    static int Lag(float[] a, float[] b, int range)
    {
        int count = Math.Min(a.Length, b.Length) - 2 * range;
        if (count < 4800) return int.MinValue;
        count = Math.Min(count, 150000);
        double best = double.MinValue;
        int lag = 0;
        var fixedPart = new ReadOnlySpan<float>(a, range, count);
        for (int shift = -range; shift <= range; shift++)
        {
            var moved = new ReadOnlySpan<float>(b, range + shift, count);
            double dot = 0, energy = 0;
            int width = Vector<float>.Count, i = 0;
            Vector<float> sum = Vector<float>.Zero, squares = Vector<float>.Zero;
            for (; i + width <= count; i += width)
            {
                var x = new Vector<float>(fixedPart[i..]);
                var y = new Vector<float>(moved[i..]);
                sum += x * y;
                squares += y * y;
            }
            dot = Vector.Sum(sum);
            energy = Vector.Sum(squares);
            double score = dot / Math.Sqrt(energy + 1e-12);
            if (score > best) (best, lag) = (score, shift);
        }
        return lag;
    }

    /// Where the test clips' 1760 Hz beeps begin, in seconds from the first sample (as Loopback.Beeps).
    static List<double> Beeps(float[] samples, int rate)
    {
        int window = rate / 200, step = rate / 4000;
        var strength = new List<double>();
        for (int s = 0; s + window <= samples.Length; s += step)
        {
            double re = 0, im = 0;
            for (int i = 0; i < window; i++)
            {
                double angle = 2 * Math.PI * 1760 * i / rate;
                re += samples[s + i] * Math.Cos(angle);
                im += samples[s + i] * Math.Sin(angle);
            }
            strength.Add(Math.Sqrt(re * re + im * im));
        }
        double half = strength.DefaultIfEmpty(0).Max() / 2;
        var beeps = new List<double>();
        for (int i = 1; i < strength.Count; i++)
        {
            double at = (i * step + window / 2.0) / rate;
            if (strength[i - 1] < half && strength[i] >= half && (beeps.Count == 0 || at - beeps[^1] > 0.1)) beeps.Add(at);
        }
        return beeps;
    }

    /// copied: must the sound have been copied (true), made afresh (false), or either (null)?
    static void Sound(string what, string source, int start, int end, bool beeps, bool? copied)
    {
        string output = Out($"sound_{Path.GetFileNameWithoutExtension(source)}.mp4");
        ClipResult result = Save(source, start, end, output);
        if (result.Outcome != ClipOutcome.Saved) { Expect(false, $"{what}: {result.Outcome} {result.Message}"); return; }
        VideoIndex a = new(source), b = new(output);
        Dictionary<string, string> track = Facts(output, "a:0");
        Line($"{what}: {Path.GetFileName(source)}, frames {start}..{end}; sound {result.Sound}");
        Expect(Fact(track, "codec_name") == "aac" && Facts(output, "a").GetValueOrDefault("codec_name") == "aac" && (copied == null || result.Sound.StartsWith("copied") == copied),
            $"one AAC track in the clip ({Fact(track, "sample_rate")} Hz, {Fact(track, "channels")} channels)");

        double from = a.TimeOf(start), length = (end < a.Count - 1 ? a.TimeOf(end + 1) : a.TimeOf(end) + 1 / a.Fps) - from;
        double soundLength = double.Parse(Fact(track, "duration")), soundStart = double.Parse(Fact(track, "start_time"));
        Expect(Math.Abs(soundStart) <= 0.0215 && Math.Abs(soundStart + soundLength - length) <= 0.045,
            $"the sound runs from {soundStart * 1000:F1} ms to {(soundStart + soundLength) * 1000:F1} ms; the pictures last {length * 1000:F1} ms");

        // At the track's own rate, so that nothing is resampled and copied sound can be compared sample by sample.
        int rate = int.Parse(Fact(track, "sample_rate")), range = rate / 20;
        float[] theirs = Mono(source, from, length, rate), ours = Mono(output, b.TimeOf(0), length, rate);
        int lag = Lag(theirs, ours, range);
        Expect(Math.Abs(lag) <= 0.021 * rate, $"best fit of the clip's sound to the source's: shifted by {lag} samples = {lag * 1000.0 / rate:F2} ms (searched +-50 ms)");
        if (result.Sound.StartsWith("copied"))
        {
            // Copied means: the very packets of the source, each at its own time counted from the clip's start.
            string number = result.Sound[(result.Sound.IndexOf("stream ") + 7)..].Split(',')[0];
            var theirPackets = SoundPackets(source, number);
            var ourPackets = SoundPackets(output, "a:0");
            int first = ourPackets.Length == 0 ? -1 : Array.FindIndex(theirPackets, p => p.Hash == ourPackets[0].Hash);
            bool same = first >= 0 && first + ourPackets.Length <= theirPackets.Length && ourPackets.Select((p, i) => p.Hash == theirPackets[first + i].Hash).All(ok => ok);
            double off = !same ? double.NaN : ourPackets.Select((p, i) => Math.Abs(p.Time - (theirPackets[first + i].Time - from))).Max();
            Expect(same && off <= 0.0011, $"{ourPackets.Length} sound packets, byte for byte the source's packets {first} to {first + ourPackets.Length - 1}, each at its source time minus the clip's start (largest deviation {off * 1000:F3} ms)");
            double worst = 0;
            if (Math.Abs(lag) < range) for (int i = rate / 10; i < theirs.Length - rate / 10; i++) worst = Math.Max(worst, Math.Abs(theirs[i] - ours[i + lag]));
            Line($"    decoded, the two differ by at most {worst:F6} of full scale{(lag == 0 ? "" : $" at that shift of {lag} samples")} (not 0 only where the AAC decoder fills in noise of its own)");
        }
        if (!beeps) return;

        // Beeps sit at whole seconds of the source: second s belongs to source frame FrameAt(s), which is clip frame FrameAt(s) - start.
        List<double> found = Beeps(ours, rate), inSource = Beeps(theirs, rate);
        var offsets = new List<double>();
        for (int second = (int)Math.Ceiling(from + 0.05); second < from + length - 0.05; second++)
        {
            int frame = a.FrameAt(second + 1e-9) - start;
            double frameTime = b.TimeOf(frame) - b.TimeOf(0);
            double beep = found.DefaultIfEmpty(double.NaN).MinBy(t => Math.Abs(t - frameTime)), original = inSource.DefaultIfEmpty(double.NaN).MinBy(t => Math.Abs(t - (second - from)));
            offsets.Add((beep - frameTime) * 1000);
            Line($"    beep of second {second}: clip frame {frame} is shown at {frameTime * 1000:F1} ms, beep at {beep * 1000:F1} ms: {(beep - frameTime) * 1000:+0.0;-0.0} ms (in the source: {(original - (second - from)) * 1000:+0.0;-0.0} ms)");
        }
        Expect(offsets.Count >= 2 && offsets.All(o => Math.Abs(o) <= 21), $"{offsets.Count} beeps, each within 21 ms of its frame (largest {offsets.DefaultIfEmpty(double.NaN).MaxBy(Math.Abs):+0.0;-0.0} ms)");
    }

    // ---- 6. formats ----

    static void CheckFormats()
    {
        Line("Sources of every kind, 90 frames from frame 37 (starting inside a keyframe group): frame count, pictures against the source, encoder, sound.");
        Line("With drawn frame numbers:");
        (string What, string Path)[] own = [("H.264 8-bit", Cfr), ("HEVC 8-bit", Hevc8), ("HEVC 10-bit HLG", Hlg), ("VP9", Vp9), ("AV1", Av1), ("ProRes 422 10-bit", ProRes), ("MPEG-2", Mpeg2), ("AV1 10-bit PQ", PqAv1)];
        foreach (var (what, path) in own) Format(what, path, true);
        Line("An odd picture size, which HEVC cannot hold: the clip gets one more column and row, copies of the last ones:");
        string odd = Make("mjpeg_641x361.avi", "-f", "lavfi", "-i", "testsrc2=s=644x364:r=30:d=4", "-vf", "format=yuvj444p,crop=641:361:0:0", "-c:v", "mjpeg", "-q:v", "3");
        Format("Motion JPEG 641x361", odd, false);
        using (var clip = new ClipFrames(Out("format_mjpeg_641x361_avi.mp4"))) Expect((clip.Index.Width, clip.Index.Height) == (642, 362), $"the clip is {clip.Index.Width}x{clip.Index.Height}");
        Line(@"The clips in testclips\formats and testclips\av:");
        foreach (string path in Directory.GetFiles(Clips("formats")).Concat(Directory.GetFiles(Clips("av"))).Where(p => !p.EndsWith(".txt")).Order())
            Format(Path.GetFileName(path), path, false);
    }

    static void Format(string what, string source, bool codes)
    {
        string output = Out($"format_{Path.GetFileName(source).Replace('.', '_')}.mp4");
        int count;
        string about;
        using (var frames = new ClipFrames(source))
        {
            VideoIndex i = frames.Index;
            count = i.Count;
            about = $"{i.CodecName} {i.PixelFormat} {i.Width}x{i.Height}, {(frames.Hardware ? "graphics card" : "software")} decoding, frames numbered {i.Numbering}";
        }
        int start = Math.Min(37, count / 3), end = Math.Min(count - 1, start + 89);
        ClipResult result = Save(source, start, end, output);
        if (result.Outcome != ClipOutcome.Saved) { Expect(false, $"{what}: {result.Outcome} {result.Message}"); return; }
        Compared c = Compare(source, start, end, output, codes);
        Expect(c.Good(codes), $"{what} [{about}]: {c.Text(codes)}; sound {result.Sound}");
    }

    // ---- 7. cancelling and failing ----

    static void CheckFailures()
    {
        Line("A clip that is cancelled or fails must leave nothing behind and say why in plain words.");
        string folder = Out("failures"), source = Clips(@"av\av_4k60_hlg_aac.mov");
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
        Directory.CreateDirectory(folder);
        string[] Left() => [.. Directory.GetFileSystemEntries(folder, "*", SearchOption.AllDirectories).Select(p => Path.GetRelativePath(folder, p))];
        string LeftText() => Left().Length == 0 ? "nothing left in the folder" : "LEFT BEHIND: " + string.Join(", ", Left());

        // Cancelled a quarter of the way in; the folder did not exist before, so it must be gone again too.
        using (var cancel = new CancellationTokenSource())
        {
            var reports = new Reports();
            long cancelledAt = 0;
            bool sawFile = false;
            reports.Each = value =>
            {
                if (value < 0.25 || cancel.IsCancellationRequested) return;
                sawFile = Directory.Exists(Path.Combine(folder, "new")) && Directory.GetFiles(Path.Combine(folder, "new"), "*.part").Length == 1;
                cancelledAt = Stopwatch.GetTimestamp();
                cancel.Cancel();
            };
            ClipResult result = Save(source, 0, 900, Path.Combine(folder, "new", "cancelled.mp4"), progress: reports, cancel: cancel.Token);
            double took = Stopwatch.GetElapsedTime(cancelledAt).TotalMilliseconds;
            Expect(result.Outcome == ClipOutcome.Cancelled && sawFile && Left().Length == 0,
                $"cancelled at {reports.Seen.Max() * 100:F0} % (a .part file was being written: {sawFile}): outcome {result.Outcome}, stopped {took:F0} ms after the cancel, {LeftText()}");
        }
        using (var cancel = new CancellationTokenSource())
        {
            cancel.Cancel();
            ClipResult result = Save(source, 0, 900, Path.Combine(folder, "cancelled_before.mp4"), cancel: cancel.Token);
            Expect(result.Outcome == ClipOutcome.Cancelled && Left().Length == 0, $"cancelled before it began: outcome {result.Outcome}, {LeftText()}");
        }

        void Fails(string what, Func<ClipResult> save, Func<string[], bool>? left = null)
        {
            ClipResult result = save();
            Expect(result.Outcome == ClipOutcome.Failed && !string.IsNullOrWhiteSpace(result.Message) && result.Path == null && (left?.Invoke(Left()) ?? Left().Length == 0),
                $"{what}: {result.Outcome}, \"{result.Message}\"; {(left == null ? LeftText() : "only what was there before is in the folder")}");
        }

        Fails("no encoder can be opened (forced)", () => Save(source, 0, 100, Path.Combine(folder, "none.mp4"), encoder: "none"));
        Fails("10-bit video where only Windows' 8-bit encoder is there (forced)", () => Save(source, 0, 100, Path.Combine(folder, "tenbit.mp4"), encoder: "hevc_mf"));
        Fails("a write error half way (forced)", () => ClipExporter.Save(new ClipRequest(source, 0, 100, Path.Combine(folder, "broken.mp4")) { FailAtFrame = 50 }, null, default).Result);
        ClipResult full = ClipExporter.Save(new ClipRequest(source, 0, 100, Path.Combine(folder, "full.mp4")) { FailAtFrame = 50 }, null, default).Result;
        Expect(full.Problem?.Failure == SaveFailure.DiskFull, $"  that error was a full disk, and is known as one ({full.Problem?.Failure})");

        string locked = Path.Combine(folder, "locked");
        var directory = new DirectoryInfo(locked);
        directory.Create();
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
        DirectorySecurity security = directory.GetAccessControl();
        security.AddAccessRule(rule);
        directory.SetAccessControl(security);
        try { Fails("a folder that cannot be written to", () => Save(source, 0, 100, Path.Combine(locked, "clip.mp4")), left => left.SequenceEqual(["locked"])); }
        finally
        {
            security.RemoveAccessRule(rule);
            directory.SetAccessControl(security);
            directory.Delete();
        }

        string blocker = Path.Combine(folder, "a_file");
        File.WriteAllText(blocker, "not a folder");
        Fails("a folder that cannot be made (a file has its name)", () => Save(source, 0, 100, Path.Combine(blocker, "clip.mp4")), left => left.SequenceEqual(["a_file"]));
        File.Delete(blocker);

        string taken = Path.Combine(folder, "taken.mp4");
        File.WriteAllText(taken, "keep me");
        Fails("the name is taken", () => ClipExporter.Save(new ClipRequest(source, 0, 100, taken), null, default).Result, left => left.SequenceEqual(["taken.mp4"]) && File.ReadAllText(taken) == "keep me");
        File.Delete(taken);

        Fails("frames outside the video", () => Save(source, 100, 100000, Path.Combine(folder, "range.mp4")));
        Fails("start after end", () => Save(source, 100, 50, Path.Combine(folder, "range.mp4")));
        Fails("the source is not there", () => Save(Path.Combine(folder, "missing.mov"), 0, 10, Path.Combine(folder, "missing.mp4")));
        string text = Path.Combine(folder, "text.txt");
        File.WriteAllText(text, "this is not a video");
        Fails("the source is not a video", () => Save(text, 0, 10, Path.Combine(folder, "text.mp4")), left => left.SequenceEqual(["text.txt"]));
        File.Delete(text);

        // The fallback order: with NVIDIA's encoder left out, AMD's and Intel's are tried, fail here, and Windows' own is reached.
        Line("Falling back (8-bit source):");
        string h264 = Clips(@"av\av_1080p60_h264_aac.mp4"), fallback = Path.Combine(folder, "fallback.mp4");
        ClipResult viaWindows = Save(h264, 100, 220, fallback, encoder: "!hevc_nvenc");
        if (Expect(viaWindows.Outcome == ClipOutcome.Saved && viaWindows.Encoder.Contains("hevc_mf"), $"without NVIDIA's encoder: {viaWindows.Outcome} {viaWindows.Message}, encoder {viaWindows.Encoder}"))
        {
            Compared c = Compare(h264, 100, 220, fallback);
            Dictionary<string, string> facts = Facts(fallback);
            Expect(c.Good(false) && Fact(facts, "codec_tag_string") == "hvc1", $"  {c.Text(false)}; {Fact(facts, "codec_name")} {Fact(facts, "profile")} tagged {Fact(facts, "codec_tag_string")}");
            File.Delete(fallback);
        }
        Expect(Left().Length == 0, $"at the end: {LeftText()}");

        // The source files are never touched: opened for reading only. Their time stamps and sizes prove it for the ones used most.
        foreach (string file in new[] { Real, source })
            Line($"    {Path.GetFileName(file)}: {new FileInfo(file).Length} bytes, last written {File.GetLastWriteTimeUtc(file):yyyy-MM-dd HH:mm:ss} UTC");
    }

    // ---- speed ----

    static void CheckSpeed()
    {
        Line("Whole files, start to end (other builders may be using the graphics card at the same time):");
        foreach (var (what, source) in new[] { ("4K 120 fps HEVC 10-bit HLG (the real clip)", Real), ("1080p 60 fps H.264 8-bit", Clips(@"av\av_1080p60_h264_aac.mp4")), ("4K 60 fps HEVC 10-bit HLG (synthetic)", Clips(@"av\av_4k60_hlg_aac.mov")) })
        {
            int last;
            using (var frames = new ClipFrames(source)) last = frames.Index.Count - 1;
            string output = Out($"speed_{Path.GetFileNameWithoutExtension(source)}.mp4");
            ClipResult result = Save(source, 0, last, output);
            if (!Expect(result.Outcome == ClipOutcome.Saved, $"{what}: {Describe(result, output)}")) continue;
            Line($"    source {new FileInfo(source).Length / 1e6:F0} MB -> clip {new FileInfo(output).Length / 1e6:F0} MB");
            Compared c = Compare(source, 0, last, output, step: 23);
            Expect(c.Good(false), "  every 23rd frame: " + c.Text(false));
        }
    }

    // ---- 8. stepping in the player while a clip is being saved ----

    /// Other builders' players, test runs and ffmpeg at work on this PC right now (they share the graphics card).
    static int Others(params int[] mine) =>
        Process.GetProcesses().Count(p =>
        {
            using (p)
                return (p.ProcessName.StartsWith("FramePlayer", StringComparison.OrdinalIgnoreCase) || p.ProcessName.StartsWith("Scrubby", StringComparison.OrdinalIgnoreCase)
                    || p.ProcessName.Equals("ffmpeg", StringComparison.OrdinalIgnoreCase)) && p.Id != Environment.ProcessId && !mine.Contains(p.Id);
        });

    static void CheckStepping()
    {
        Line("The player's own stepping self-test on the real clip (Scrubby.exe 4K120HDR.MOV --selftest), three ways, twice each:");
        Line("alone; while another process saves the real clip over and over; while the player's own process does (as in real use).");
        Line("'misses' are those in the phases the self-test judges (in f and g, steps as fast as they can be issued, it expects some).");
        Line("'others' = share of the run during which other players, tests or ffmpeg ran on this PC; each run waits up to 3 minutes for a quiet moment.");
        Line("run                                           steps misses (f, g) | issued max ms | gpu max ms | late (>5 ms) | fill fwd/back | others | result");
        string folder = Out("stepping");
        var runs = new List<(string Mode, int Misses, bool Passed, double Others)>();
        foreach (string mode in new[] { "alone", "other process", "same process", "alone", "other process", "same process" })
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
            Directory.CreateDirectory(folder);
            var waiting = Stopwatch.StartNew();
            for (int quiet = 0; quiet < 3 && waiting.Elapsed.TotalMinutes < 3; Thread.Sleep(1000)) quiet = Others() == 0 ? quiet + 1 : 0;

            string report = Path.Combine(s_out, $"stepping_{runs.Count + 1}_{mode.Replace(' ', '_')}.txt"), clip = Path.Combine(folder, "clip.mp4");
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
            foreach (string a in new[] { Real, "--selftest", "--report", report, "--data-dir", Path.Combine(s_out, "data") }) start.ArgumentList.Add(a);
            if (mode == "same process") foreach (string a in new[] { "--clip-meanwhile", Real, clip }) start.ArgumentList.Add(a);
            using var cancel = new CancellationTokenSource();
            int clips = 0;
            Task? saver = mode != "other process" ? null : Task.Run(() =>
            {
                int last;
                using (var frames = new ClipFrames(Real)) last = frames.Index.Count - 1;
                while (!cancel.IsCancellationRequested)
                    if (Save(Real, 0, last, clip, cancel: cancel.Token).Outcome == ClipOutcome.Saved) clips++;
            });
            using Process player = Process.Start(start)!;
            player.OutputDataReceived += (_, _) => { };
            player.ErrorDataReceived += (_, _) => { };
            player.BeginOutputReadLine();
            player.BeginErrorReadLine();
            int seconds = 0, disturbed = 0;
            bool ended;
            while (!(ended = player.WaitForExit(1000)) && seconds < 600) { seconds++; if (Others(player.Id) > 0) disturbed++; }
            if (!ended) player.Kill();
            cancel.Cancel();
            saver?.Wait();
            if (mode == "same process" && File.Exists(clip + ".log")) clips = File.ReadAllLines(clip + ".log").Count(l => l.StartsWith("Saved"));

            string[] lines = ended && File.Exists(report) ? File.ReadAllLines(report) : [];
            int steps = 0, misses = 0, unpaced = 0, late = 0;
            double issued = 0, gpu = 0;
            foreach (string line in lines)
            {
                string[] cells = line.Split('|');
                if (cells.Length < 6 || line.Length < 2 || !char.IsLetter(line[0]) || line[1] is not (')' or >= '0' and <= '9')) continue; // the table rows: "a) ...", "m1 ..."
                string[] head = cells[0].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (!int.TryParse(head[^2], out int rowSteps) || !int.TryParse(head[^1], out int rowMisses)) continue;
                steps += rowSteps;
                if (line.StartsWith("f)") || line.StartsWith("g)")) unpaced += rowMisses; else misses += rowMisses;
                // Three figures of 7 characters each (avg, p95, max); large ones run together, so cut by position from the right.
                issued = Math.Max(issued, double.Parse(cells[1].TrimEnd()[^7..]));
                gpu = Math.Max(gpu, double.Parse(cells[2].TrimEnd()[^7..]));
            }
            int lateFrom = Array.FindIndex(lines, l => l.StartsWith("Steps issued later than 5 ms"));
            if (lateFrom >= 0) late = lines.Skip(lateFrom + 1).TakeWhile(l => l.StartsWith("  ")).Count(l => l.Trim() != "none");
            string Fill(string which) => lines.FirstOrDefault(l => l.StartsWith(which))?.Split(':')[1].Trim().Split(' ')[0] ?? "?";
            bool passed = lines.Contains("RESULT: PASS");
            double others = seconds == 0 ? 0 : (double)disturbed / seconds;
            runs.Add((mode, misses, passed, others));
            string name = mode == "alone" ? "alone" : $"saving in the {mode} ({clips} clips done)";
            Line($"{name,-44}{steps,7} {misses,6} ({unpaced,4}) | {issued,13:F2} | {gpu,10:F2} | {late,12} | {Fill("Forward fill") + "/" + Fill("Backward fill"),13} | {others,6:P0} | {(passed ? "PASS" : ended ? "FAIL" : "did not end")}   ({Path.GetFileName(report)})");
        }
        Directory.Delete(folder, true);
        foreach (string mode in new[] { "alone", "other process", "same process" })
        {
            string what = mode == "alone" ? "alone" : $"while a clip is being saved in the {mode}";
            // A clean run proves it whoever else was at work; a bad run proves something only if nobody else was.
            var these = runs.Where(r => r.Mode == mode).ToList();
            int clean = these.Count(r => r.Misses == 0 && r.Passed), bad = these.Count(r => !(r.Misses == 0 && r.Passed) && r.Others < 0.05);
            int excused = these.Count - clean - bad;
            Expect(clean > 0 && bad == 0, $"{what}: {clean} of {these.Count} runs without a missed step and with the self-test passing"
                + (bad > 0 ? $"; {bad} failed with nobody else at work" : "")
                + (excused > 0 ? $"; {excused} failed while other players or tests were at work on the graphics card (proves nothing either way)" : "")
                + (clean == 0 && bad == 0 ? ", so not proven" : ""));
        }
    }
}
