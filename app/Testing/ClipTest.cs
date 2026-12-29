using System.Diagnostics;
using System.IO;
using System.Text;
using FFmpeg.AutoGen;
using FramePlayer.Engine;

namespace FramePlayer.Testing;

/// Checks for saving a clip (Engine\ClipExporter). They need no window and no Player.
///   --cliptest [--out DIR] [--only PART,PART]   all checks; report in DIR\report.txt (default out\clip)
///       parts: exact timing colour rotation sound formats failures speed stepping
///   --clipexport SRC START END OUT [--turns N] [--encoder NAME] [--options CODEC=OPTIONS] [--compare] [--loop SECONDS]
///       save one clip (END may be "last"); --compare measures it against the source afterwards
///   --clipprobe   which encoders work on this PC, and how long asking takes
///   VIDEO --selftest --clip-meanwhile SRC OUT   (a player test) with clips of SRC being saved in the same process
/// Test clips of its own are made with the bundled ffmpeg.exe in testclips\clip. They carry the frame number
/// as a row of 16 squares along the bottom edge (white = 1, lowest bit at the left), which ReadCode reads back.
static unsafe partial class ClipTest
{
    /// Lowest luma PSNR a saved frame may have against its source frame. 40 dB is an error of 1 % of full
    /// scale (root mean square): well inside what the eye can see between two pictures shown one after
    /// the other. The neighbouring source frames of moving test clips score 15 to 30 dB, so the floor also
    /// proves "this frame and no other".
    const double Floor = 40;

    static readonly StringBuilder s_report = new();
    static bool s_passed = true;
    static string s_out = "", s_clips = "", s_made = "";

    public static bool Is(string arg) => arg is "--cliptest" or "--clipexport" or "--clipprobe";

    public static int Run(string[] args, string ffmpegDir)
    {
        ffmpeg.RootPath = ffmpegDir;
        DynamicallyLoadedBindings.Initialize();
        ffmpeg.av_log_set_level(ffmpeg.AV_LOG_FATAL);
        Native.UsePreciseTimers();
        try
        {
            switch (args[0])
            {
                case "--clipprobe": Probe(); return 0;
                case "--clipexport": return ExportOne(args) ? 0 : 1;
                default: return RunChecks(args) ? 0 : 1;
            }
        }
        catch (Exception e)
        {
            Line("RESULT: FAIL - " + e);
            return 1;
        }
    }

    // ---- small tools ----

    static void Line(string text = "") { s_report.AppendLine(text); Console.WriteLine(text); }

    static bool Expect(bool ok, string what)
    {
        if (!ok) s_passed = false;
        Line($"  {(ok ? "ok  " : "FAIL")} {what}");
        return ok;
    }

    static string Tool(string name, params string[] arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(FindUp(@"tools\ffmpeg\bin"), name)) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (string a in arguments) start.ArgumentList.Add(a);
        using Process process = Process.Start(start)!;
        Task<string> errors = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException($"{name} {string.Join(' ', arguments)} failed: {errors.Result}");
        return output;
    }

    /// What ffprobe says about one track. Values that occur several times (side data) are joined with "|".
    static Dictionary<string, string> Facts(string file, string track = "v:0")
    {
        var facts = new Dictionary<string, string>();
        foreach (string line in Tool("ffprobe.exe", "-v", "error", "-select_streams", track, "-show_streams", "-of", "default=nw=1", file).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            int cut = line.IndexOf('=');
            if (cut < 0) continue;
            string key = line[..cut], value = line[(cut + 1)..];
            facts[key] = facts.TryGetValue(key, out string? before) ? before + "|" + value : value;
        }
        return facts;
    }

    static string Fact(Dictionary<string, string> facts, string key) => facts.GetValueOrDefault(key, "-");

    /// Display times of the video packets in seconds, sorted, as ffprobe prints them.
    static double[] PacketTimes(string file) =>
        [.. Tool("ffprobe.exe", "-v", "error", "-select_streams", "v:0", "-show_entries", "packet=pts_time", "-of", "csv=p=0", file)
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(s => double.Parse(s.TrimEnd(','))).Order()];

    /// Also from the package, which holds only the FFmpeg DLLs, not its programs.
    public static string FindUp(string name)
    {
        for (DirectoryInfo? d = new(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, name))) return Path.Combine(d.FullName, name);
        throw new DirectoryNotFoundException(name);
    }

    static ClipResult Save(string source, int start, int end, string output, int turns = 0, string? encoder = null, IProgress<double>? progress = null, CancellationToken cancel = default)
    {
        if (File.Exists(output)) File.Delete(output);
        return ClipExporter.Save(new ClipRequest(source, start, end, output, turns) { OnlyEncoder = encoder }, progress, cancel).Result;
    }

    /// Progress reports arrive on other threads; this one just keeps them.
    sealed class Reports : IProgress<double>
    {
        public readonly List<double> Seen = [];
        public Action<double>? Each;
        public void Report(double value) { lock (Seen) Seen.Add(value); Each?.Invoke(value); }
    }

    // ---- comparing a clip with its source, picture by picture ----

    sealed class Compared
    {
        public int Frames, Checked, CodesRead, CodesWrong, NotClosest;
        public double MinY = 99, SumY, MinC = 99, BestNeighbour;
        public string? Problem;
        public double AvgY => Checked == 0 ? 0 : SumY / Checked;
        public bool Good(bool codes) => Problem == null && Checked > 0 && MinY >= Floor && NotClosest == 0 && CodesWrong == 0 && (!codes || CodesRead == Checked);
        public string Text(bool codes) => Problem ?? $"{Frames} frames, {Checked} compared: luma PSNR min {MinY:F1} / avg {AvgY:F1} dB, chroma min {MinC:F1} dB; "
            + $"best score of a neighbouring source frame {BestNeighbour:F1} dB, {NotClosest} frames closer to a neighbour"
            + (codes ? $"; drawn frame number right on {CodesRead - CodesWrong} of {Checked}" : "");
    }

    /// The last three source pictures read, so that each clip frame can be held against its source frame and both neighbours.
    sealed class Window(ClipFrames frames) : IDisposable
    {
        readonly AVFrame*[] _held = [frames.NewPicture(), frames.NewPicture(), frames.NewPicture()];
        readonly int[] _number = [-1, -1, -1];

        public AVFrame* this[int n]
        {
            get
            {
                int slot = Array.IndexOf(_number, n);
                if (slot < 0)
                {
                    slot = Array.IndexOf(_number, _number.Min());
                    frames.Read(n, _held[slot]);
                    _number[slot] = n;
                }
                return _held[slot];
            }
        }

        public void Dispose() { for (int i = 0; i < 3; i++) { AVFrame* f = _held[i]; ffmpeg.av_frame_free(&f); } }
    }

    /// Decode source and clip with the app's own decoder path and compare. codes: the clip carries the drawn
    /// frame number; expectedCode gives what source frame n must show (default: n itself).
    static Compared Compare(string source, int start, int end, string clip, bool codes = false, int step = 1, Func<int, int>? expectedCode = null)
    {
        var c = new Compared();
        using var from = new ClipFrames(source);
        using var to = new ClipFrames(clip);
        VideoIndex a = from.Index, b = to.Index;
        c.Frames = b.Count;
        if (b.Count != end - start + 1) { c.Problem = $"the clip has {b.Count} frames instead of {end - start + 1}"; return c; }
        if (b.Width != from.Width || b.Height != from.Height || b.TenBit != a.TenBit) { c.Problem = $"the clip is {b.Width}x{b.Height} {(b.TenBit ? 10 : 8)}-bit, the source {a.Width}x{a.Height} {(a.TenBit ? 10 : 8)}-bit"; return c; }

        using var window = new Window(from);
        AVFrame* picture = to.NewPicture();
        try
        {
            for (int i = 0; i < b.Count; i += step)
            {
                int n = start + i;
                to.Read(i, picture);
                double before = n > 0 ? Psnr(window[n - 1], picture, a, false) : 0;
                double same = Psnr(window[n], picture, a, false), chroma = Psnr(window[n], picture, a, true);
                double after = n < a.Count - 1 ? Psnr(window[n + 1], picture, a, false) : 0;
                c.Checked++;
                c.SumY += same;
                c.MinY = Math.Min(c.MinY, same);
                c.MinC = Math.Min(c.MinC, chroma);
                c.BestNeighbour = Math.Max(c.BestNeighbour, Math.Max(before, after));
                if (Math.Max(before, after) >= same) c.NotClosest++;
                if (!codes) continue;
                int code = ReadCode(Placed(picture, b, 0, out int w, out int h), w, h);
                if (code >= 0) c.CodesRead++;
                if (code != (expectedCode?.Invoke(n) ?? n)) c.CodesWrong++;
            }
        }
        finally { ffmpeg.av_frame_free(&picture); }
        return c;
    }

    /// Peak signal-to-noise ratio in dB of the luma or the chroma plane, at the file's own bit depth. 99 = identical.
    static double Psnr(AVFrame* a, AVFrame* b, VideoIndex index, bool chroma)
    {
        uint plane = chroma ? 1u : 0u;
        int width = chroma ? (index.Width + 1) / 2 * 2 : index.Width, height = chroma ? (index.Height + 1) / 2 : index.Height;
        double sum = 0;
        for (int y = 0; y < height; y++)
        {
            byte* p = a->data[plane] + (long)y * a->linesize[plane], q = b->data[plane] + (long)y * b->linesize[plane];
            long row = 0;
            if (index.TenBit)
            {
                ushort* p2 = (ushort*)p, q2 = (ushort*)q;
                for (int x = 0; x < width; x++) { int d = (p2[x] >> 6) - (q2[x] >> 6); row += d * d; }
            }
            else
                for (int x = 0; x < width; x++) { int d = p[x] - q[x]; row += d * d; }
            sum += row;
        }
        if (sum == 0) return 99;
        double peak = index.TenBit ? 1023 : 255;
        return Math.Min(99, 10 * Math.Log10(peak * peak * width * height / sum));
    }

    /// The luma of a picture as 8-bit grey, turned clockwise by the given angle: the picture as it is placed on screen.
    static byte[] Placed(AVFrame* picture, VideoIndex index, int rotationCw, out int width, out int height)
    {
        int w = index.Width, h = index.Height;
        rotationCw = (rotationCw % 360 + 360) % 360;
        (width, height) = rotationCw % 180 == 0 ? (w, h) : (h, w);
        var placed = new byte[width * height];
        for (int y = 0; y < h; y++)
        {
            byte* row = picture->data[0] + (long)y * picture->linesize[0];
            for (int x = 0; x < w; x++)
            {
                byte value = index.TenBit ? (byte)(((ushort*)row)[x] >> 8) : row[x];
                (int px, int py) = rotationCw switch { 90 => (h - 1 - y, x), 180 => (w - 1 - x, h - 1 - y), 270 => (y, w - 1 - x), _ => (x, y) };
                placed[py * width + px] = value;
            }
        }
        return placed;
    }

    /// The frame number drawn into the test clips, or -1 if the squares cannot be read.
    static int ReadCode(byte[] grey, int width, int height)
    {
        int code = 0;
        for (int bit = 0; bit < 16; bit++)
        {
            int sum = 0;
            for (int y = height - 24; y < height - 8; y++)
                for (int x = bit * 32 + 8; x < bit * 32 + 24; x++) sum += grey[y * width + x];
            int level = sum / 256;
            if (level > 170) code |= 1 << bit;
            else if (level > 80) return -1;
        }
        return code;
    }

    // ---- the test clips ----

    /// The filter that draws the frame number as squares.
    static string CodeFilter()
    {
        var filter = new StringBuilder("drawbox=x=0:y=ih-32:w=512:h=32:c=black:t=fill");
        for (int bit = 0; bit < 16; bit++)
            filter.Append($",drawbox=x={bit * 32}:y=ih-32:w=32:h=32:c=white:t=fill:enable='gte(mod(n,{2 << bit}),{1 << bit})'");
        return filter.ToString();
    }

    /// Make a test clip with ffmpeg.exe unless it is there already. Returns its path.
    static string Make(string name, params string[] arguments)
    {
        string path = Path.Combine(s_made, name);
        if (File.Exists(path)) return path;
        Directory.CreateDirectory(s_made);
        string making = Path.Combine(s_made, "making_" + name);
        Tool("ffmpeg.exe", ["-y", "-hide_banner", "-loglevel", "error", .. arguments, making]);
        File.Move(making, path);
        return path;
    }

    /// Test picture with the frame number drawn in, converted to a pixel format and labelled with a colour description.
    static string[] Pattern(double seconds, string format, string tags, string more = "") =>
        ["-f", "lavfi", "-i", $"testsrc2=s=1280x720:r=60:d={seconds}", "-vf", $"{CodeFilter()},format={format}{more},setparams=range=tv:{tags}"];

    const string Sdr = "color_primaries=bt709:color_trc=bt709:colorspace=bt709";
    const string HlgTags = "color_primaries=bt2020:color_trc=arib-std-b67:colorspace=bt2020nc";
    const string PqTags = "color_primaries=bt2020:color_trc=smpte2084:colorspace=bt2020nc";
    static readonly string[] H264 = ["-c:v", "h264_nvenc", "-bf", "2", "-g", "60"];

    static string Cfr => Make("h264_60.mp4", [.. Pattern(5, "yuv420p", Sdr), .. H264]);
    static string Short => Make("h264_short.mp4", [.. Pattern(1.5, "yuv420p", Sdr), .. H264]);
    /// Every fifth frame dropped, times kept: frame k shows number k + k/4 + 1.
    static string Vfr => Make("h264_vfr.mp4", [.. Pattern(5, "yuv420p", Sdr, ",select='mod(n,5)'"), "-fps_mode", "vfr", .. H264]);
    static string Mkv => Make("h264_60.mkv", "-i", Cfr, "-c", "copy");
    static string Ts => Make("h264_60.ts", "-i", Cfr, "-c", "copy");
    static string Hevc8 => Make("hevc_8bit.mp4", [.. Pattern(5, "yuv420p", Sdr), "-c:v", "hevc_nvenc", "-bf", "2", "-g", "60", "-tag:v", "hvc1"]);
    static string Hlg => Make("hevc_10bit_hlg.mov", [.. Pattern(5, "p010le", HlgTags), "-c:v", "hevc_nvenc", "-bf", "2", "-g", "60", "-tag:v", "hvc1"]);
    static string Vp9 => Make("vp9.webm", [.. Pattern(3, "yuv420p", Sdr), "-c:v", "libvpx-vp9", "-b:v", "0", "-crf", "24", "-deadline", "realtime", "-cpu-used", "8", "-g", "60"]);
    static string Av1 => Make("av1.mp4", [.. Pattern(3, "yuv420p", Sdr), "-c:v", "libsvtav1", "-preset", "10", "-crf", "28", "-g", "60"]);
    static string ProRes => Make("prores.mov", [.. Pattern(3, "yuv422p10le", Sdr), "-c:v", "prores_ks", "-profile:v", "2"]);
    static string Mpeg2 => Make("mpeg2.mpg", [.. Pattern(3, "yuv420p", Sdr), "-c:v", "mpeg2video", "-q:v", "3", "-bf", "2", "-g", "15"]);
    static string PqAv1 => Make("av1_10bit_pq_mastering.mp4", [.. Pattern(3, "yuv420p10le", PqTags), "-c:v", "libsvtav1", "-preset", "10", "-crf", "30", "-g", "60",
        "-svtav1-params", "mastering-display=G(0.2650,0.6900)B(0.1500,0.0600)R(0.6800,0.3200)WP(0.3127,0.3290)L(1000,0.005):content-light=1000,400"]);
    /// Stored lying on its side, marked to be shown turned: upright again when shown as the file asks.
    static string Turned
    {
        get
        {
            string stored = Make("h264_stored_turned.mp4", [.. Pattern(3, "yuv420p", Sdr, ",transpose=2"), .. H264]);
            return Make("h264_rot90.mp4", "-display_rotation", "-90", "-i", stored, "-c", "copy");
        }
    }

    // ---- --clipprobe ----

    static void Probe()
    {
        Line($".NET:   {Path.GetDirectoryName(typeof(object).Assembly.Location)}");
        var clock = Stopwatch.StartNew();
        string? problem = ClipExporter.Unavailable();
        using (var me = Process.GetCurrentProcess())
            foreach (ProcessModule m in me.Modules)
                if (m.ModuleName.StartsWith("avcodec")) Line($"FFmpeg: {m.FileName}");
        Line($"ClipExporter.Unavailable(): {problem ?? "null (clips can be saved)"}  [{clock.Elapsed.TotalMilliseconds:F0} ms the first time]");
        clock.Restart();
        ClipExporter.Unavailable();
        Line($"  asked again: {clock.Elapsed.TotalMilliseconds:F2} ms");
        foreach (bool tenBit in new[] { false, true })
            foreach (ClipEncoder encoder in ClipEncoder.All)
            {
                clock.Restart();
                bool works = false;
                var thread = new Thread(() => works = (encoder.TenBit || !tenBit) && encoder.Works(ClipPicture.Ordinary with { TenBit = tenBit })); // not on the interface thread: see ClipExporter
                thread.Start();
                thread.Join();
                Line($"  {encoder,-40} {(tenBit ? "10-bit" : " 8-bit")}: {(works ? "works" : !encoder.TenBit && tenBit ? "8-bit only" : "does not work here")}  [{clock.Elapsed.TotalMilliseconds:F0} ms]");
            }
    }

    // ---- --clipexport ----

    static bool ExportOne(string[] args)
    {
        string source = Path.GetFullPath(args[1]), output = Path.GetFullPath(args[4]);
        int turns = 0;
        double loop = 0;
        string? encoder = null;
        bool compare = false;
        for (int i = 5; i < args.Length; i++)
            switch (args[i])
            {
                case "--turns": turns = int.Parse(args[++i]); break;
                case "--encoder": encoder = args[++i]; break;
                case "--options": ClipEncoder.OptionsOverride = args[++i]; break;
                case "--compare": compare = true; break;
                case "--loop": loop = double.Parse(args[++i]); break;
                default: throw new ArgumentException(args[i]);
            }
        int count;
        using (var frames = new ClipFrames(source)) count = frames.Index.Count;
        int start = int.Parse(args[2]), end = args[3] == "last" ? count - 1 : int.Parse(args[3]);

        var total = Stopwatch.StartNew();
        ClipResult result;
        int runs = 0;
        do
        {
            result = Save(source, start, end, output, turns, encoder);
            runs++;
            Line(Describe(result, output));
        } while (result.Outcome == ClipOutcome.Saved && total.Elapsed.TotalSeconds < loop);
        if (loop > 0) Line($"{runs} runs in {total.Elapsed.TotalSeconds:F0} s");
        if (result.Outcome != ClipOutcome.Saved) return false;
        if (compare) Line("  " + Compare(source, start, end, output).Text(false));
        return true;
    }

    static string Describe(ClipResult result, string output) => result.Outcome != ClipOutcome.Saved
        ? $"{result.Outcome}: {result.Message}"
        : $"Saved {Path.GetFileName(output)}: {result.Frames} frames in {result.Seconds:F1} s = {result.Frames / result.Seconds:F0} frames/s, {new FileInfo(output).Length / 1e6:F1} MB, encoder {result.Encoder}, sound {result.Sound}";

    // ---- --clip-meanwhile (with one of the player's own tests) ----

    /// Save the whole of a video as a clip, over and over, inside the player's process while its test runs.
    /// Each finished clip adds a line to OUT.log. The process ends in the middle of one; the caller clears up.
    public static void SaveMeanwhile(Player player, string source, string output)
    {
        new Thread(() =>
        {
            Thread.Sleep(3000); // FFmpeg is set up and the video is open by then
            int last;
            using (var frames = new ClipFrames(source)) last = frames.Index.Count - 1;
            while (true)
            {
                if (File.Exists(output)) File.Delete(output);
                ClipResult result = player.SaveClip(new ClipRequest(source, 0, last, output), null, default).Result;
                File.AppendAllText(output + ".log", $"{result.Outcome} {result.Message}: {result.Frames} frames in {result.Seconds:F1} s\n");
                if (result.Outcome != ClipOutcome.Saved) return;
            }
        }) { IsBackground = true, Name = "clip test" }.Start();
    }

    // ---- --cliptest ----

    static bool RunChecks(string[] args)
    {
        string[]? only = null;
        s_out = Path.GetFullPath(Path.Combine("out", "clip"));
        for (int i = 1; i < args.Length; i++)
            switch (args[i])
            {
                case "--out": s_out = Path.GetFullPath(args[++i]); break;
                case "--only": only = args[++i].Split(','); break;
                default: throw new ArgumentException(args[i]);
            }
        s_clips = Path.Combine(s_out, "clips");
        s_made = Path.Combine(FindUp("testclips"), "clip");
        Directory.CreateDirectory(s_clips);
        var parts = new (string Name, Action Run)[]
        {
            ("exact", CheckExact), ("timing", CheckTiming), ("colour", CheckColour), ("rotation", CheckRotation), ("sound", CheckSound),
            ("formats", CheckFormats), ("failures", CheckFailures), ("speed", CheckSpeed), ("stepping", CheckStepping),
        };
        Line($"Clip saving checks, {DateTime.Now:yyyy-MM-dd HH:mm}. Clips in {s_clips}");
        Line($"This PC: {ClipExporter.Unavailable() ?? "clips can be saved"}");
        foreach (var (name, run) in parts)
        {
            if (only != null && !only.Contains(name)) continue;
            Line();
            Line($"== {name} ==");
            var clock = Stopwatch.StartNew();
            try { run(); }
            catch (Exception e) { Expect(false, $"{name} broke off: {e}"); }
            Line($"  ({clock.Elapsed.TotalSeconds:F0} s)");
        }
        Line();
        Line(s_passed ? "RESULT: PASS" : "RESULT: FAIL");
        File.WriteAllText(Path.Combine(s_out, only == null ? "report.txt" : $"report_{string.Join('_', only)}.txt"), s_report.ToString());
        return s_passed;
    }

    static string Real => AppTestRunner.RealClip;
    static string Clips(string name) => Path.Combine(FindUp("testclips"), name);
    static string Out(string name) => Path.Combine(s_clips, name);
}
