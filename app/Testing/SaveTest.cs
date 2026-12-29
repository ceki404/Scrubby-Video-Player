using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FramePlayer.Core;
using FramePlayer.Engine;
using FramePlayer.Ui;

namespace FramePlayer.Testing;

/// Tests for saving a frame:
///   --save FRAME FORMAT DIR    save one frame (can be repeated)
///   --savetest DIR             right frame however it was reached, names, failures, zoom and rotation
///   --saveload DIR             are steps late while saving?
///   --savecompare DIR          standard-colours PNGs against FFmpeg's own conversion (SDR clips)
///   --savelevels DIR           HDR grey steps against BT.2100 (clip: column c of 32 has luma 64 + 31 c, no colour)
enum SaveFormat { Sdr8, Sdr16, HdrPng }

/// Path on success, else Problem. Frame = the frame saved, -1 if nothing was on screen.
sealed record SaveResult(int Frame, string? Path, SaveProblem? Problem);

static class SaveCalls
{
    /// One picture into one folder. HdrPng of a video that is not HDR gives the 16-bit standard PNG.
    public static Task<SaveResult> SaveFrame(this Player player, string folder, SaveFormat format) =>
        player.SaveFrame(format == SaveFormat.HdrPng ? SavePictures.Hdr : SavePictures.Standard, format == SaveFormat.Sdr8 ? 8 : 16, folder, folder)
            .ContinueWith(save => new SaveResult(save.Result.Frame, save.Result.Pictures[0].Path, save.Result.Pictures[0].Problem), TaskContinuationOptions.ExecuteSynchronously);
}

sealed class SaveTest(BareWindow window, TestHooks test)
{
    public static readonly List<(int Frame, SaveFormat Format, string Folder)> Single = [];
    public static string? CheckDir, LoadDir, CompareDir, LevelsDir;
    public static bool Any => Single.Count > 0 || (CheckDir ?? LoadDir ?? CompareDir ?? LevelsDir) != null;

    /// Takes the switches above; false if this is another one.
    public static bool TakeSwitch(string[] args, ref int i)
    {
        switch (args[i])
        {
            case "--save": Single.Add((int.Parse(args[++i]), Enum.Parse<SaveFormat>(args[++i]), Path.GetFullPath(args[++i]))); return true;
            case "--savetest": CheckDir = Path.GetFullPath(args[++i]); return true;
            case "--saveload": LoadDir = Path.GetFullPath(args[++i]); return true;
            case "--savecompare": CompareDir = Path.GetFullPath(args[++i]); return true;
            case "--savelevels": LevelsDir = Path.GetFullPath(args[++i]); return true;
            default: return false;
        }
    }

    readonly Player _player = window.Player;

    public void Run()
    {
        test.Line(test.FileInfo());
        test.Line();
        foreach (var (frame, format, folder) in Single) { test.GoTo(frame); test.Line($"  {Path.GetFileName(Save(folder, format).Path)}"); }
        if (CheckDir != null) { CheckFrames(Fresh(CheckDir, "frames")); CheckNames(Fresh(CheckDir, "names")); CheckView(Fresh(CheckDir, "view")); }
        if (LoadDir != null) CheckLoad(Fresh(LoadDir, "load"));
        if (CompareDir != null) Compare(CompareDir);
        if (LevelsDir != null) CheckLevels(LevelsDir);
    }

    SaveResult Save(string folder, SaveFormat format = SaveFormat.Sdr8)
    {
        SaveResult result = _player.SaveFrame(folder, format).Result;
        return result.Path != null ? result : throw new InvalidOperationException($"Not saved: {result.Problem}");
    }

    /// An empty subfolder; what an earlier test run left in it is removed.
    static string Fresh(string folder, string name)
    {
        string path = Path.Combine(folder, name);
        if (Directory.Exists(path)) foreach (string file in Directory.GetFiles(path, "*.png")) File.Delete(file);
        Directory.CreateDirectory(path);
        return path;
    }

    void OpenAgain()
    {
        VideoIndex before = _player.Index!;
        _player.Open(before.Path);
        TestHooks.WaitUntil(() => _player.Index is { } now && now != before && _player.ShownFrame >= 0, "opening the file");
    }

    void StepTo(int frame)
    {
        while (_player.ShownFrame != frame)
        {
            int next = _player.ShownFrame + Math.Sign(frame - _player.ShownFrame);
            _player.Step(next - _player.ShownFrame);
            TestHooks.WaitUntil(() => _player.ShownFrame == next, $"frame {next}");
        }
    }

    static bool SameFile(string a, string b) => File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b));

    // ---- the right frame ----

    void CheckFrames(string folder)
    {
        test.Line("The same frame reached in different ways:");
        int count = _player.FrameCount, scrubFrom = count / 3;
        foreach (int frame in new[] { count / 5, count / 2, count * 4 / 5 })
        {
            OpenAgain(); test.GoTo(frame);
            string jump = Save(folder).Path!;
            OpenAgain(); test.GoTo(frame - 10); StepTo(frame);
            string forward = Save(folder).Path!;
            OpenAgain(); test.GoTo(Math.Min(frame + 80, count - 1)); StepTo(frame);
            string back = Save(folder).Path!;
            string wanted = $"{Path.GetFileNameWithoutExtension(_player.Index!.Path)}_{_player.Label(frame)}";
            test.Expect(Path.GetFileNameWithoutExtension(jump) == wanted, $"frame {frame} is saved as {Path.GetFileName(jump)}");
            test.Expect(SameFile(jump, forward) && SameFile(jump, back), "  jump, 10 steps forward and up to 80 steps back give byte-identical files");
        }

        test.GoTo(scrubFrom);
        TestHooks.WaitUntil(() => _player.Cache!.Idle, "the cache to fill");
        var saves = new List<(int Before, int After, Task<SaveResult> Task)>();
        window.Dispatcher.Invoke(() => window.Commands.KeyDown(Key.Right, true, false));
        // Small pictures: so many calls that some fall into the moment in which the next step is being drawn.
        (int calls, int pause) = _player.Index!.Width <= 1280 ? (400, 4) : (40, 49);
        for (int i = 0; i < calls; i++)
        {
            Thread.Sleep(pause + i % 3);
            int before = _player.ShownFrame;
            Task<SaveResult> task = _player.SaveFrame(folder, SaveFormat.Sdr8);
            saves.Add((before, _player.ShownFrame, task));
        }
        window.Dispatcher.Invoke(() => window.Commands.KeyUp(Key.Right));
        _player.WaitForSaves();
        test.Expect(saves.All(s => s.Task.Result.Path != null), $"{saves.Count} saves during a Ctrl scrub, frames {saves[0].Before} to {saves[^1].After}: all saved");
        var exact = saves.Where(s => s.Before == s.After).ToList();
        test.Expect(exact.All(s => s.Task.Result.Frame == s.Before), $"  each is the frame on screen at the moment of the call ({exact.Count} calls; in {saves.Count - exact.Count} the picture changed during the call)");
        test.Expect(saves.All(s => s.Task.Result.Frame == s.Before || s.Task.Result.Frame == s.After), "  and in the others the one before or after the change");
        TestHooks.WaitUntil(() => _player.ShownFrame == _player.CurrentFrame, "the last step");
        OpenAgain();
        bool same = true;
        foreach (var (_, _, task) in saves)
        {
            test.GoTo(task.Result.Frame);
            same &= SameFile(task.Result.Path!, Save(folder).Path!);
        }
        test.Expect(same, "  each is byte-identical to the same frame opened afresh and saved standing still");
        test.Line();
    }

    // ---- names and failures ----

    void CheckNames(string folder)
    {
        test.Line("Names and failures:");
        test.GoTo(_player.FrameCount / 4);
        string stem = $"{Path.GetFileNameWithoutExtension(_player.Index!.Path)}_{_player.Label(_player.ShownFrame)}";
        Task<SaveResult>[] burst = [.. Enumerable.Range(0, 6).Select(_ => _player.SaveFrame(folder, SaveFormat.Sdr8))];
        string[] names = [.. burst.Select(b => Path.GetFileName(b.Result.Path)!)];
        test.Expect(names.SequenceEqual([$"{stem}.png", .. Enumerable.Range(2, 5).Select(n => $"{stem}_{n}.png")]), $"6 saves at once: {string.Join(", ", names)}");
        test.Expect(burst.All(b => SameFile(burst[0].Result.Path!, b.Result.Path!)), "all six identical");
        test.Expect(Directory.GetFiles(folder).Length == 6, "nothing else in the folder");

        foreach (string bad in new[] { "QXYZWVU".First(c => !DriveInfo.GetDrives().Any(d => d.Name[0] == c)) + @":\pictures", burst[0].Result.Path!, "" })
        {
            SaveResult r = _player.SaveFrame(bad, SaveFormat.Sdr8).Result;
            test.Expect(r.Path == null && r.Problem!.Failure == SaveFailure.FolderUnreachable, $"folder '{bad}': {r.Problem?.Reason}");
        }

        var denied = Directory.CreateDirectory(Path.Combine(folder, "denied"));
        var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.CreateFiles, AccessControlType.Deny);
        DirectorySecurity security = denied.GetAccessControl();
        security.AddAccessRule(rule);
        denied.SetAccessControl(security);
        try
        {
            SaveResult r = _player.SaveFrame(denied.FullName, SaveFormat.Sdr8).Result;
            test.Expect(r.Path == null && r.Problem!.Failure == SaveFailure.NoPermission && denied.GetFiles().Length == 0, $"read-only folder: {r.Problem?.Reason}; no stray file");
        }
        finally
        {
            security.RemoveAccessRule(rule);
            denied.SetAccessControl(security);
        }

        try
        {
            FrameSaver.WriteFile(denied.FullName, "a.mov", "m00s00f000", out _, file => { file.Write(new byte[5_000_000]); throw new IOException("", unchecked((int)0x80070070)); });
            test.Expect(false, "a full disk is noticed");
        }
        catch (IOException e) { test.Expect(denied.GetFiles().Length == 0, $"disk full half-way: {SaveTarget.Describe(e).Reason}; no stray file"); }

        // A virus scanner or a file indexer looks at the new file for a moment.
        SaveProblem? held = null;
        try
        {
            held = FrameSaver.WriteFile(denied.FullName, "b.mov", "m00s00f000", out _, file =>
            {
                file.Write(new byte[1000]);
                var other = new FileStream(Path.Combine(denied.FullName, "b_m00s00f000.png"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                Task.Delay(300).ContinueWith(_ => other.Dispose());
            });
        }
        catch (Exception e) { held = SaveTarget.Describe(e); }
        test.Expect(held == null && denied.GetFiles().Length == 1 && denied.GetFiles()[0].Length == 1000, $"another program holds the new file for 0.3 s: {held?.Reason ?? "saved all the same"}");
        foreach (FileInfo file in denied.GetFiles()) file.Delete();

        Save(folder); // still works afterwards
        _player.Close();
        TestHooks.WaitUntil(() => _player.Index == null, "closing");
        test.Expect(_player.SaveFrame(folder, SaveFormat.Sdr8).Result is { Frame: -1, Path: null }, "no video open: a problem, no file");
        _player.Open(_path);
        TestHooks.WaitUntil(() => _player.ShownFrame >= 0, "opening the file");
        test.Line();
    }

    readonly string _path = window.Player.Index!.Path;

    // ---- whole frame, rotation ----

    void CheckView(string folder)
    {
        test.Line("Whole frame, rotation:");
        VideoIndex index = _player.Index!;
        test.GoTo(_player.FrameCount / 2);
        string plain = Save(folder).Path!;
        _player.ChangeView((v, s) => v.ZoomAt(s, 8 / v.ActualScale(s), s.WindowW / 2.0, s.WindowH / 2.0).Pan(s, 700, -400));
        string zoomed = Save(folder).Path!;
        test.Expect(Math.Abs(_player.View.Scale - 8) < 1e-9 && SameFile(plain, zoomed), "zoomed to 800 % and panned: byte-identical to the unzoomed save");
        for (int turn = 0; turn < 360; turn += 90)
        {
            string path = turn == 0 ? plain : Save(folder).Path!;
            var (w, h, _) = ReadWpf(path);
            bool turned = (index.RotationCw + turn) % 180 != 0;
            test.Expect((w, h) == (turned ? (index.Height, index.Width) : (index.Width, index.Height)), $"file rotation {index.RotationCw} + user rotation {turn}: {w}x{h}  {Path.GetFileName(path)}");
            _player.RotateCw();
        }
        _player.ResetZoom();
        test.Line();
    }

    /// Reads a PNG with Windows' own decoder. (R, G, B; 8 or 16 bits as in the file)
    internal static (int W, int H, byte[] Rgb) ReadWpf(string path)
    {
        using FileStream file = File.OpenRead(path);
        BitmapSource picture = new PngBitmapDecoder(file, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad).Frames[0];
        if (picture.Format != PixelFormats.Rgb48) picture = new FormatConvertedBitmap(picture, PixelFormats.Rgb24, null, 0);
        int stride = picture.PixelWidth * picture.Format.BitsPerPixel / 8;
        var rgb = new byte[stride * picture.PixelHeight];
        picture.CopyPixels(rgb, stride, 0);
        return (picture.PixelWidth, picture.PixelHeight, rgb);
    }

    // ---- does saving delay steps? ----

    void CheckLoad(string folder)
    {
        test.Line("Step latency while saving every 0.5 s for 5 s. issued = step to draw call; gpu = step to picture finished on the graphics card.");
        test.Line("'near' = the latest draw call within 0.1 s after a save was asked for. 'alone' = no other Scrubby was using the graphics card before and after.");
        test.Line("steps            saving    steps misses | issued avg    p95    max   near | gpu avg    p95    max | longest gap | alone | file ready after avg / max   size");
        _player.MeasureGpu = true;
        foreach (bool scrub in new[] { false, true })
            foreach (SaveFormat? format in new SaveFormat?[] { null, SaveFormat.Sdr8, SaveFormat.Sdr16, SaveFormat.HdrPng, null })
            {
                // Each held step goes a few hundred frames; forward and back in turn over the same stretch.
                test.GoTo(_player.FrameCount / 3);
                TestHooks.WaitUntil(() => _player.Cache!.Idle, "the cache to fill");
                for (int i = 0; i < 10 && !Alone(); i++) Thread.Sleep(1000);
                Thread.Sleep(500);
                bool alone = Alone();
                var asked = new List<long>();
                var drawn = new List<DrawnStep>();
                int missesBefore = _player.Misses;
                _player.StepDrawn = drawn.Add;
                var saves = new List<Task<(double Ms, SaveResult Result)>>();
                window.Dispatcher.Invoke(() => window.Commands.KeyDown(Key.Right, scrub, false));
                var pacer = new Pacer(2);
                for (int i = 0; i < 10; i++)
                {
                    pacer.WaitNext();
                    asked.Add(Stopwatch.GetTimestamp());
                    if (format is { } f) saves.Add(Timed(f));
                }
                window.Dispatcher.Invoke(() => window.Commands.KeyUp(Key.Right));
                _player.WaitForSaves();
                TestHooks.WaitUntil(() => _player.ShownFrame == _player.CurrentFrame, "the last step");
                Thread.Sleep(50);
                _player.StepDrawn = null;
                int misses = _player.Misses - missesBefore;
                alone &= Alone();
                double near = drawn.Where(d => asked.Any(a => d.Time >= a && Stopwatch.GetElapsedTime(a, d.Time).TotalMilliseconds < 100)).Select(d => d.Issued).DefaultIfEmpty().Max();
                // The pause after the first press is not a gap.
                var steady = drawn.Skip(scrub ? 3 : 1).ToList();
                double gap = steady.Zip(steady.Skip(1), (a, b) => Stopwatch.GetElapsedTime(a.Time, b.Time).TotalMilliseconds).Max();
                string files = saves.Count == 0 ? "" : $"{saves.Average(s => s.Result.Ms),6:F0} / {saves.Max(s => s.Result.Ms),4:F0} ms  {saves.Average(s => new FileInfo(s.Result.Result.Path!).Length) / 1e6,5:F1} MB";
                test.Line($"{(scrub ? "Ctrl 90/s" : "held 30/s"),-16} {format?.ToString() ?? "none",-9} {drawn.Count,5} {misses,6} |    {Stats(drawn, d => d.Issued)}{near,7:F2} | {Stats(drawn, d => d.GpuDone)} | {gap,8:F1} ms | {(alone ? "yes" : "NO"),5} | {files}");
                test.Expect(misses == 0 && saves.All(s => s.Result.Result.Path != null), "no misses, all saved");
            }
        _player.MeasureGpu = false;

        static bool Alone() => Process.GetProcessesByName("Scrubby").Length == 1;

        async Task<(double, SaveResult)> Timed(SaveFormat format)
        {
            var clock = Stopwatch.StartNew();
            SaveResult result = await _player.SaveFrame(folder, format);
            return (clock.Elapsed.TotalMilliseconds, result);
        }
    }

    static string Stats(List<DrawnStep> steps, Func<DrawnStep, double> value)
    {
        double[] sorted = [.. steps.Select(value).Order()];
        return $"{sorted.Average(),7:F2}{sorted[(int)Math.Ceiling(sorted.Length * 0.95) - 1],7:F2}{sorted[^1],7:F2}";
    }

    // ---- against FFmpeg ----

    void Compare(string folder)
    {
        VideoIndex index = _player.Index!;
        int frame = _player.FrameCount / 2;
        test.GoTo(frame);
        string name = Path.GetFileName(index.Path);
        string sdr8 = Save(folder).Path!, sdr16 = Save(folder, SaveFormat.Sdr16).Path!;
        byte[] eight = Raw($"-i \"{sdr8}\"", "rgb24"), sixteen = Raw($"-i \"{sdr16}\"", "rgb48le");
        test.Expect(ReadWpf(sdr8).Rgb.AsSpan().SequenceEqual(eight) && ReadWpf(sdr16).Rgb.AsSpan().SequenceEqual(sixteen), "Windows' own PNG reader and FFmpeg read the same pixels");

        string matrix = index.Matrix == FFmpeg.AutoGen.AVColorSpace.AVCOL_SPC_UNSPECIFIED && index.Height >= 720 ? "in_color_matrix=bt709:" : "";
        // FFmpeg has to be told: left to itself it treats the chroma of these files as centred.
        string siting = $"in_chroma_loc={(index.ChromaLocation == FFmpeg.AutoGen.AVChromaLocation.AVCHROMA_LOC_CENTER ? "center" : "left")}:";
        string pick = $"-noautorotate -i \"{index.Path}\" -vf \"select=eq(n\\,{frame}),";
        string turn = index.RotationCw switch { 90 => ",transpose=1", 180 => ",hflip,vflip", 270 => ",transpose=2", _ => "" };
        foreach (string filter in new[] { "bilinear", "bicubic" })
        {
            string scale = $"{pick}scale={matrix}{siting}flags={filter}+accurate_rnd+full_chroma_int+full_chroma_inp:out_range=pc,format=";
            test.Line($"  {name} frame {frame}, FFmpeg chroma {filter,-8}: 8-bit {Difference(eight, Raw($"{scale}gbrp{turn}\" -frames:v 1", "rgb24"), 8)};  16-bit {Difference(sixteen, Raw($"{scale}gbrp16le{turn}\" -frames:v 1", "rgb48le"), 16)}");
        }
        ushort[] values = MemoryMarshal.Cast<byte, ushort>(sixteen).ToArray();
        test.Line($"  16-bit file: {values.Distinct().Count()} different values, {values.Count(v => v % 257 != 0) * 100.0 / values.Length:F0} % of the samples are not 8-bit values stretched");
        if (index.TenBit && index.RotationCw == 0 && !index.FullRange) TenBits(eight, sixteen, Raw($"{pick}format=yuv420p10le\" -frames:v 1", "yuv420p10le"));
    }

    /// Works the 10-bit brightness codes of the video back out of the saved colours (BT.709). From a file that kept
    /// the precision they come out as they were; from an 8-bit file they cannot.
    void TenBits(byte[] eight, byte[] sixteen, byte[] video)
    {
        ReadOnlySpan<ushort> luma = MemoryMarshal.Cast<byte, ushort>(video), rgb = MemoryMarshal.Cast<byte, ushort>(sixteen);
        int pixels = eight.Length / 3, used = 0, fine = 0, from16 = 0, from8 = 0;
        for (int i = 0; i < pixels; i++)
        {
            if (Clipped(rgb[i * 3]) || Clipped(rgb[i * 3 + 1]) || Clipped(rgb[i * 3 + 2])) continue;
            used++;
            if (luma[i] % 4 != 0) fine++;
            if (Code(rgb[i * 3] / 65535.0, rgb[i * 3 + 1] / 65535.0, rgb[i * 3 + 2] / 65535.0) == luma[i]) from16++;
            if (Code(eight[i * 3] / 255.0, eight[i * 3 + 1] / 255.0, eight[i * 3 + 2] / 255.0) == luma[i]) from8++;
        }
        test.Line($"  10-bit brightness codes ({used} pixels inside the colour range, {fine * 100.0 / used:F0} % of them with a code 8 bits cannot hold): recovered exactly from the 16-bit PNG {from16 * 100.0 / used:F2} %, from the 8-bit PNG {from8 * 100.0 / used:F0} %");

        static bool Clipped(ushort v) => v is 0 or 65535;
        static int Code(double r, double g, double b) => (int)Math.Round(64 + 876 * (0.2126 * r + 0.7152 * g + 0.0722 * b));
    }

    static string Difference(byte[] a, byte[] b, int bits)
    {
        if (a.Length != b.Length) return $"sizes differ ({a.Length} / {b.Length})";
        double sum = 0;
        int max = 0, n = a.Length / (bits / 8), off = 0;
        for (int i = 0; i < n; i++)
        {
            int d = bits == 8 ? a[i] - b[i] : MemoryMarshal.Cast<byte, ushort>(a)[i] - MemoryMarshal.Cast<byte, ushort>(b)[i];
            sum += (double)d * d;
            max = Math.Max(max, Math.Abs(d));
            if (d != 0) off++;
        }
        double full = (1 << bits) - 1;
        return $"PSNR {(sum == 0 ? double.PositiveInfinity : 10 * Math.Log10(full * full / (sum / n))):F1} dB, largest difference {max}, {off * 100.0 / n:F2} % differ";
    }

    static byte[] Raw(string input, string format)
    {
        string ffmpeg = Path.Combine(ClipTest.FindUp(@"tools\ffmpeg\bin"), "ffmpeg.exe");
        using Process process = Process.Start(new ProcessStartInfo(ffmpeg, $"-v error -copyts {input} -f rawvideo -pix_fmt {format} -") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        var output = new MemoryStream();
        process.StandardOutput.BaseStream.CopyTo(output);
        process.WaitForExit();
        return output.ToArray();
    }

    // ---- HDR levels ----

    void CheckLevels(string folder)
    {
        VideoIndex index = _player.Index!;
        test.GoTo(0);
        string hdr = Save(folder, SaveFormat.HdrPng).Path!, sdr = Save(folder, SaveFormat.Sdr16).Path!;
        ushort[] hdrValues = MemoryMarshal.Cast<byte, ushort>(Raw($"-i \"{hdr}\"", "rgb48le")).ToArray(), sdrValues = MemoryMarshal.Cast<byte, ushort>(Raw($"-i \"{sdr}\"", "rgb48le")).ToArray();
        double worstHdr = 0, worstSdr = 0;
        int tintHdr = 0, tintSdr = 0;
        double from = index.IsPq ? index.ContentPeakNits : HlgNits((1023 - 64) / 876.0);
        test.Line("luma code   signal      nits | HDR PNG: PQ value  expected | standard PNG: value  expected");
        for (int column = 0; column < 32; column++)
        {
            int code = Math.Min(1023, 64 + 31 * column), at = (index.Height / 2 * index.Width + (2 * column + 1) * index.Width / 64) * 3;
            double signal = (code - 64) / 876.0, nits = index.IsPq ? FromPq(Math.Min(signal, 1)) : HlgNits(signal);
            double wantHdr = ToPq(nits) * 65535, x = RollOff(nits, from, 203) / 203;
            double wantSdr = (x <= 0.0031308 ? 12.92 * x : 1.055 * Math.Pow(x, 1 / 2.4) - 0.055) * 65535;
            worstHdr = Math.Max(worstHdr, Math.Abs(hdrValues[at] - wantHdr));
            worstSdr = Math.Max(worstSdr, Math.Abs(sdrValues[at] - wantSdr));
            for (int c = 1; c < 3; c++)
            {
                tintHdr = Math.Max(tintHdr, Math.Abs(hdrValues[at + c] - hdrValues[at]));
                tintSdr = Math.Max(tintSdr, Math.Abs(sdrValues[at + c] - sdrValues[at]));
            }
            test.Line($"{code,9} {signal,8:F4} {nits,9:F2} | {hdrValues[at],17} {wantHdr,9:F1} | {sdrValues[at],19} {wantSdr,9:F1}");
        }
        test.Expect(worstHdr <= 8, $"HDR PNG: worst difference {worstHdr:F1} of 65535");
        test.Expect(worstSdr <= 32, $"standard PNG: worst difference {worstSdr:F1} of 65535");
        test.Expect(tintHdr <= 2 && tintSdr <= 8, $"grey stays grey: channels differ by at most {tintHdr} (HDR) and {tintSdr} (standard) of 65535");
    }

    // Independent of the shader: straight from BT.2100, in double precision.
    static double HlgNits(double e)
    {
        const double a = 0.17883277, b = 1 - 4 * a;
        double c = 0.5 - a * Math.Log(4 * a), scene = e <= 0.5 ? e * e / 3 : (Math.Exp((e - c) / a) + b) / 12;
        return 1000 * Math.Pow(scene, 1.2); // grey: luminance = the channel itself
    }
    const double M1 = 2610 / 16384.0, M2 = 2523 / 4096.0 * 128, C1 = 3424 / 4096.0, C2 = 2413 / 4096.0 * 32, C3 = 2392 / 4096.0 * 32;
    static double ToPq(double nits) { double p = Math.Pow(nits / 10000, M1); return Math.Pow((C1 + C2 * p) / (1 + C3 * p), M2); }
    static double FromPq(double e) { double p = Math.Pow(e, 1 / M2); return 10000 * Math.Pow(Math.Max(p - C1, 0) / (C2 - C3 * p), 1 / M1); }

    /// BT.2390 EETF
    static double RollOff(double nits, double from, double to)
    {
        double peak = ToPq(from), e1 = Math.Min(ToPq(nits) / peak, 1), max = ToPq(to) / peak, ks = 1.5 * max - 0.5;
        if (e1 < ks) return nits;
        double t = (e1 - ks) / (1 - ks), t2 = t * t, t3 = t2 * t;
        return FromPq(((2 * t3 - 3 * t2 + 1) * ks + (t3 - 2 * t2 + t) * (1 - ks) + (-2 * t3 + 3 * t2) * max) * peak);
    }
}
