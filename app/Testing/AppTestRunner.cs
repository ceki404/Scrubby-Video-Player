using System.Diagnostics;
using System.IO;
using System.Text;
using FramePlayer.Core;

namespace FramePlayer.Testing;

/// Scrubby.exe --apptest [PART...]
/// Runs the real program again and again, as the user would, each time with one part of AppTest inside it, and adds
/// up the results. Settings, likes, playlists, saved frames, clips and pictures go to app\out\stage2 of this build's own source folder
/// only; the test clips are read from the nearest folder above that has them.
static class AppTestRunner
{
    /// A 4K 120 fps HEVC 10-bit HLG clip of about 20 s from a phone, named in the environment variable SCRUBBY_TEST_CLIP.
    public static readonly string RealClip = Environment.GetEnvironmentVariable("SCRUBBY_TEST_CLIP") ?? "";
    public static readonly string Root = FindRoot();
    public static readonly string Out = Path.Combine(FindApp(), "out", "stage2");
    public static readonly string Work = Path.Combine(Out, "work");
    public static readonly string Pictures = Path.Combine(FindApp(), "out", "shots");
    public static readonly string Clip = Path.Combine(Root, "testclips", "av", "av_1080p60_h264_aac.mp4");
    /// Another video than Clip.
    public static readonly string OtherClip = RealClip.Length > 0 ? RealClip : Path.Combine(Root, "testclips", "av", "av_720p30_noaudio.mp4");

    static readonly StringBuilder s_report = new();
    static int s_checks, s_failed;

    /// Name, video to start with, and whether it goes on with the data folder of the part before.
    static readonly (string Name, string? Video, bool Continue)[] s_parts =
    [
        ("start-empty", null, false),
        ("start-file", Clip, false),
        ("start-missing", Path.Combine(Work, "not there.mp4"), false),
        ("start-text", Path.Combine(Root, "testclips", "av", "README.txt"), false),
        ("actions-1080p", Clip, false),
        ("actions-real", RealClip, false),
        ("steps", Clip, false),
        ("steps-real", RealClip, false),
        ("jump", Clip, false),
        ("timeline", Clip, false),
        ("mouse", Clip, false),
        ("lists", null, false),
        ("lists-again", null, true),
        ("playing", null, false),
        ("playing-again", null, true),
        ("loop", Clip, false),
        ("more", null, false),
        ("settings", Clip, false),
        ("settings-again", Clip, true),
        ("options", RealClip, false),
        ("options-again", RealClip, true),
        ("workspaces", null, false),
        ("workspaces-again", null, true),
        ("workspaces-off", null, true),
        ("notes", null, false),
        ("sizes", Clip, false),
        ("sizes-again", Clip, true),
        ("dropdowns", Clip, false),
        ("place", Clip, false),
        ("place-again", null, true),
        ("place-maximised", null, true),
        ("place-offscreen", null, true),
        ("scaling", Clip, false),
        ("latency", RealClip, false),
        ("latency-wired", RealClip, false),
        ("latency-workspaces", RealClip.Length > 0 ? RealClip : Clip, false),
        ("many", Clip, false),
        ("close-playing", RealClip, false),
        ("close-saving", RealClip, false),
        ("close-clip", RealClip, false),
        ("close-test", RealClip, false),
        ("close-keys", Clip, false),
        ("close-keys-section", Clip, false),
        ("shots", Path.Combine(Root, "testclips", "formats", "h264_bframes_aac.mp4"), false),
        ("pictures", Clip, false),
        ("frontpage", null, false), // only when it is named
    ];

    public static int Run(string[] wanted)
    {
        Directory.CreateDirectory(Work);
        string data = "", before = UserFolders();
        foreach (var (name, video, goesOn) in s_parts)
        {
            if (wanted.Length > 0 && !wanted.Any(w => name == w || name + "." == w || name.StartsWith(w + "-"))) continue; // "latency." = that part alone
            if (name == "frontpage")
            {
                if (wanted.Length == 0) continue;
                string? unset = new[] { "SCRUBBY_FRONT_OUT", "SCRUBBY_FRONT_CLIPS" }.FirstOrDefault(v => string.IsNullOrEmpty(Environment.GetEnvironmentVariable(v)));
                if (unset != null) { Print($"== {name}: skipped, {unset} names no folder"); continue; }
            }
            if (video == "") { Print($"== {name}: skipped, SCRUBBY_TEST_CLIP names no clip"); continue; }
            if (!goesOn) data = NewDataFolder(name);
            Part(name, video, data);
        }
        if (wanted.Length == 0 || wanted.Contains("engine")) Engine();
        Expect(UserFolders() == before, "the user's own settings, likes and saved frames were not touched");
        Print($"RESULT: {(s_failed == 0 ? "PASS" : "FAIL")} - {s_checks} checks, {s_failed} failed");
        File.WriteAllText(Path.Combine(Out, "apptest.txt"), s_report.ToString());
        return s_failed == 0 ? 0 : 1;
    }

    static string NewDataFolder(string name)
    {
        string data = Path.Combine(Out, "data", name);
        if (Directory.Exists(data)) Directory.Delete(data, true);
        using var settings = new SettingsStore(data, Folders(data));
        // Quiet: someone may be asleep. With the frame stamp, which most checks read; "start-file" looks at a fresh installation.
        settings.Update(s => s with { Volume = 0.01, Bar = s.Bar with { FrameStamp = name != "start-file" } });
        return data;
    }

    /// What is in the folders the program uses without --data-dir.
    static string UserFolders() => string.Join("\n", new[] { AppFolders.Data, AppFolders.OldData, AppFolders.DefaultPictures, AppFolders.DefaultClips }.Select(f => !Directory.Exists(f) ? $"{f}: none"
        : string.Join("\n", new DirectoryInfo(f).GetFiles("*", SearchOption.AllDirectories).Select(i => $"{i.FullName} {i.Length} {i.LastWriteTimeUtc:O}"))));

    public static string SaveFolder(string data) => Path.Combine(data, "saved");
    public static string ClipsFolder(string data) => Path.Combine(data, "clips");
    /// The three save folders under --data-dir, as Program sets them.
    public static DefaultFolders Folders(string data) => new(SaveFolder(data), Path.Combine(SaveFolder(data), "HDR"), ClipsFolder(data));

    static void Part(string name, string? video, string data)
    {
        Print($"== {name}");
        List<string> args = ["--data-dir", data, "--apptest-part", name];
        if (video != null) args.Insert(0, video);
        if (name == "frontpage") args.Add("--force-sdr"); // on an HDR screen Windows hands out the video far too bright
        var (code, _) = Start(args, 400, line =>
        {
            Print(line);
            if (line.StartsWith("  ok ")) s_checks++;
            if (line.StartsWith("  FAIL ")) { s_checks++; s_failed++; }
        });
        Expect(code == 0, $"{name}: the program ended by itself with exit code {code}");
    }

    /// The engine's own tests in this very build.
    static void Engine()
    {
        Print("== engine");
        string tagged = Path.Combine(Root, "testclips", "test_4k60_hlg.mov");
        foreach (var (test, video) in new[] { ("--selftest", RealClip), ("--selftest", tagged), ("--playtest", RealClip) })
        {
            if (video == "") { Print($"    {test}: skipped, SCRUBBY_TEST_CLIP names no clip"); continue; }
            string report = Path.Combine(Out, $"engine{test[1..]}-{Path.GetFileNameWithoutExtension(video)}.txt");
            var (code, text) = Start([video, test, "--report", report], 400, _ => { });
            foreach (string line in text.Where(l => l.StartsWith("  ok") || l.StartsWith("  FAIL") || l.StartsWith("RESULT"))) Print($"    {line.Trim()}");
            Expect(code == 0, $"{test} {Path.GetFileName(video)}: exit code {code}");
        }
    }

    public static (int Code, List<string> Lines) Start(IEnumerable<string> args, int seconds, Action<string>? line = null)
    {
        var lines = new List<string>();
        var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (string arg in args) start.ArgumentList.Add(arg);
        using var process = new Process { StartInfo = start };
        void Got(object s, DataReceivedEventArgs e) { if (e.Data != null) lock (lines) { lines.Add(e.Data); line?.Invoke(e.Data); } }
        process.OutputDataReceived += Got;
        process.ErrorDataReceived += Got;
        process.Start();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        if (!process.WaitForExit(seconds * 1000)) { process.Kill(); process.WaitForExit(); return (-1, lines); }
        process.WaitForExit(); // the rest of the output
        return (process.ExitCode, lines);
    }

    static void Expect(bool ok, string what)
    {
        s_checks++;
        if (!ok) s_failed++;
        Print($"  {(ok ? "ok  " : "FAIL")} {what}");
    }

    static void Print(string line) { lock (s_report) s_report.AppendLine(line); Console.WriteLine(line); }

    /// The app folder this program was built from: a worktree keeps its test output to itself.
    static string FindApp()
    {
        for (DirectoryInfo? d = new(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "FramePlayer.csproj"))) return d.FullName;
        return Path.Combine(Root, "app");
    }

    static string FindRoot()
    {
        for (DirectoryInfo? d = new(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (Directory.Exists(Path.Combine(d.FullName, "testclips"))) return d.FullName;
        throw new DirectoryNotFoundException("testclips not found");
    }
}
