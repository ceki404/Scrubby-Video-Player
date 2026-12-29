using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using FramePlayer.Engine;
using FramePlayer.Ui;

namespace FramePlayer.Testing;

/// The command-line tests. They run on their own thread against the real window and close it when done.
sealed class TestHooks
{
    public bool SelfTest, FormatTest, PlayTest, PlayStep, SoundTest, StartAnywhere, ReopenPlaying;
    public string? ViewTestDir, StressOther, LabelsPath, DurationsDir, BufferTest;
    public string ReportPath = "report.txt";
    public int Reopen;
    public readonly List<(int Frame, string Path, bool ViaBack)> Dumps = [];

    public bool Any => SaveTest.Any || SubTest.Any || LoopTest.Any || OptionsTest.Any || SelfTest || FormatTest || PlayTest || PlayStep || SoundTest || StartAnywhere
        || BufferTest != null || StressOther != null || LabelsPath != null || DurationsDir != null || ViewTestDir != null || Reopen > 0 || Dumps.Count > 0;
    public bool Passed { get; private set; } = true;

    readonly StringBuilder _report = new();
    BareWindow _window = null!;
    Player _player = null!;
    string _path = "";

    public string FilePath => _path;

    public void Start(BareWindow window, string path)
    {
        (_window, _player, _path) = (window, window.Player, path);
        new Thread(() =>
        {
            try
            {
                WaitUntil(() => _player.ShownFrame >= 0, "the first frame");
                if (Dumps.Count > 0) RunDumps();
                LoopTest.BeforeTests(_player, this);
                if (SelfTest) new SelfTest(_window, this).Run();
                if (FormatTest) RunFormatTest();
                if (LabelsPath != null) File.WriteAllLines(LabelsPath, Enumerable.Range(0, _player.FrameCount).Select(_player.Label));
                if (DurationsDir != null) RunDurations();
                var play = new PlayTest(_window, this);
                if (PlayTest) play.PlayThrough();
                if (PlayStep) play.StepAfterwards();
                if (SoundTest) play.RecordSound();
                if (StartAnywhere) play.StartAnywhere();
                if (ViewTestDir != null) new ViewTest(_window, this).Run(ViewTestDir);
                if (SaveTest.Any) new SaveTest(_window, this).Run(); // save test
                if (SubTest.Any) new SubTest(_window, this).Run();   // subtitle test
                if (BufferTest != null) new BufferChecks(_window, this).Run(BufferTest);
                if (LoopTest.Any) new LoopTest(_window, this).Run();
                if (OptionsTest.Any) new OptionsTest(_window, this).Run();
                if (Reopen > 0) RunReopen();
                if (StressOther != null) play.Stress(StressOther);
                Line(Passed ? "RESULT: PASS" : "RESULT: FAIL");
            }
            catch (Exception e) { Passed = false; if (LoopTest.Any) Line("State: " + _player.LoopState); Line("RESULT: FAIL - " + e); }
            File.WriteAllText(ReportPath, _report.ToString());
            if (!Passed) Console.Error.WriteLine($"Test failed, see {Path.GetFullPath(ReportPath)}");
            _window.Dispatcher.Invoke(_window.Close);
        }) { IsBackground = true, Name = "test" }.Start();
    }

    // ---- helpers shared by the tests ----

    public void Line(string text = "") { _report.AppendLine(text); Console.WriteLine(text); }

    public void Expect(bool ok, string what)
    {
        if (!ok) Passed = false;
        Line($"  {(ok ? "ok  " : "FAIL")} {what}");
    }

    public static void WaitUntil(Func<bool> done, string what, double seconds = 20)
    {
        var clock = Stopwatch.StartNew();
        while (!done())
        {
            if (clock.Elapsed.TotalSeconds > seconds) throw new TimeoutException($"Waited {seconds} s for {what}");
            Thread.Sleep(1);
        }
    }

    public void GoTo(int frame)
    {
        _player.Jump(frame);
        WaitUntil(() => _player.ShownFrame == frame, $"frame {frame}");
    }

    /// Open the file afresh, so that nothing decoded earlier can be reused.
    void OpenAgain()
    {
        VideoIndex? before = _player.Index; // not the FileOpened event: a late one from the open before would fool us
        _player.Open(_path);
        WaitUntil(() => _player.Index is { } now && now != before && _player.ShownFrame >= 0, "opening the file");
    }

    public PictureData Capture(int expectedFrame, bool asShownInWindow = false)
    {
        var (frame, picture) = _player.Capture(asShownInWindow).Result ?? throw new InvalidOperationException("Nothing on screen");
        if (frame != expectedFrame) throw new InvalidOperationException($"Captured frame {frame} instead of {expectedFrame}");
        return picture;
    }

    public static void SavePng(PictureData picture, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(picture.Width, picture.Height, 96, 96, PixelFormats.Bgr32, null, picture.Bgrx, picture.Width * 4)));
        using FileStream file = File.Create(path);
        encoder.Save(file);
    }

    public string FileInfo()
    {
        VideoIndex i = _player.Index!;
        var gaps = i.Keys.Zip(i.Keys.Skip(1), (a, b) => b.Frame - a.Frame).DefaultIfEmpty(i.Count).ToList();
        FrameCache cache = _player.Cache!;
        return $"""
            File: {i.Path} ({new FileInfo(i.Path).Length / 1e6:F0} MB)
            Video: {i.CodecName} {i.PixelFormat} {i.Width}x{i.Height}, {i.Fps:F3} fps, {i.Count} frames, rotation {i.RotationCw} degrees clockwise
            Decoding: {(cache.Hardware ? "hardware (D3D11VA)" : "software")}
            Colour: primaries {i.Primaries}, transfer {i.Transfer}, matrix {i.Matrix}, {(i.FullRange ? "full" : "limited")} range{(i.IsPq ? $", content peak {i.ContentPeakNits:F0} nits" : "")}
            Keyframes: {i.Keys.Length}, spacing min {gaps.Min()} / avg {gaps.Average():F1} / max {gaps.Max()} frames
            Index: {i.BuildMs:F0} ms, frames numbered {i.Numbering}
            GPU: {_player.GpuInfo}
            Output: {_player.OutputInfo}
            Cache: {cache.Capacity} frames of {cache.BytesPerFrame / 1e6:F1} MB
            """;
    }

    // ---- the smaller tests ----

    void RunDumps()
    {
        foreach (var (frame, path, viaBack) in Dumps)
        {
            int last = _player.FrameCount - 1, start = viaBack ? Math.Min(frame + 150, last) : frame;
            if (frame < 0 || frame > last) throw new ArgumentException($"Frame {frame} is outside 0..{last}");
            OpenAgain();
            GoTo(start);
            StepBackTo(frame);
            SavePng(Capture(frame), path);
            Line($"{path}: frame {frame} {_player.Label(frame)}{(viaBack ? $" stepped back from {start}" : "")}");
        }
    }

    void StepBackTo(int frame)
    {
        for (int n = _player.ShownFrame - 1; n >= frame; n--)
        {
            _player.Step(-1);
            WaitUntil(() => _player.ShownFrame == n, $"frame {n}");
        }
    }

    void RunFormatTest()
    {
        Line(FileInfo());
        VideoIndex index = _player.Index!;
        string folder = Path.GetDirectoryName(Path.GetFullPath(ReportPath))!, name = Path.GetFileName(_path);
        int last = index.Count - 1, middle = index.Count / 2;
        // The keyframe closest to the middle that has two frames on either side.
        int key = index.Keys.Select(k => k.Frame).Where(k => k >= 2 && k <= last - 2).DefaultIfEmpty(-1).MinBy(k => Math.Abs(k - middle));
        int[] around = key < 0 ? [] : [key - 2, key - 1, key, key + 1, key + 2];
        var direct = new Dictionary<int, byte[]>();
        foreach (int frame in around.Concat([0, middle, last]).Distinct().Order())
        {
            OpenAgain();
            GoTo(frame);
            PictureData picture = Capture(frame);
            direct[frame] = picture.Bgrx;
            SavePng(picture, Path.Combine(folder, $"{name}_{frame}.png"));
            Line($"  frame {frame} {index.Label(frame)}{(frame == key ? " (keyframe)" : "")}");
        }
        if (key < 0) { Line("  no keyframe in the middle of the file: nothing to step back across"); return; }

        // Start on a later keyframe, so that the frames compared come from the backward fill.
        int from = index.Keys.Select(k => k.Frame).Where(k => k > key + 2).DefaultIfEmpty(last).First();
        OpenAgain();
        GoTo(from);
        for (int i = around.Length - 1; i >= 0; i--)
        {
            StepBackTo(around[i]);
            Expect(Capture(around[i]).Bgrx.AsSpan().SequenceEqual(direct[around[i]]), $"frame {around[i]} reached backward from {from} is byte-identical to the direct one");
        }
    }

    void RunDurations()
    {
        var files = Directory.GetFiles(DurationsDir!).Prepend(_path).ToList();
        var total = Stopwatch.StartNew();
        foreach (string file in files)
        {
            var clock = Stopwatch.StartNew();
            TimeSpan? duration = VideoIndex.ReadDuration(file, CancellationToken.None);
            Line($"  {clock.Elapsed.TotalMilliseconds,7:F1} ms  {duration?.TotalSeconds.ToString("F3") ?? "null",9} s  {Path.GetFileName(file)}");
        }
        Line($"  {files.Count} files in {total.Elapsed.TotalMilliseconds:F0} ms");
        TimeSpan? stopped = VideoIndex.ReadDuration(_path, new CancellationToken(true));
        Expect(stopped == null, "a cancelled read gives null");
    }

    void RunReopen()
    {
        Line(FileInfo());
        Line("Memory in MB:        process  GPU");
        var process = Process.GetCurrentProcess();
        var closed = new List<(double Process, double Gpu)>();
        for (int i = 0; i < 5; i++) _player.Open(_path); // a burst: only the last may be carried out, none may break
        for (int i = 0; i <= Reopen; i++)
        {
            OpenAgain();
            if (ReopenPlaying) { _player.Muted = true; _player.Play(); Thread.Sleep(1000); }
            else WaitUntil(() => _player.Cache!.Idle, "the cache to fill");
            Measure($"open {i}", $"  cache window {_player.Cache!.Window}");
            _player.Close();
            WaitUntil(() => _player.Index == null, "closing");
            Thread.Sleep(500);
            closed.Add(Measure($"closed {i}"));
        }
        // Run 0 warms up drivers and code; growth is judged from the second half only.
        var (first, end) = (closed[Reopen / 2], closed[^1]);
        Expect(end.Process - first.Process < 30 && end.Gpu - first.Gpu < 30,
            $"no steady growth: closed {Reopen / 2} -> closed {Reopen}: process {end.Process - first.Process:+0;-0;0} MB, GPU {end.Gpu - first.Gpu:+0;-0;0} MB");

        (double, double) Measure(string what, string note = "")
        {
            GC.Collect();
            process.Refresh();
            var now = (process.PrivateMemorySize64 / 1048576.0, _player.GpuMemoryUsed / 1048576.0);
            Line($"  {what,-16} {now.Item1,8:F0} {now.Item2,6:F0}{note}");
            return now;
        }
    }
}
